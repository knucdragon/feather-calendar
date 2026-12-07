using System.Net.Http;
using System.Net.NetworkInformation;
using FeatherCalendar.App.Ui;

namespace FeatherCalendar.App.Services;

internal enum SyncState { Off, Idle, Syncing, Error }

/// <summary>자체 동기화 운영: 45초마다, 고친 뒤 3초 뒤, 인터넷이 다시 붙을 때 동기화</summary>
internal sealed class SyncService : IDisposable
{
    private readonly AppHost _host;
    private SyncEngine? _engine;
    private FirebaseAuthClient? _auth;
    private Timer? _timer;
    private CancellationTokenSource _cts = new();
    private int _failures;

    public SyncService(AppHost host)
    {
        _host = host;
        NetworkChange.NetworkAvailabilityChanged += (_, e) => { if (e.IsAvailable) Trigger(2000); };
    }

    public SyncState State { get; private set; } = SyncState.Off;
    public string? LastError { get; private set; }
    public DateTime? LastSyncLocal => _host.Settings.LastSyncUtc?.ToLocalTime();
    public event Action? StateChanged;
    public string? SpaceId => _engine?.SpaceId;

    public string? CurrentCode()
    {
        var p = _host.Settings.SyncCodeProtected;
        return p == null ? null : _host.Protector.Unprotect(p);
    }

    public void Start()
    {
        var code = CurrentCode();
        if (!_host.Settings.SyncEnabled || code == null || !SyncCrypto.IsValid(SyncCrypto.Normalize(code)))
        {
            SetState(SyncState.Off);
            return;
        }
        var refresh = _host.Settings.SyncAuthRefreshProtected is string rp ? _host.Protector.Unprotect(rp) : null;
        _auth = new FirebaseAuthClient(_host.Http, FirebaseConfig.Default, refresh);
        _auth.RefreshTokenChanged += t => _host.Dispatcher.BeginInvoke(new Action(() =>
        {
            _host.Settings.SyncAuthRefreshProtected = _host.Protector.Protect(t);
            _host.SaveSettings();
        }));
        var remote = new FirestoreRemote(_host.Http, FirebaseConfig.Default, _auth);
        _engine = new SyncEngine(_host.Store, remote, new SyncCrypto(code));
        _timer ??= new Timer(_ => _ = RunAsync(), null, 1500, 45_000);
        _timer.Change(1500, 45_000);
        SetState(SyncState.Idle);
    }

    /// <summary>새 동기화 공간 만들기 (첫 기기)</summary>
    public string CreateSpace()
    {
        var code = SyncCrypto.NewCode();
        Enable(code);
        return code;
    }

    /// <summary>다른 기기에서 만든 코드로 들어가기</summary>
    public void Join(string code)
    {
        var n = SyncCrypto.Normalize(code);
        if (!SyncCrypto.IsValid(n)) throw new ArgumentException("동기화 코드는 25자예요. 다시 확인해 주세요");
        Enable(SyncCrypto.Format(n));
    }

    private void Enable(string code)
    {
        Stop();
        _host.Settings.SyncCodeProtected = _host.Protector.Protect(code);
        _host.Settings.SyncEnabled = true;
        _host.Settings.LastSyncUtc = null;
        _host.SaveSettings();
        _host.Store.ResetSyncState(); // 이 기기 자료를 모두 새 공간에 올림 (같은 항목은 합쳐짐)
        Start();
        Trigger(300);
    }

    public void Disable()
    {
        Stop();
        _host.Settings.SyncEnabled = false;
        _host.SaveSettings();
        SetState(SyncState.Off);
    }

    private void Stop()
    {
        _cts.Cancel();
        _cts = new CancellationTokenSource();
        _timer?.Change(Timeout.Infinite, Timeout.Infinite);
        _engine = null;
    }

    /// <summary>곧 동기화 (고친 뒤 등)</summary>
    public void Trigger(int delayMs = 3000)
    {
        if (_engine == null || _timer == null) return;
        _timer.Change(Math.Max(0, delayMs), 45_000);
    }

    private void SetState(SyncState s, string? error = null)
    {
        State = s;
        LastError = error;
        _host.Dispatcher.BeginInvoke(new Action(() => StateChanged?.Invoke()));
    }

    private async Task RunAsync()
    {
        var engine = _engine;
        if (engine == null) return;
        var ct = _cts.Token;
        try
        {
            SetState(SyncState.Syncing);
            var report = await engine.SyncOnceAsync(ct);
            if (report == null) return;
            if (_failures > 0) _timer?.Change(45_000, 45_000); // 실패 뒤 늘렸던 간격을 되돌림
            _failures = 0;
            var finished = DateTime.UtcNow;
            // 설정은 화면 스레드에서만 고쳐 저장 (동시에 고치다 저장이 깨지지 않게)
            _host.Dispatcher.BeginInvoke(new Action(() => { _host.Settings.LastSyncUtc = finished; _host.SaveSettings(); }));
            SetState(SyncState.Idle);
            if (report.Conflicts.Count > 0)
                _host.Dispatcher.BeginInvoke(new Action(() => _host.Toast("다른 기기와 동시에 고쳤어요",
                    $"{string.Join(", ", report.Conflicts.Take(3))} — 나중에 고친 내용을 남기고, 이전 내용은 '변경 이력'에 보관했어요.",
                    () => _host.OpenHistory(0))));
            if (report.Unreadable > 0) Diagnostics.Log($"sync: 읽지 못한 항목 {report.Unreadable}건");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { } // 끄거나 코드를 바꿔서 멈춘 것
        catch (Exception ex)
        {
            _failures++;
            Diagnostics.Log("sync: " + ex.Message);
            // 응답 시간 초과(TaskCanceledException)도 연결 문제로 봄 — 그냥 두면 '맞추는 중'에 멈춰 보임
            var msg = ex is HttpRequestException or OperationCanceledException ? "인터넷 연결을 확인해 주세요" : ex.Message;
            SetState(SyncState.Error, msg);
            // 계속 실패하면 간격을 늘림 (최대 10분, 다음 번 주기도 같이 늘림)
            var wait = Math.Min(600_000, 45_000 * (1 << Math.Min(_failures - 1, 4)));
            _timer?.Change(wait, wait);
        }
    }

    public async Task SyncNowAsync()
    {
        Trigger(0);
        await Task.Delay(100);
    }

    public void Dispose()
    {
        Stop();
        _timer?.Dispose();
    }
}
