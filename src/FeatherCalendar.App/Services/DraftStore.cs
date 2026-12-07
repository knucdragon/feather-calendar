using System.Text.Json;
using FeatherCalendar.App.Ui;

namespace FeatherCalendar.App.Services;

/// <summary>쓰는 중인 내용 한 건 (일정·할 일 편집 창, 빠른 입력)</summary>
internal sealed class Draft
{
    /// <summary>event:{아이디}@{날짜} · event:new:{번호} · gevent:{구글 키} · todo:{아이디} · todo:new:{번호} · quick</summary>
    public string Key { get; set; } = "";
    /// <summary>event · todo · quick</summary>
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTime SavedUtc { get; set; }
    public Dictionary<string, string?> Fields { get; set; } = new();

    public string? this[string key] => Fields.TryGetValue(key, out var v) ? v : null;
}

/// <summary>
/// 작성 중 임시 보관함 — 쓰는 동안 1.5초마다 drafts.json에 바로 써 둠.
/// 저장하지 않고 꺼지거나(정전·강제 종료 등) 창이 닫혀도 다음에 켜면 이어 쓸 수 있음
/// </summary>
internal sealed class DraftStore
{
    private readonly string _path;
    private readonly Dictionary<string, Draft> _drafts = new();
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(14);

    public DraftStore(string dataDir)
    {
        _path = Path.Combine(dataDir, "drafts.json");
        var list = SafeFile.ReadJson(_path, t => JsonSerializer.Deserialize<List<Draft>>(t, Json.Options));
        var cutoff = DateTime.UtcNow - KeepFor;
        if (list != null)
            foreach (var d in list.Where(d => d.SavedUtc >= cutoff && d.Key.Length > 0)) _drafts[d.Key] = d;
    }

    public Draft? Get(string key) => _drafts.TryGetValue(key, out var d) ? d : null;

    /// <summary>편집 창으로 이어 쓸 것 (빠른 입력 제외)</summary>
    public List<Draft> Unfinished() => _drafts.Values.Where(d => d.Kind is "event" or "todo").OrderBy(d => d.SavedUtc).ToList();

    public void Put(Draft d)
    {
        d.SavedUtc = DateTime.UtcNow;
        _drafts[d.Key] = d;
        Write();
    }

    public void Remove(string key)
    {
        if (_drafts.Remove(key)) Write();
    }

    private void Write()
    {
        try { SafeFile.WriteAllText(_path, JsonSerializer.Serialize(_drafts.Values.ToList(), Json.Options)); }
        catch (Exception ex) { Diagnostics.Log("draft: " + ex.Message); }
    }
}

/// <summary>
/// 편집 창 자동 저장 도우미: 내용을 1.5초마다 살펴 바뀌었으면 임시 보관함에 써 두고,
/// 저장하지 않고 닫으려 하면 물어봄. 끝낼 때(로그오프 포함)는 묻지 않고 보관만 함
/// </summary>
internal sealed class DraftKeeper
{
    private readonly AppHost _host;
    private readonly FeatherWindow _window;
    private readonly string _kind;
    private readonly Func<Dictionary<string, string?>> _capture;
    private readonly Func<string> _title;
    private readonly Action _save;
    private readonly System.Windows.Threading.DispatcherTimer _timer;
    private Dictionary<string, string?> _original = new();
    private string? _lastSaved;
    private bool _finished;
    private bool _asking;

    public string Key { get; private set; }

    public DraftKeeper(AppHost host, FeatherWindow window, string key, string kind,
        Func<Dictionary<string, string?>> capture, Func<string> title, Action save)
    {
        _host = host;
        _window = window;
        Key = key;
        _kind = kind;
        _capture = capture;
        _title = title;
        _save = save;
        _timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1.5) };
        _timer.Tick += (_, _) => Keep();
        window.Closing += OnClosing;
        window.Closed += (_, _) => _timer.Stop();
    }

    /// <summary>처음 내용을 기억하고 지켜보기 시작 (창을 다 만든 뒤).
    /// recaptureOnLoad: 창이 화면에 뜬 뒤 고르기 칸 등이 모양을 맞추며 바뀐 것을 '고침'으로 보지 않게 한 번 더 기억함</summary>
    public void Start(bool recaptureOnLoad = true)
    {
        _original = _capture();
        if (recaptureOnLoad)
            _window.Loaded += (_, _) => _window.Dispatcher.BeginInvoke(new Action(() => { if (_lastSaved == null) _original = _capture(); }),
                System.Windows.Threading.DispatcherPriority.ContextIdle);
        _timer.Start();
    }

    public bool Changed => !Same(_capture(), _original);

    /// <summary>저장했거나 지웠음 — 임시 보관함에서 빼고 더 묻지 않음</summary>
    public void Finish()
    {
        _finished = true;
        _timer.Stop();
        _host.Drafts.Remove(Key);
    }

    /// <summary>지금 내용을 임시 보관함에 (바뀐 것이 있을 때만)</summary>
    public void Keep()
    {
        if (_finished) return;
        try
        {
            var now = _capture();
            if (Same(now, _original))
            {
                if (_lastSaved != null) { _host.Drafts.Remove(Key); _lastSaved = null; }
                return;
            }
            var sig = Sig(now);
            if (sig == _lastSaved) return;
            _host.Drafts.Put(new Draft { Key = Key, Kind = _kind, Title = _title(), Fields = now });
            _lastSaved = sig;
        }
        catch (Exception ex) { Diagnostics.Log("draft keep: " + ex.Message); }
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_finished) return;
        if (_host.ShuttingDown) { Keep(); return; } // 끝내는 중: 묻지 않고 보관 → 다음에 켜면 이어 쓰기
        if (!Changed) { _host.Drafts.Remove(Key); return; }
        Keep();
        e.Cancel = true;
        if (_asking) return;
        _asking = true;
        _window.Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                int c = Ask.Choice(_window, Emo.Floppy, "저장하지 않은 내용이 있어요", "닫기 전에 저장할까요?",
                    ("계속 쓰기", null), ("저장 안 함", null), ("저장", "Primary"));
                if (c == 1) { Finish(); _window.Close(); }
                else if (c == 2) _save();
            }
            finally { _asking = false; }
        }));
    }

    private static string Sig(Dictionary<string, string?> d) =>
        string.Join("\u001e", d.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "\u001f" + kv.Value));

    private static bool Same(Dictionary<string, string?> a, Dictionary<string, string?> b) => Sig(a) == Sig(b);
}
