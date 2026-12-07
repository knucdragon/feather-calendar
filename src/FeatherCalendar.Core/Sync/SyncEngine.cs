using FeatherCalendar.Core.Model;
using FeatherCalendar.Core.Store;
using FeatherCalendar.Core.Util;

namespace FeatherCalendar.Core.Sync;

public sealed class SyncReport
{
    public int Pulled { get; set; }
    public int Pushed { get; set; }
    public int Unreadable { get; set; }
    public List<string> Conflicts { get; } = new();
    public DateTime FinishedUtc { get; set; }
}

/// <summary>
/// 자체 동기화: 받아오기(서버 시각 기준 바뀐 것만) → 올리기(서버 버전 조건부 쓰기).
/// 두 기기가 같은 항목을 동시에 고치면 나중에 고친 쪽을 남기고, 밀린 내용은 변경 이력에 남겨 언제든 되돌릴 수 있게 함.
/// </summary>
public sealed class SyncEngine
{
    private readonly DataStore _store;
    private readonly ISyncRemote _remote;
    private readonly SyncCrypto _crypto;
    private readonly SemaphoreSlim _running = new(1, 1);

    public SyncEngine(DataStore store, ISyncRemote remote, SyncCrypto crypto)
    {
        _store = store;
        _remote = remote;
        _crypto = crypto;
    }

    public string SpaceId => _crypto.SpaceId;

    public async Task<SyncReport?> SyncOnceAsync(CancellationToken ct)
    {
        if (!await _running.WaitAsync(0, ct)) return null; // 이미 도는 중
        try
        {
            var report = new SyncReport();
            await PullAsync(report, ct);
            for (int round = 0; round < 3; round++)
            {
                bool again = await PushAsync(report, ct);
                if (!again) break;
            }
            report.FinishedUtc = DateTime.UtcNow;
            return report;
        }
        finally
        {
            _running.Release();
        }
    }

    private SyncItem? Open(RemoteDoc doc, SyncReport report)
    {
        var json = _crypto.Decrypt(doc.Id, doc.Data);
        if (json == null) { report.Unreadable++; return null; }
        try
        {
            var item = Json.DeserializeItem(json);
            if (item == null || item.Id != doc.Id) { report.Unreadable++; return null; }
            return item;
        }
        catch (Exception)
        {
            report.Unreadable++;
            return null;
        }
    }

    private void Note(ApplyResult r, SyncItem item, SyncReport report)
    {
        if (r is ApplyResult.RemoteWonConflict or ApplyResult.LocalWonConflict)
            report.Conflicts.Add($"{item.KindLabel} '{item.DisplayTitle}'");
    }

    private async Task PullAsync(SyncReport report, CancellationToken ct)
    {
        var cursor = _store.SyncCursor;
        // 서버 시각이 같은 묶음을 놓치지 않게 5초 겹쳐 받음 (이미 받은 것은 그냥 지나감)
        var docs = await _remote.PullSinceAsync(_crypto.SpaceId, cursor?.AddSeconds(-5), ct);
        var max = cursor ?? DateTime.MinValue;
        foreach (var doc in docs)
        {
            if (doc.ServerTimeUtc > max) max = doc.ServerTimeUtc;
            var item = Open(doc, report);
            if (item == null) continue;
            var r = _store.ApplyRemote(item, doc.UpdateTime);
            if (r is ApplyResult.Applied or ApplyResult.RemoteWonConflict) report.Pulled++;
            Note(r, item, report);
        }
        if (max > (cursor ?? DateTime.MinValue)) _store.SetCursor(max);
    }

    /// <summary>올리기. 다시 올려야 할 것이 남으면 true</summary>
    private async Task<bool> PushAsync(SyncReport report, CancellationToken ct)
    {
        var dirty = _store.DirtyItems();
        if (dirty.Count == 0) return false;
        var docs = dirty.Select(d => new PushDoc(
            d.Item.Id,
            _crypto.Encrypt(d.Item.Id, Json.SerializeItem(d.Item)),
            d.Item.Deleted,
            _store.DeviceId,
            d.RemoteUpdateTime)).ToList();
        var results = await _remote.PushAsync(_crypto.SpaceId, docs, ct);
        bool again = false;
        var revs = dirty.ToDictionary(d => d.Item.Id, d => d.Rev);
        foreach (var res in results)
        {
            if (res.Ok && res.UpdateTime != null)
            {
                _store.MarkPushed(res.Id, revs[res.Id], res.UpdateTime);
                report.Pushed++;
            }
            else if (res.Conflict)
            {
                var remote = await _remote.GetAsync(_crypto.SpaceId, res.Id, ct);
                if (remote == null)
                {
                    _store.ForgetRemote(res.Id); // 서버에 없음 → 새로 만들기로 다시 올림
                    again = true;
                    continue;
                }
                var item = Open(remote, report);
                if (item == null)
                {
                    // 읽을 수 없는 서버 내용(다른 코드로 쓴 것 등) → 우리 것으로 덮어씀
                    _store.ForceRemoteTime(res.Id, remote.UpdateTime);
                    again = true;
                    continue;
                }
                var r = _store.ApplyRemote(item, remote.UpdateTime);
                Note(r, item, report);
                if (r == ApplyResult.LocalWonConflict) again = true;
            }
        }
        return again;
    }
}
