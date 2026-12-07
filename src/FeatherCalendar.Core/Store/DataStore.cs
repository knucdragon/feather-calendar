using System.Text;
using System.Text.Json;
using FeatherCalendar.Core.Model;
using FeatherCalendar.Core.Util;

namespace FeatherCalendar.Core.Store;

/// <summary>동기화에 쓰는 이 기기만의 정보</summary>
public sealed class ItemMeta
{
    public bool Dirty { get; set; }
    public long LocalRev { get; set; }
    public string? RemoteUpdateTime { get; set; }
}

/// <summary>변경 이력 한 건 (고치기 전 내용)</summary>
public sealed class HistoryEntry
{
    public string ItemId { get; set; } = "";
    public DateTime AtUtc { get; set; }
    /// <summary>edit · delete · restore · remote · conflict · undo</summary>
    public string Reason { get; set; } = "";
    public string Json { get; set; } = "";
    public string Summary { get; set; } = "";

    public SyncItem? ToItem() => Util.Json.DeserializeItem(Json);

    public string ReasonLabel => Reason switch
    {
        "edit" => "고치기 전",
        "delete" => "지우기 전",
        "restore" => "되살리기 전",
        "remote" => "다른 기기에서 바뀌기 전",
        "conflict" => "동시에 고쳐서 밀린 내용",
        "undo" => "되돌리기 전",
        _ => Reason,
    };
}

public enum ChangeSource { Local, Remote, Undo }

public sealed class StoreChangedEventArgs : EventArgs
{
    public StoreChangedEventArgs(IReadOnlyList<string> ids, ChangeSource source) { Ids = ids; Source = source; }
    public IReadOnlyList<string> Ids { get; }
    public ChangeSource Source { get; }
}

public enum ApplyResult { Unchanged, Applied, Adopted, RemoteWonConflict, LocalWonConflict }

/// <summary>
/// 깃털 캘린더 자료 보관소. 파일 손실이 없도록: 임시 파일에 쓴 뒤 바꿔 끼우고(.bak 유지), 하루 한 번 백업(14개),
/// 지운 항목은 휴지통(30일), 고칠 때마다 이전 내용은 변경 이력에 남김.
/// </summary>
public sealed class DataStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, SyncItem> _items = new();
    private readonly Dictionary<string, ItemMeta> _meta = new();
    private readonly List<HistoryEntry> _history = new();
    private readonly List<(string Id, string? PrevJson)> _undo = new();
    private readonly IClock _clock;
    private Timer? _saveTimer;
    private bool _pendingItems, _pendingMeta;
    private readonly List<HistoryEntry> _pendingHistory = new();

    public const int TrashDays = 30;
    public const int HistoryPerItem = 30;
    public const int HistoryDays = 120;

    public DataStore(string dir, string deviceId, IClock? clock = null)
    {
        Dir = dir;
        DeviceId = deviceId;
        _clock = clock ?? SystemClock.Instance;
        Directory.CreateDirectory(dir);
    }

    public string Dir { get; }
    public string DeviceId { get; }
    public DateTime? SyncCursor { get; private set; }

    /// <summary>자료가 바뀌면 (부른 스레드에서) 알림</summary>
    public event EventHandler<StoreChangedEventArgs>? Changed;

    private string ItemsPath => Path.Combine(Dir, "items.json");
    private string MetaPath => Path.Combine(Dir, "sync-meta.json");
    private string HistoryPath => Path.Combine(Dir, "history.jsonl");
    public string BackupDir => Path.Combine(Dir, "backups");

    private sealed class MetaFile
    {
        public DateTime? Cursor { get; set; }
        public Dictionary<string, ItemMeta> Items { get; set; } = new();
    }

    // ───────────────────────── 읽기·쓰기 ─────────────────────────

    public void Load()
    {
        lock (_gate)
        {
            _items.Clear();
            _meta.Clear();
            _history.Clear();
            var list = SafeFile.ReadJson(ItemsPath, t => JsonSerializer.Deserialize<List<SyncItem>>(t, Json.Options))
                       ?? LoadLatestBackup()
                       ?? new List<SyncItem>();
            foreach (var it in list) _items[it.Id] = it;
            var mf = SafeFile.ReadJson(MetaPath, t => JsonSerializer.Deserialize<MetaFile>(t, Json.Options));
            if (mf != null)
            {
                SyncCursor = mf.Cursor;
                foreach (var kv in mf.Items) if (_items.ContainsKey(kv.Key)) _meta[kv.Key] = kv.Value;
            }
            LoadHistory();
        }
    }

    private List<SyncItem>? LoadLatestBackup()
    {
        try
        {
            if (!Directory.Exists(BackupDir)) return null;
            foreach (var f in Directory.GetFiles(BackupDir, "items-*.json").OrderByDescending(x => x))
            {
                try
                {
                    var l = JsonSerializer.Deserialize<List<SyncItem>>(File.ReadAllText(f, Encoding.UTF8), Json.Options);
                    if (l != null) return l;
                }
                catch { }
            }
        }
        catch { }
        return null;
    }

    private void LoadHistory()
    {
        if (!File.Exists(HistoryPath)) return;
        var cutoff = _clock.UtcNow.AddDays(-HistoryDays);
        int lines = 0;
        try
        {
            foreach (var line in File.ReadLines(HistoryPath, Encoding.UTF8))
            {
                lines++;
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    var e = JsonSerializer.Deserialize<HistoryEntry>(line, Json.Options);
                    if (e != null && e.AtUtc >= cutoff) _history.Add(e);
                }
                catch { }
            }
        }
        catch { }
        TrimHistory();
        if (lines > _history.Count + 500) RewriteHistory();
    }

    private void TrimHistory()
    {
        var groups = _history.GroupBy(h => h.ItemId).Where(g => g.Count() > HistoryPerItem).ToList();
        foreach (var g in groups)
            foreach (var old in g.OrderByDescending(h => h.AtUtc).Skip(HistoryPerItem).ToList())
                _history.Remove(old);
    }

    private void RewriteHistory()
    {
        var sb = new StringBuilder();
        foreach (var h in _history) sb.Append(JsonSerializer.Serialize(h, Json.Options)).Append('\n');
        SafeFile.WriteAllText(HistoryPath, sb.ToString());
    }

    private void ScheduleSave()
    {
        _saveTimer ??= new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
        _saveTimer.Change(400, Timeout.Infinite);
    }

    /// <summary>미뤄 둔 저장을 바로 함 (끌 때 반드시 부름)</summary>
    public void Flush()
    {
        string? itemsJson = null, metaJson = null;
        List<HistoryEntry>? hist = null;
        lock (_gate)
        {
            if (_pendingItems)
            {
                itemsJson = JsonSerializer.Serialize(_items.Values.OrderBy(i => i.Id, StringComparer.Ordinal).ToList(), Json.Options);
                _pendingItems = false;
            }
            if (_pendingMeta)
            {
                metaJson = JsonSerializer.Serialize(new MetaFile { Cursor = SyncCursor, Items = new Dictionary<string, ItemMeta>(_meta) }, Json.Options);
                _pendingMeta = false;
            }
            if (_pendingHistory.Count > 0)
            {
                hist = _pendingHistory.ToList();
                _pendingHistory.Clear();
            }
            // 파일 쓰기도 잠금 안에서 (순서가 뒤바뀌지 않게).
            // 백신·클라우드 동기화 프로그램이 파일을 잠깐 잡고 있으면 쓰기가 실패할 수 있음 → 프로그램이 꺼지지 않게 잡고 잠시 뒤 다시 씀
            try
            {
                if (itemsJson != null) { SafeFile.WriteAllText(ItemsPath, itemsJson); itemsJson = null; }
                if (metaJson != null) { SafeFile.WriteAllText(MetaPath, metaJson); metaJson = null; }
                if (hist != null)
                {
                    var sb = new StringBuilder();
                    foreach (var h in hist) sb.Append(JsonSerializer.Serialize(h, Json.Options)).Append('\n');
                    File.AppendAllText(HistoryPath, sb.ToString(), new UTF8Encoding(false));
                    hist = null;
                }
                LastSaveError = null;
            }
            catch (Exception ex)
            {
                LastSaveError = ex.Message;
                if (itemsJson != null) _pendingItems = true;
                if (metaJson != null) _pendingMeta = true;
                if (hist != null) _pendingHistory.InsertRange(0, hist);
                _saveTimer?.Change(5000, Timeout.Infinite);
            }
        }
    }

    /// <summary>마지막 저장 실패 이유 (성공하면 비움)</summary>
    public string? LastSaveError { get; private set; }

    /// <summary>하루 한 번 백업 (14개 보관)</summary>
    public void DailyBackup()
    {
        try
        {
            Flush();
            Directory.CreateDirectory(BackupDir);
            var target = Path.Combine(BackupDir, $"items-{_clock.Now:yyyyMMdd}.json");
            if (!File.Exists(target) && File.Exists(ItemsPath)) File.Copy(ItemsPath, target);
            foreach (var old in Directory.GetFiles(BackupDir, "items-*.json").OrderByDescending(x => x).Skip(14))
                File.Delete(old);
        }
        catch { }
    }

    /// <summary>지금 바로 백업 (오늘 백업 파일을 지금 내용으로 바꿈). 백업 파일 경로를 돌려줌</summary>
    public string? BackupNow()
    {
        Flush();
        Directory.CreateDirectory(BackupDir);
        var target = Path.Combine(BackupDir, $"items-{_clock.Now:yyyyMMdd}.json");
        if (!File.Exists(ItemsPath)) return null;
        File.Copy(ItemsPath, target, true);
        return target;
    }

    private void Raise(IReadOnlyList<string> ids, ChangeSource src)
    {
        if (ids.Count > 0) Changed?.Invoke(this, new StoreChangedEventArgs(ids, src));
    }

    // ───────────────────────── 조회 ─────────────────────────

    public SyncItem? GetAny(string id)
    {
        lock (_gate) return _items.TryGetValue(id, out var v) ? v : null;
    }

    public T? Get<T>(string id) where T : SyncItem
    {
        lock (_gate) return _items.TryGetValue(id, out var v) && v is T t && !t.Deleted ? t : null;
    }

    /// <summary>지워지지 않은 항목 (읽기 전용으로 쓸 것 — 고칠 때는 Clone 후 Save)</summary>
    public List<T> Live<T>() where T : SyncItem
    {
        lock (_gate) return _items.Values.OfType<T>().Where(i => !i.Deleted).ToList();
    }

    public List<SyncItem> All(bool includeDeleted = false)
    {
        lock (_gate) return _items.Values.Where(i => includeDeleted || !i.Deleted).ToList();
    }

    public int Count { get { lock (_gate) return _items.Count; } }

    // ───────────────────────── 이 기기에서 고치기 ─────────────────────────

    private ItemMeta MetaOf(string id)
    {
        if (!_meta.TryGetValue(id, out var m)) _meta[id] = m = new ItemMeta();
        return m;
    }

    private void AddHistory(SyncItem prev, string reason)
    {
        var e = new HistoryEntry
        {
            ItemId = prev.Id,
            AtUtc = _clock.UtcNow,
            Reason = reason,
            Json = Json.SerializeItem(prev),
            Summary = $"{prev.KindLabel} · {prev.DisplayTitle}",
        };
        _history.Add(e);
        _pendingHistory.Add(e);
        var mine = _history.Where(h => h.ItemId == prev.Id).ToList();
        if (mine.Count > HistoryPerItem)
            foreach (var old in mine.OrderBy(h => h.AtUtc).Take(mine.Count - HistoryPerItem)) _history.Remove(old);
    }

    /// <summary>항목 저장 (새로 만들거나 고침). 넘긴 객체는 복사해서 보관함</summary>
    public void Save(SyncItem item, ChangeSource source = ChangeSource.Local)
    {
        var copy = item.Clone();
        lock (_gate)
        {
            _items.TryGetValue(copy.Id, out var prev);
            if (prev != null && !prev.Deleted && prev.SameContent(copy) && prev.Deleted == copy.Deleted) return;
            if (prev != null) AddHistory(prev, source == ChangeSource.Undo ? "undo" : "edit");
            if (source != ChangeSource.Undo)
            {
                _undo.Add((copy.Id, prev == null ? null : Json.SerializeItem(prev)));
                if (_undo.Count > 100) _undo.RemoveAt(0);
            }
            copy.ModifiedUtc = _clock.UtcNow;
            copy.ModifiedBy = DeviceId;
            _items[copy.Id] = copy;
            var m = MetaOf(copy.Id);
            m.Dirty = true;
            m.LocalRev++;
            _pendingItems = _pendingMeta = true;
        }
        ScheduleSave();
        Raise(new[] { copy.Id }, source);
    }

    /// <summary>휴지통으로 (동기화로 다른 기기에서도 지워짐)</summary>
    public void Delete(string id)
    {
        SyncItem? prev;
        lock (_gate)
        {
            if (!_items.TryGetValue(id, out prev) || prev.Deleted) return;
        }
        var del = prev.Clone();
        del.Deleted = true;
        del.DeletedUtc = _clock.UtcNow;
        lock (_gate)
        {
            AddHistory(prev, "delete");
            _undo.Add((id, Json.SerializeItem(prev)));
            if (_undo.Count > 100) _undo.RemoveAt(0);
            del.ModifiedUtc = _clock.UtcNow;
            del.ModifiedBy = DeviceId;
            _items[id] = del;
            var m = MetaOf(id);
            m.Dirty = true;
            m.LocalRev++;
            _pendingItems = _pendingMeta = true;
        }
        ScheduleSave();
        Raise(new[] { id }, ChangeSource.Local);
    }

    /// <summary>휴지통에서 되살리기</summary>
    public bool Restore(string id)
    {
        SyncItem? cur;
        lock (_gate) { if (!_items.TryGetValue(id, out cur) || !cur.Deleted) return false; }
        var r = cur.Clone();
        r.Deleted = false;
        r.DeletedUtc = null;
        Save(r);
        return true;
    }

    public bool CanUndo { get { lock (_gate) return _undo.Count > 0; } }

    /// <summary>마지막으로 한 일을 되돌림. 되돌린 항목 설명을 돌려줌</summary>
    public string? Undo()
    {
        (string Id, string? PrevJson) last;
        lock (_gate)
        {
            if (_undo.Count == 0) return null;
            last = _undo[^1];
            _undo.RemoveAt(_undo.Count - 1);
        }
        if (last.PrevJson == null)
        {
            // 새로 만든 것을 되돌림 → 지움
            var cur = GetAny(last.Id);
            if (cur == null) return null;
            var del = cur.Clone();
            del.Deleted = true;
            del.DeletedUtc = _clock.UtcNow;
            Save(del, ChangeSource.Undo);
            return $"{cur.KindLabel} 만들기를 되돌렸어요";
        }
        var prev = Json.DeserializeItem(last.PrevJson);
        if (prev == null) return null;
        Save(prev, ChangeSource.Undo);
        return $"{prev.KindLabel} '{prev.DisplayTitle}' 되돌렸어요";
    }

    // ───────────────────────── 이력·휴지통 ─────────────────────────

    public List<HistoryEntry> HistoryOf(string id)
    {
        lock (_gate) return _history.Where(h => h.ItemId == id).OrderByDescending(h => h.AtUtc).ToList();
    }

    public List<HistoryEntry> RecentHistory(int n = 200)
    {
        lock (_gate) return _history.OrderByDescending(h => h.AtUtc).Take(n).ToList();
    }

    /// <summary>이력의 내용으로 되돌림 (현재 내용은 다시 이력에 남음)</summary>
    public bool RestoreVersion(HistoryEntry e)
    {
        var item = e.ToItem();
        if (item == null) return false;
        item.Deleted = false;
        item.DeletedUtc = null;
        Save(item);
        return true;
    }

    /// <summary>휴지통 (지운 지 30일 안 된 항목, 날짜 칸 형광펜은 제외)</summary>
    public List<SyncItem> Trash()
    {
        var cutoff = _clock.UtcNow.AddDays(-TrashDays);
        lock (_gate)
            return _items.Values
                .Where(i => i.Deleted && (i.DeletedUtc ?? i.ModifiedUtc) >= cutoff && i is not HighlightItem)
                .OrderByDescending(i => i.DeletedUtc)
                .ToList();
    }

    /// <summary>오래된 지운 항목 정리 (반년 지난 것만 이 기기에서 뺌 — 동기화된 기록은 그대로)</summary>
    public void Compact()
    {
        var cutoff = _clock.UtcNow.AddDays(-180);
        lock (_gate)
        {
            foreach (var id in _items.Values.Where(i => i.Deleted && (i.DeletedUtc ?? i.ModifiedUtc) < cutoff).Select(i => i.Id).ToList())
            {
                if (_meta.TryGetValue(id, out var m) && m.Dirty) continue;
                _items.Remove(id);
                _meta.Remove(id);
                _pendingItems = _pendingMeta = true;
            }
        }
        ScheduleSave();
    }

    /// <summary>처음 쓸 때 기본 분류 만들기</summary>
    public void EnsureDefaults()
    {
        foreach (var c in CategoryItem.Defaults())
        {
            bool exists;
            lock (_gate) exists = _items.ContainsKey(c.Id);
            if (!exists) Save(c);
        }
        lock (_gate) _undo.Clear();
    }

    // ───────────────────────── 동기화용 ─────────────────────────

    public List<(SyncItem Item, long Rev, string? RemoteUpdateTime)> DirtyItems()
    {
        lock (_gate)
            return _meta.Where(kv => kv.Value.Dirty && _items.ContainsKey(kv.Key))
                .Select(kv => (_items[kv.Key].Clone(), kv.Value.LocalRev, kv.Value.RemoteUpdateTime))
                .ToList();
    }

    public int DirtyCount { get { lock (_gate) return _meta.Count(kv => kv.Value.Dirty); } }

    /// <summary>올리기 성공 — 올리는 동안 또 고쳤으면 계속 '올릴 것'으로 둠</summary>
    public void MarkPushed(string id, long rev, string updateTime)
    {
        lock (_gate)
        {
            var m = MetaOf(id);
            m.RemoteUpdateTime = updateTime;
            if (m.LocalRev == rev) m.Dirty = false;
            _pendingMeta = true;
        }
        ScheduleSave();
    }

    /// <summary>서버에 없는 항목 — 다음에 '새로 만들기'로 올림</summary>
    public void ForgetRemote(string id)
    {
        lock (_gate)
        {
            var m = MetaOf(id);
            m.RemoteUpdateTime = null;
            m.Dirty = true;
            _pendingMeta = true;
        }
        ScheduleSave();
    }

    /// <summary>서버 버전을 기준으로 삼아 이 기기 내용으로 덮어쓰게 함</summary>
    public void ForceRemoteTime(string id, string updateTime)
    {
        lock (_gate)
        {
            var m = MetaOf(id);
            m.RemoteUpdateTime = updateTime;
            m.Dirty = true;
            _pendingMeta = true;
        }
        ScheduleSave();
    }

    public void SetCursor(DateTime cursorUtc)
    {
        lock (_gate)
        {
            SyncCursor = cursorUtc;
            _pendingMeta = true;
        }
        ScheduleSave();
    }

    /// <summary>새 동기화 공간에 들어갈 때 — 모든 항목을 올릴 것으로 표시하고 서버 기록을 비움</summary>
    public void ResetSyncState()
    {
        lock (_gate)
        {
            SyncCursor = null;
            foreach (var id in _items.Keys)
            {
                var m = MetaOf(id);
                m.Dirty = true;
                m.RemoteUpdateTime = null;
                m.LocalRev++;
            }
            _pendingMeta = true;
        }
        ScheduleSave();
    }

    /// <summary>다른 기기에서 온 내용 반영. 양쪽에서 동시에 고쳤으면 나중에 고친 쪽을 남기고 밀린 쪽은 이력에 보관</summary>
    public ApplyResult ApplyRemote(SyncItem remote, string updateTime)
    {
        ApplyResult result;
        lock (_gate)
        {
            _items.TryGetValue(remote.Id, out var local);
            var m = MetaOf(remote.Id);
            if (local != null && m.Dirty)
            {
                if (local.SameContent(remote))
                {
                    m.Dirty = false;
                    m.RemoteUpdateTime = updateTime;
                    result = ApplyResult.Adopted;
                }
                else if (remote.ModifiedUtc > local.ModifiedUtc)
                {
                    AddHistory(local, "conflict");
                    _items[remote.Id] = remote;
                    m.Dirty = false;
                    m.RemoteUpdateTime = updateTime;
                    m.LocalRev++;
                    result = ApplyResult.RemoteWonConflict;
                }
                else
                {
                    AddHistory(remote, "conflict");
                    m.RemoteUpdateTime = updateTime; // 다음에 올릴 때 이 버전을 덮어씀
                    result = ApplyResult.LocalWonConflict;
                }
            }
            else
            {
                if (local != null && m.RemoteUpdateTime == updateTime) return ApplyResult.Unchanged;
                if (local != null && local.SameContent(remote))
                {
                    m.RemoteUpdateTime = updateTime;
                    _pendingMeta = true;
                    result = ApplyResult.Unchanged;
                }
                else
                {
                    if (local != null && !local.Deleted) AddHistory(local, "remote");
                    _items[remote.Id] = remote;
                    m.RemoteUpdateTime = updateTime;
                    m.Dirty = false;
                    result = ApplyResult.Applied;
                }
            }
            _pendingItems = _pendingMeta = true;
        }
        ScheduleSave();
        if (result is ApplyResult.Applied or ApplyResult.RemoteWonConflict)
            Raise(new[] { remote.Id }, ChangeSource.Remote);
        return result;
    }
}
