using System.Net.Http;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Text.RegularExpressions;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using FeatherCalendar.Core.Naver;

namespace FeatherCalendar.App.Windows;

/// <summary>
/// 네이버 연결 칸: 네이버 아이디 + 애플리케이션 비밀번호 → [연결하기].
/// 설정 화면과 따라 하기 안내 마지막 장면에서 같이 씀.
/// 복사해 둔 애플리케이션 비밀번호가 클립보드에 있으면 알아채고 [붙여넣기]를 띄움 (값은 화면·기록 어디에도 안 남김)
/// </summary>
internal sealed class NaverConnectForm
{
    private readonly AppHost _host;
    private readonly Window _owner;
    private readonly TextBox _id;
    private readonly PasswordBox _pw = new();
    private readonly TextBlock _pwHint;
    private readonly Border _clipNotice;
    private readonly TextBlock _status = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 8, 0, 0), Visibility = Visibility.Collapsed };
    private readonly Button _connect;
    private string? _clipCandidate;
    private string? _clipDismissed;
    private bool _busy;

    public FrameworkElement View { get; }
    public event Action<GoogleAccountInfo, bool>? Connected; // (계정, 클립보드를 지웠는지)

    /// <summary>애플리케이션 비밀번호처럼 생긴 글 (영문·숫자 10~20자, 띄어쓰기·- 무시)</summary>
    private static readonly Regex Shape = new("^[A-Za-z0-9]{10,20}$", RegexOptions.Compiled);

    public NaverConnectForm(AppHost host, Window owner, string? presetId)
    {
        _host = host;
        _owner = owner;
        var (idHost, id) = U.Input(presetId ?? "", "네이버 아이디 (예: featherx)");
        _id = id;
        var pwHost = new Grid();
        pwHost.Children.Add(_pw);
        _pwHint = new TextBlock
        {
            Text = "애플리케이션 비밀번호 (복사한 것을 Ctrl+V)", Foreground = Theme.Brush(Theme.Faint), IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(13, 0, 0, 0), FontSize = 13.5,
        };
        pwHost.Children.Add(_pwHint);
        _pw.PasswordChanged += (_, _) =>
        {
            _pwHint.Visibility = _pw.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_pw.Password.Length > 0) _clipNotice!.Visibility = Visibility.Collapsed;
        };
        _pw.KeyDown += (_, e) => { if (e.Key == Key.Enter) Connect(); };
        _id.KeyDown += (_, e) => { if (e.Key == Key.Enter) { if (_pw.Password.Length == 0) _pw.Focus(); else Connect(); } };

        var paste = U.Btn(Emo.Clipboard, "붙여넣기", () => PasteFromClipboard(true), "PrimaryPill", "복사해 둔 애플리케이션 비밀번호를 넣어요", 15);
        _clipNotice = U.Notice(Emo.Clipboard, "복사한 애플리케이션 비밀번호가 있는 것 같아요", "붙여 넣을까요? (아니면 그냥 두세요)", paste, Theme.AccentSoft);
        _clipNotice.Margin = new Thickness(0, 10, 0, 0);
        _clipNotice.Visibility = Visibility.Collapsed;

        _connect = U.Btn(Emo.Link, "연결하기", Connect, "PrimaryPill", "네이버 캘린더 서버에 맞는지 바로 확인해요", 15);
        _connect.HorizontalAlignment = HorizontalAlignment.Left;
        _connect.Margin = new Thickness(0, 12, 0, 0);

        var idRow = U.Field("아이디", idHost, null, 92);
        var pwRow = U.Field("앱 비밀번호", pwHost, null, 92);
        pwRow.Margin = new Thickness(0, 8, 0, 0);
        View = U.V(idRow, pwRow, _clipNotice, _connect, _status,
            U.Hint("네이버 로그인 비밀번호가 아니라, 네이버 보안설정에서 만든 '애플리케이션 비밀번호'예요. 이 PC에만 암호화해 보관하고 다른 기기로 보내지 않아요."));

        // 창이 다시 앞에 올 때마다 클립보드 확인 (화면에 붙어 있는 동안만)
        View.Loaded += (_, _) => { _owner.Activated -= OnOwnerActivated; _owner.Activated += OnOwnerActivated; CheckClipboard(); };
        View.Unloaded += (_, _) => _owner.Activated -= OnOwnerActivated;
    }

    public void FocusFirst()
    {
        if (_id.Text.Length == 0) _id.Focus();
        else _pw.Focus();
    }

    private void OnOwnerActivated(object? s, EventArgs e) => CheckClipboard();

    private static string Clean(string? s) => (s ?? "").Trim().Replace(" ", "").Replace("-", "");

    private static string? ClipboardText()
    {
        try { return Clipboard.ContainsText() ? Clipboard.GetText() : null; }
        catch { return null; } // 다른 프로그램이 클립보드를 쥐고 있을 때
    }

    /// <summary>클립보드에 애플리케이션 비밀번호처럼 생긴 글이 있으면 그 글 (없으면 null)</summary>
    public static string? Candidate(string? id = null)
    {
        var c = Clean(ClipboardText());
        bool looks = c.Length > 0 && Shape.IsMatch(c) && c.Any(char.IsLetter) && !string.Equals(c, Clean(id), StringComparison.OrdinalIgnoreCase);
        return looks ? c : null;
    }

    /// <summary>클립보드에 비밀번호처럼 생긴 글이 있으면 [붙여넣기] 띠를 보여 줌</summary>
    public bool CheckClipboard()
    {
        if (_busy || _pw.Password.Length > 0) return false;
        var c = Candidate(_id.Text);
        _clipCandidate = c != null && c != _clipDismissed ? c : null;
        _clipNotice.Visibility = _clipCandidate != null ? Visibility.Visible : Visibility.Collapsed;
        return _clipCandidate != null;
    }

    public void PasteFromClipboard(bool fromButton)
    {
        var c = _clipCandidate ?? Clean(ClipboardText());
        if (c.Length == 0) return;
        _pw.Password = c;
        _clipNotice.Visibility = Visibility.Collapsed;
        _clipDismissed = c;
        if (fromButton) (_id.Text.Trim().Length == 0 ? (Control)_id : _connect).Focus();
    }

    private void Fail(string msg)
    {
        _status.Text = msg;
        _status.Foreground = Theme.Brush(Theme.Holiday);
        _status.Visibility = Visibility.Visible;
    }

    private async void Connect()
    {
        if (_busy) return;
        if (_id.Text.Trim().Length == 0) { Fail("네이버 아이디를 넣어 주세요"); _id.Focus(); return; }
        if (_pw.Password.Trim().Length == 0) { Fail("애플리케이션 비밀번호를 넣어 주세요 (복사했다면 Ctrl+V)"); _pw.Focus(); return; }
        _busy = true;
        _connect.IsEnabled = false;
        _status.Text = "네이버 캘린더에 확인하는 중…";
        _status.Foreground = Theme.Brush(Theme.Sub);
        _status.Visibility = Visibility.Visible;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            var pw = _pw.Password;
            var acc = await _host.Google.ConnectNaverAsync(_id.Text, pw, cts.Token);
            // 클립보드에 남은 비밀번호는 지움 (다른 곳에 잘못 붙여 넣지 않게)
            bool cleared = false;
            if (Clean(ClipboardText()) == Clean(pw))
                try { Clipboard.Clear(); cleared = true; } catch { }
            _pw.Clear();
            _status.Visibility = Visibility.Collapsed;
            _host.Google.Invalidate();
            _host.EnsureGoogleRange(null);
            _host.RefreshAll();
            Connected?.Invoke(acc, cleared);
        }
        catch (OperationCanceledException) { Fail("네이버 캘린더가 오래 답하지 않아요. 잠시 뒤 다시 눌러 주세요"); }
        catch (HttpRequestException) { Fail("네이버 캘린더 서버에 닿지 못했어요. 인터넷 연결을 확인해 주세요"); }
        catch (Exception ex) { Fail(ex.Message); }
        finally
        {
            _busy = false;
            _connect.IsEnabled = true;
        }
    }
}

/// <summary>
/// 네이버 연결 따라 하기 안내 — 네이버 화면을 우리 그림으로 다시 그려 장면마다 '여기를 눌러요'를 짚어 줌.
/// 저절로 넘어가고(다른 창에 다녀오면 그 장면에서 기다림), 마지막 장면에서 바로 연결까지
/// </summary>
internal sealed class NaverGuideWindow : FeatherWindow
{
    private static NaverGuideWindow? _open;
    /// <summary>시험 화면용: 움직임 없이 마지막 모습으로 그림</summary>
    internal static bool Still;
    public const string SecurityUrl = "https://nid.naver.com/user2/help/myInfoV2?m=viewSecurity&lang=ko_KR";

    private readonly AppHost _host;
    private readonly TextBlock _stepNo = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush(Theme.AccentDeep), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _title = new() { FontSize = 18, FontWeight = FontWeights.Bold, Foreground = Theme.Brush(Theme.Ink), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock _desc = new() { FontSize = 13.5, Foreground = Theme.Brush(Theme.Ink), TextWrapping = TextWrapping.Wrap, LineHeight = 21, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Border _stage = new() { Height = Art.H + 2, Margin = new Thickness(0, 14, 0, 0), Background = Brushes.Transparent };
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _bar = new() { Height = 3, CornerRadius = new CornerRadius(2), Background = Theme.Brush(Theme.Accent), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
    private readonly Border _barTrack;
    private readonly Button _prev, _next, _play;
    private readonly TextBlock _playState = new() { FontSize = 12, Foreground = Theme.Brush(Theme.Sub), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly NaverConnectForm _form;
    private readonly List<Scene> _scenes;
    private int _index;
    private double _elapsed;
    private bool _playing = true;
    private bool _done;
    private FrameworkElement? _finalStage;
    private readonly string? _clipAtOpen; // 창을 열 때 이미 클립보드에 있던 글 (이것으로는 마지막 장면으로 건너뛰지 않음)

    private sealed record Scene(string Title, string Desc, Func<Art>? Draw, double Seconds);

    public static void Open(AppHost host, string? presetId = null)
    {
        if (_open != null) { _open.ShowAndFocus(); return; }
        _open = new NaverGuideWindow(host, presetId);
        _open.PlaceBesideSettings();
        _open.ShowAndFocus();
    }

    /// <summary>설정 창이 떠 있으면 그 옆에 놓음 (겹치면 같은 바탕색이라 뒤 창 글자가 잘려 깨진 것처럼 보임)</summary>
    private void PlaceBesideSettings()
    {
        var s = Application.Current.Windows.OfType<SettingsWindow>().FirstOrDefault(w => w.IsVisible && w.WindowState == WindowState.Normal);
        if (s == null) return;
        var wa = SystemParameters.WorkArea;
        double sw = s.ActualWidth > 0 ? s.ActualWidth : s.Width, sh = s.ActualHeight > 0 ? s.ActualHeight : s.Height;
        bool settingsOnPrimary = s.Left >= wa.Left - 8 && s.Left + sw <= wa.Right + 8;
        double top = Math.Max(wa.Top, Math.Min(s.Top, wa.Bottom - Height));
        WindowStartupLocation = WindowStartupLocation.Manual;
        if (settingsOnPrimary && s.Left + sw + 12 + Width <= wa.Right) { Left = s.Left + sw + 12; Top = top; }
        else if (settingsOnPrimary && s.Left - 12 - Width >= wa.Left) { Left = s.Left - 12 - Width; Top = top; }
        else
        {
            // 옆에 자리가 없으면 비켜서 겹침 (테두리·제목줄이 보이게)
            Left = s.Left + 56;
            Top = s.Top + 44;
            if (settingsOnPrimary)
            {
                Left = Math.Max(wa.Left, Math.Min(Left, wa.Right - Width));
                Top = Math.Max(wa.Top, Math.Min(Top, wa.Bottom - Math.Min(Height, sh)));
            }
        }
    }

    /// <summary>시험 화면용: 장면 하나로 바로 가서 멈춤</summary>
    internal void ShowScene(int i)
    {
        _playing = false;
        Go(i);
    }

    internal int SceneCount => _scenes.Count;

    private NaverGuideWindow(AppHost host, string? presetId) : base("네이버 캘린더 연결 안내", 680, 668, Emo.Point)
    {
        _host = host;
        _form = new NaverConnectForm(host, this, presetId);
        _clipAtOpen = NaverConnectForm.Candidate();
        _form.Connected += (acc, cleared) => ShowDone(acc, cleared);
        _scenes = new List<Scene>
        {
            new("준비물은 두 가지, 3분이면 돼요",
                "네이버는 바깥 프로그램이 로그인 비밀번호를 쓰지 못하게 해요. 그래서 연결 전용 '애플리케이션 비밀번호'를 하나 만들어 깃털에 넣어요. 깃털은 네이버 로그인 비밀번호를 받지 않아요.",
                Intro, 9),
            new("[네이버 보안설정 열기]를 눌러요",
                "아래 단추를 누르면 브라우저에서 네이버ID의 '보안설정'이 열려요. 로그인이 안 돼 있으면 로그인부터 해요. 다른 화면이 나오면 네이버 첫 화면 › 오른쪽 위 프로필 › [내정보] › 왼쪽 [보안설정]으로 가요.",
                OpenSecurity, 10),
            new("'2단계 인증' 칸의 단추를 눌러요",
                "처음이면 [설정], 이미 쓰고 있으면 [관리]예요. 이미 2단계 인증을 쓰고 있다면 다음 장면(휴대폰 확인)은 건너뛰어도 돼요.",
                TwoStep, 9),
            new("처음이라면: 휴대폰 네이버 앱에서 [확인]",
                "네이버 비밀번호를 한 번 더 넣고, 인증 받을 휴대폰을 골라 [다음]을 누르면 휴대폰 네이버 앱에 알림이 와요. [확인]을 누르면 2단계 인증이 켜져요.",
                Phone, 10),
            new("'2단계 인증 관리' 화면 아래쪽으로 내려가요",
                "[관리]를 누르고 네이버 비밀번호를 다시 물어보면 넣어요 (이 비밀번호는 깃털에 넣는 게 아니에요). 화면 아래쪽에 '애플리케이션 비밀번호 생성'이 있어요.",
                Manage, 9),
            new("종류를 골라요",
                "'종류 선택' 목록에서 '아웃룩'을 골라요. '직접 입력'이 보이면 그것을 고르고 '깃털 캘린더'라고 적어도 좋아요 — 나중에 어떤 비밀번호인지 알아보기 쉬워요.",
                Kind, 9),
            new("[비밀번호 생성]을 눌러요",
                "종류를 고른 칸 옆(또는 아래)의 [비밀번호 생성]을 누르면 영문·숫자로 된 비밀번호가 나와요.",
                Generate, 7),
            new("나온 비밀번호를 복사해요",
                "비밀번호를 끌어서 고른 뒤 Ctrl+C로 복사해요. 이 화면을 벗어나면 다시 볼 수 없어요. 복사하고 깃털로 돌아오면 깃털이 알아채고 붙여 넣어 줘요.",
                Copy, 9),
            new("깃털에 넣고 [연결하기]",
                "네이버 아이디와 방금 복사한 애플리케이션 비밀번호를 넣어요. 연결되면 일정을 넣을 때 '네이버'나 '구글+네이버'를 고를 수 있어요.",
                null, 0),
        };

        // 단추들
        _prev = U.Btn("◀  이전", () => { Pause(); Go(_index - 1); }, "GhostPill", "이전 장면");
        _next = U.Btn("다음  ▶", () => { Pause(); Go(_index + 1); }, "PrimaryPill", "다음 장면");
        _play = U.Btn("멈추기", TogglePlay, "GhostPill", "저절로 넘기기를 멈추거나 다시 켜요");

        _barTrack = new Border { Height = 3, CornerRadius = new CornerRadius(2), Background = Theme.Brush(Theme.Line), Margin = new Thickness(0, 10, 0, 0), Child = _bar };

        var head = new DockPanel();
        var stepChip = new Border { Background = Theme.Brush(Theme.AccentSoft), CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 3, 9, 3), Child = _stepNo, HorizontalAlignment = HorizontalAlignment.Left };
        head.Children.Add(stepChip);

        var controls = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var left = U.H(_play, _playState);
        left.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(left, Dock.Left);
        controls.Children.Add(left);
        var right = U.H(_prev, _next);
        _next.Margin = new Thickness(0);
        DockPanel.SetDock(right, Dock.Right);
        controls.Children.Add(right);
        controls.Children.Add(_dots);

        var note = U.Hint("네이버 화면은 알아보기 쉽게 다시 그린 그림이라 실제 화면과 글자·자리가 조금 다를 수 있어요.");
        var body = U.V(head, _title, _desc, _stage, _barTrack, controls, note);
        SetBody(body, true, new Thickness(22, 2, 22, 10));

        var openBtn = U.Btn(Emo.LockKey, "네이버 보안설정 열기", OpenNaver, "PrimaryPill", "브라우저에서 네이버ID › 보안설정을 열어요", 16);
        var close = U.Btn("닫기", Close, "Ghost");
        SetFooter(new UIElement[] { openBtn }, new UIElement[] { close });

        // 옆에 띄워 두기 (브라우저를 보며 따라 할 때)
        var pin = U.IconBtn(Emo.Pushpin, () => { }, "다른 창 위에 띄워 두기", 32, 16);
        pin.Click += (_, _) =>
        {
            Topmost = !Topmost;
            pin.Background = Topmost ? Theme.Brush(Theme.AccentSoft) : Brushes.Transparent;
        };
        WindowChrome.SetIsHitTestVisibleInChrome(pin, true);
        pin.Margin = new Thickness(0, 0, 4, 0);
        HeadExtras.Children.Add(pin);
        _pin = pin;

        _timer.Tick += (_, _) => Tick();
        Activated += (_, _) =>
        {
            // 네이버에서 비밀번호를 새로 복사하고 돌아왔으면 바로 마지막 장면으로
            if (!_done && _index < _scenes.Count - 1 && NaverConnectForm.Candidate() is string c && c != _clipAtOpen) { Pause(); Go(_scenes.Count - 1); }
            UpdatePlayState();
        };
        Deactivated += (_, _) => UpdatePlayState();
        Closed += (_, _) => { _timer.Stop(); _open = null; };
        PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.FocusedElement is TextBox or PasswordBox) return;
            if (e.Key == Key.Right) { Pause(); Go(_index + 1); e.Handled = true; }
            else if (e.Key == Key.Left) { Pause(); Go(_index - 1); e.Handled = true; }
            else if (e.Key == Key.Space) { TogglePlay(); e.Handled = true; }
        };
        Go(0);
        _timer.Start();
    }

    private readonly Button _pin;

    // ───────────── 넘기기 ─────────────

    private bool Waiting => !IsActive || _stage.IsMouseOver;

    private void Tick()
    {
        var s = _scenes[_index];
        if (!_playing || s.Seconds <= 0) return;
        if (Waiting) { UpdatePlayState(); return; }
        _elapsed += 0.1;
        double w = _barTrack.ActualWidth;
        _bar.Width = Math.Max(0, Math.Min(w, w * _elapsed / s.Seconds));
        if (_elapsed >= s.Seconds) Go(_index + 1);
        else UpdatePlayState();
    }

    private void TogglePlay()
    {
        _playing = !_playing;
        if (_playing && _index >= _scenes.Count - 1) Go(0);
        UpdatePlayState();
    }

    private void Pause()
    {
        _playing = false;
        UpdatePlayState();
    }

    private void UpdatePlayState()
    {
        var s = _scenes[_index];
        bool last = s.Seconds <= 0;
        _play.Content = _playing && !last ? "멈추기" : "저절로 넘기기";
        _play.Visibility = _done || last ? Visibility.Hidden : Visibility.Visible;
        _playState.Text = _done || last ? "" : !_playing ? "[다음]을 눌러 넘겨요"
            : !IsActive ? "다른 창에 다녀오는 동안 기다려요"
            : _stage.IsMouseOver ? "그림을 보는 동안 기다려요"
            : $"{Math.Max(1, Math.Ceiling(s.Seconds - _elapsed))}초 뒤 다음 장면";
        _barTrack.Visibility = last || _done ? Visibility.Hidden : Visibility.Visible;
    }

    private void Go(int i)
    {
        if (_done || i < 0 || i >= _scenes.Count) return;
        _index = i;
        _elapsed = 0;
        _bar.Width = 0;
        var s = _scenes[i];
        _stepNo.Text = $"{i + 1} / {_scenes.Count}";
        _title.Text = s.Title;
        _desc.Text = s.Desc;
        if (s.Draw != null)
        {
            var art = s.Draw();
            art.Decorate();
            _stage.Height = Art.H + 2;
            _stage.Child = art.C;
        }
        else
        {
            // 연결 칸은 한 번만 만들어 다시 씀 (쓰던 글 그대로)
            _stage.Height = double.NaN;
            _stage.MinHeight = Art.H + 2;
            _stage.Child = _finalStage ??= FinalStage();
        }
        _prev.IsEnabled = i > 0;
        _next.Visibility = i < _scenes.Count - 1 ? Visibility.Visible : Visibility.Collapsed;
        if (i == _scenes.Count - 1) Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(_form.FocusFirst));
        // 점: 누르면 그 장면으로
        _dots.Children.Clear();
        for (int k = 0; k < _scenes.Count; k++)
        {
            int kk = k;
            var dot = new Border
            {
                Width = k == i ? 18 : 8, Height = 8, CornerRadius = new CornerRadius(4), Margin = new Thickness(3, 0, 3, 0), Cursor = Cursors.Hand,
                Background = Theme.Brush(k == i ? Theme.Accent : k < i ? Theme.Mix(Theme.Accent, Colors.White, 0.55) : Theme.LineStrong),
                ToolTip = _scenes[k].Title, Padding = new Thickness(0),
            };
            dot.MouseLeftButtonUp += (_, _) => { Pause(); Go(kk); };
            _dots.Children.Add(dot);
        }
        UpdatePlayState();
    }

    private void OpenNaver()
    {
        AppHost.OpenUrl(SecurityUrl);
        // 브라우저 옆에 띄워 두고 한 장면씩 넘기며 따라 하게
        Pause();
        if (_index < 2) Go(2);
        Topmost = true;
        _pin.Background = Theme.Brush(Theme.AccentSoft);
        var wa = SystemParameters.WorkArea;
        if (WindowState == WindowState.Normal && wa.Width > Width + 400)
        {
            Left = wa.Right - Width - 12;
            Top = Math.Max(wa.Top + 12, Math.Min(Top, wa.Bottom - Height - 12));
        }
    }

    private FrameworkElement FinalStage()
    {
        var card = U.Card(_form.View, 18);
        card.Background = Theme.Brush(Theme.GroupBack);
        card.VerticalAlignment = VerticalAlignment.Top;
        var mascot = Emo.Img(Emo.MascotCheer, 92);
        mascot.VerticalAlignment = VerticalAlignment.Bottom;
        mascot.Margin = new Thickness(16, 0, 0, 0);
        var g = new DockPanel();
        DockPanel.SetDock(mascot, Dock.Right);
        g.Children.Add(mascot);
        g.Children.Add(card);
        return g;
    }

    private void ShowDone(GoogleAccountInfo acc, bool cleared)
    {
        _done = true;
        _playing = false;
        Topmost = false;
        _pin.Background = Brushes.Transparent;
        int n = acc.Calendars.Count;
        _stepNo.Text = "연결 완료";
        _title.Text = "네이버 캘린더를 연결했어요";
        _desc.Text = $"{NaverEvents.Display(acc.Email)} · 달력 {n}개를 찾았어요. 이제 일정을 넣을 때 '네이버'나 '구글+네이버'를 고를 수 있어요."
                     + (cleared ? " 복사해 둔 비밀번호는 클립보드에서 지웠어요." : "");
        var settingsBtn = U.Btn(Emo.Gear, "보일 달력 고르기", () => { _host.OpenSettings("naver"); Close(); }, "GhostPill", "설정 › 네이버 캘린더", 15);
        var newBtn = U.Btn(Emo.Plus, "일정 넣어 보기", () => { Close(); _host.OpenQuickAdd(); }, "PrimaryPill", null, 15);
        var buttons = U.H(settingsBtn, newBtn);
        buttons.HorizontalAlignment = HorizontalAlignment.Center;
        buttons.Margin = new Thickness(0, 16, 0, 0);
        var v = U.V(Emo.Img(Emo.MascotHappy, 120), buttons);
        v.HorizontalAlignment = HorizontalAlignment.Center;
        v.VerticalAlignment = VerticalAlignment.Center;
        _stage.Height = Art.H + 2;
        _stage.Child = v;
        _dots.Children.Clear();
        _prev.Visibility = _next.Visibility = Visibility.Collapsed;
        UpdatePlayState();
        SettingsWindow.RefreshIfShowing("naver");
        _host.Toast("네이버 캘린더를 연결했어요", $"{NaverEvents.Display(acc.Email)} · 달력 {n}개", null);
    }

    // ───────────── 장면 그림 ─────────────

    private const string Green = "#03C75A", GreenSoft = "#E6F8EE", Gray = "#F2F3F5", Ink = "#2A2C33", Sub = "#868B95", Line = "#E5E7EB";

    private static Art Intro()
    {
        var a = new Art();
        (string Emo, string Title, string Sub)[] cards =
        {
            (Ui.Emo.Key, "네이버 아이디", "평소 쓰는 네이버 로그인 아이디"),
            (Ui.Emo.Phone, "휴대폰 네이버 앱", "2단계 인증을 처음 켤 때 한 번 [확인]"),
            (Ui.Emo.Clock, "3분", "비밀번호를 만들어 붙여넣기까지"),
        };
        for (int i = 0; i < cards.Length; i++)
        {
            double x = 16 + i * 192;
            var box = a.Box(x, 14, 180, 190, "#FFFFFF", "#ECE6DC", 16);
            var img = Ui.Emo.Img(cards[i].Emo, 46);
            a.Add(img, x + 67, 36);
            a.Text(x + 16, 100, cards[i].Title, 15.5, Ink, true, 148, center: true);
            a.Text(x + 16, 128, cards[i].Sub, 12.5, Sub, false, 148, center: true);
        }
        var shield = a.Box(16, 222, 568, 84, "#E3F6EE", null, 16);
        a.Add(Ui.Emo.Img(Ui.Emo.Shield, 34), 34, 247);
        a.Text(84, 238, "깃털은 네이버 로그인 비밀번호를 받지 않아요", 14, Ink, true);
        a.Text(84, 262, "연결 전용 비밀번호만 이 PC에 암호화해 보관하고, 필요 없어지면 네이버에서 언제든 지울 수 있어요.", 12.5, "#3F6B58", false, 480);
        return a;
    }

    private static Art OpenSecurity()
    {
        var a = new Art();
        // 깃털 안내 창 아래 단추 줄
        a.Box(16, 12, 568, 64, "#F7F4EE", "#E2DBCF", 14);
        a.Add(Ui.Emo.Img(Ui.Emo.Point, 22), 32, 33);
        a.Text(62, 34, "네이버 캘린더 연결 안내", 13, Ink, true);
        var btn = a.Button(330, 26, 176, 36, "네이버 보안설정 열기", "#4F6BED", "#FFFFFF", target: true, size: 13);
        a.Button(514, 26, 56, 36, "닫기", "#F7F4EE", Sub, size: 12.5);
        // 열리는 브라우저
        a.Text(286, 86, "▼", 14, "#B5B8C0");
        a.Browser(60, 108, 480, 206, "nid.naver.com › 보안설정");
        a.Text(84, 160, "네이버 로그인", 15, Ink, true);
        a.Box(84, 190, 230, 30, "#FFFFFF", Line, 6);
        a.Text(94, 197, "아이디", 12, "#B5B8C0");
        a.Box(84, 226, 230, 30, "#FFFFFF", Line, 6);
        a.Text(94, 233, "비밀번호", 12, "#B5B8C0");
        a.Button(84, 264, 230, 32, "로그인", Green, "#FFFFFF", size: 13);
        a.Text(334, 194, "로그인이 안 돼 있으면\n먼저 로그인해요", 12.5, Sub, false, 190);
        return a;
    }

    /// <summary>네이버ID 화면 틀: 왼쪽 메뉴와 제목</summary>
    private static void NidFrame(Art a, string title, string url = "nid.naver.com › 보안설정")
    {
        a.Browser(0, 0, Art.W, Art.H, url);
        a.Text(18, 46, "네이버ID", 15, Green, true);
        string[] menu = { "내프로필", "보안설정", "이력관리" };
        for (int i = 0; i < menu.Length; i++)
        {
            bool on = menu[i] == "보안설정";
            if (on) a.Box(12, 80 + i * 34, 120, 28, GreenSoft, null, 6);
            a.Text(24, 86 + i * 34, menu[i], 13, on ? "#029A46" : Sub, on);
        }
        a.Box(146, 44, 1, Art.H - 54, Line, null, 0);
        a.Text(164, 48, title, 16, Ink, true);
    }

    private static Art TwoStep()
    {
        var a = new Art();
        NidFrame(a, "보안설정");
        Row(a, 84, "비밀번호", "주기적으로 바꾸면 더 안전해요", "변경", false);
        Row(a, 146, "2단계 인증", "로그인할 때 휴대폰으로 한 번 더 확인", "설정 / 관리", true);
        Row(a, 236, "로그인 차단", "다른 나라·지역에서의 로그인 막기", "설정", false);
        return a;
    }

    private static void Row(Art a, double y, string title, string sub, string button, bool target)
    {
        a.Box(160, y, 424, 54, target ? "#FFFFFF" : "#FBFBFC", target ? "#D9DCE1" : Line, 10);
        a.Text(176, y + 9, title, 13.5, Ink, true);
        a.Text(176, y + 29, sub, 11.5, Sub);
        double w = button.Length > 3 ? 92 : 56;
        a.Button(584 - 14 - w, y + 12, w, 30, button, target ? Green : Gray, target ? "#FFFFFF" : Ink, target, size: 12.5);
    }

    private static Art Phone()
    {
        var a = new Art();
        a.Browser(0, 0, 380, Art.H, "nid.naver.com › 2단계 인증");
        a.Text(20, 48, "2단계 인증 설정", 15.5, Ink, true);
        a.Text(20, 76, "인증 받을 기기를 골라 주세요", 12.5, Sub);
        a.Box(20, 104, 340, 44, "#FFFFFF", Green, 8, 1.5);
        a.Add(new Ellipse { Width = 14, Height = 14, Stroke = Theme.Brush(Green), StrokeThickness = 4.5, Fill = Brushes.White }, 34, 119);
        a.Text(58, 116, "내 휴대폰 (네이버 앱)", 13, Ink, true);
        a.Box(20, 156, 340, 44, "#FFFFFF", Line, 8);
        a.Add(new Ellipse { Width = 14, Height = 14, Stroke = Theme.Brush("#C9CDD3"), StrokeThickness = 1.5, Fill = Brushes.White }, 34, 171);
        a.Text(58, 168, "다른 기기", 13, Sub);
        a.Button(20, 262, 340, 38, "다음", Green, "#FFFFFF", size: 13.5);
        // 휴대폰
        a.Box(412, 6, 168, 308, "#2A2C33", null, 26);
        a.Box(420, 14, 152, 292, "#F7F4EE", null, 20);
        a.Box(470, 22, 52, 6, "#2A2C33", null, 3);
        a.Text(432, 44, "오후 2:14", 11, Sub);
        a.Box(428, 70, 136, 150, "#FFFFFF", "#E2DBCF", 14);
        a.Text(440, 82, "네이버", 11, Green, true);
        a.Text(440, 102, "2단계 인증 요청", 13, Ink, true);
        a.Text(440, 124, "이 기기에서 로그인을\n허용할까요?", 11.5, Sub, false, 116);
        a.Button(440, 172, 52, 32, "거부", Gray, Ink, size: 12);
        a.Button(500, 172, 52, 32, "확인", Green, "#FFFFFF", target: true, size: 12.5);
        a.Call = "휴대폰에서 [확인]";
        return a;
    }

    private static Art Manage()
    {
        var a = new Art();
        NidFrame(a, "2단계 인증 관리", "nid.naver.com › 2단계 인증 관리");
        a.Box(160, 82, 424, 62, "#FBFBFC", Line, 10);
        a.Text(176, 92, "인증 기기", 13.5, Ink, true);
        a.Text(176, 114, "내 휴대폰 · 사용 중", 11.5, Sub);
        a.Box(160, 152, 424, 52, "#FBFBFC", Line, 10);
        a.Text(176, 162, "백업 코드", 13.5, Ink, true);
        a.Text(176, 182, "휴대폰이 없을 때 쓰는 코드", 11.5, Sub);
        a.Box(160, 212, 424, 100, "#FFFFFF", "#D9DCE1", 10);
        a.Text(176, 224, "애플리케이션 비밀번호 생성", 14, Ink, true);
        a.Target = new Rect(168, 219, 214, 28);
        a.Text(176, 270, "아웃룩·캘린더 앱처럼 바깥 프로그램에 쓰는 비밀번호", 11.5, Sub);
        a.Text(520, 290, "▼ 아래로", 12, "#B5B8C0");
        a.Call = "여기까지 내려요";
        a.Right = true;
        return a;
    }

    private static void GenerateCard(Art a, out double comboX, out double comboY)
    {
        NidFrame(a, "애플리케이션 비밀번호 생성", "nid.naver.com › 2단계 인증 관리");
        a.Box(160, 82, 424, 228, "#FFFFFF", "#D9DCE1", 10);
        a.Text(176, 96, "어디에 쓸 비밀번호인가요?", 13, Ink, true);
        a.Text(176, 120, "종류 선택", 12, Sub);
        comboX = 176;
        comboY = 140;
    }

    private static Art Kind()
    {
        var a = new Art();
        GenerateCard(a, out var x, out var y);
        a.Box(x, y, 220, 32, "#FFFFFF", Green, 6, 1.5);
        a.Text(x + 12, y + 8, "종류를 골라 주세요", 12.5, Sub);
        a.Text(x + 198, y + 7, "▾", 13, Sub);
        // 펼친 목록
        a.Box(x, y + 36, 220, 108, "#FFFFFF", "#D9DCE1", 6);
        a.Box(x + 4, y + 40, 212, 30, GreenSoft, null, 4);
        a.Text(x + 14, y + 47, "아웃룩", 12.5, "#029A46", true);
        a.Text(x + 14, y + 81, "직접 입력", 12.5, Ink);
        a.Text(x + 14, y + 113, "그 밖의 종류…", 12.5, Sub);
        a.Target = new Rect(x + 4, y + 40, 212, 30);
        a.Call = "여기서 골라요";
        a.Right = true;
        return a;
    }

    private static Art Generate()
    {
        var a = new Art();
        GenerateCard(a, out var x, out var y);
        a.Box(x, y, 220, 32, "#FFFFFF", Line, 6);
        a.Text(x + 12, y + 8, "아웃룩", 12.5, Ink, true);
        a.Text(x + 198, y + 7, "▾", 13, Sub);
        a.Button(x + 232, y, 120, 32, "비밀번호 생성", Green, "#FFFFFF", target: true, size: 12.5);
        a.Text(x, y + 88, "만든 비밀번호는 네이버에서 언제든 지울 수 있어요\n(2단계 인증 관리 › 애플리케이션 비밀번호 관리)", 11.5, Sub, false, 380);
        return a;
    }

    private static Art Copy()
    {
        var a = new Art();
        GenerateCard(a, out var x, out var y);
        a.Box(x, y - 22, 392, 160, "#FFFFFF", null, 0);
        a.Text(x, y - 18, "애플리케이션 비밀번호가 만들어졌어요", 13, Ink, true);
        a.Box(x, y + 12, 392, 46, "#F7F9FA", "#D9DCE1", 8);
        // 선택(파랗게 칠한) 모양으로 그린 비밀번호 — 실제 값은 영문·숫자
        a.Box(x + 96, y + 22, 200, 26, "#CFE0FF", null, 3);
        a.Text(x + 106, y + 25, "●●●● ●●●● ●●●●", 15, Ink, true);
        a.Target = new Rect(x + 92, y + 18, 208, 34);
        a.Text(x, y + 94, "이 화면을 벗어나면 다시 확인할 수 없어요. 꼭 복사해 두세요.", 11.5, "#C2410C");
        a.Text(x, y + 116, "실제 화면에는 영문·숫자로 된 비밀번호가 보여요", 11.5, Sub);
        a.Call = "끌어서 고르고 Ctrl+C";
        return a;
    }

    // ───────────── 그림 도구 ─────────────

    /// <summary>장면 한 장 (600×320 고정 — 늘리지 않아 글자가 또렷함)</summary>
    private sealed class Art
    {
        public const double W = 600, H = 320;
        public readonly Canvas C = new() { Width = W, Height = H, ClipToBounds = false, HorizontalAlignment = HorizontalAlignment.Center };
        public Rect? Target;
        public string Call = "여기를 눌러요";
        public bool Right; // 손가락을 오른쪽에서 왼쪽으로 짚음 (아래가 붐빌 때)

        public T Add<T>(T e, double x, double y) where T : UIElement
        {
            Canvas.SetLeft(e, x);
            Canvas.SetTop(e, y);
            C.Children.Add(e);
            return e;
        }

        public Border Box(double x, double y, double w, double h, string bg, string? line = null, double r = 8, double thick = 1) =>
            Add(new Border
            {
                Width = w, Height = h, Background = Theme.Brush(bg), CornerRadius = new CornerRadius(r),
                BorderBrush = line != null ? Theme.Brush(line) : null, BorderThickness = new Thickness(line != null ? thick : 0),
            }, x, y);

        public TextBlock Text(double x, double y, string s, double size = 12, string fg = Ink, bool bold = false, double maxW = 0, bool center = false)
        {
            var t = new TextBlock { Text = s, FontSize = size, Foreground = Theme.Brush(fg), FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, FontFamily = Theme.Body };
            if (maxW > 0) { t.Width = center ? maxW : double.NaN; t.MaxWidth = maxW; t.TextWrapping = TextWrapping.Wrap; }
            if (center) t.TextAlignment = TextAlignment.Center;
            return Add(t, x, y);
        }

        public Border Button(double x, double y, double w, double h, string label, string bg, string fg, bool target = false, double size = 12)
        {
            var b = Box(x, y, w, h, bg, null, 7);
            b.Child = new TextBlock
            {
                Text = label, FontSize = size, FontWeight = FontWeights.Bold, Foreground = Theme.Brush(fg), FontFamily = Theme.Body,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            if (target) Target = new Rect(x, y, w, h);
            return b;
        }

        /// <summary>브라우저 창 틀 (탭·주소줄)</summary>
        public void Browser(double x, double y, double w, double h, string url)
        {
            Box(x, y, w, h, "#FFFFFF", "#DDD6CA", 12);
            var top = Box(x + 1, y + 1, w - 2, 34, "#F1EEE8", null, 0);
            top.CornerRadius = new CornerRadius(11, 11, 0, 0);
            Box(x, y + 35, w, 1, "#E5DFD4", null, 0);
            Box(x + 12, y + 7, w - 24, 22, "#FFFFFF", "#E2DBCF", 11);
            Add(Ui.Emo.Img(Ui.Emo.Lock, 11), x + 22, y + 12.5);
            Text(x + 38, y + 10.5, url, 11.5, Sub);
        }

        /// <summary>짚을 곳에 고리·손가락·말풍선을 얹고 움직임을 붙임</summary>
        public void Decorate()
        {
            if (Target is not Rect r) return;
            var accent = Theme.Brush(Theme.Accent);
            var glow = Add(new Border { Width = r.Width + 18, Height = r.Height + 18, CornerRadius = new CornerRadius(14), BorderBrush = accent, BorderThickness = new Thickness(5), Opacity = 0.35, IsHitTestVisible = false }, r.X - 9, r.Y - 9);
            if (!Still) glow.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.12, 0.55, TimeSpan.FromMilliseconds(750)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() });
            Add(new Border { Width = r.Width + 8, Height = r.Height + 8, CornerRadius = new CornerRadius(10), BorderBrush = accent, BorderThickness = new Thickness(2.5), IsHitTestVisible = false }, r.X - 4, r.Y - 4);

            // 손가락: 아래에 자리가 있으면 아래에서 위로 짚고, 없으면 위에서 아래로 (뒤집어서)
            const double hand = 34;
            bool right = Right;
            bool below = !right && r.Bottom + hand + 6 <= H + 10;
            double hx = right ? r.Right + 4 : Math.Min(W - hand, r.X + r.Width * 0.62 - hand * 0.3);
            double hy = right ? r.Y + r.Height / 2 - hand / 2 : below ? r.Bottom + 2 : r.Y - hand - 2;
            var img = Ui.Emo.Img(Ui.Emo.Point, hand);
            img.IsHitTestVisible = false;
            var enter = Still ? new TranslateTransform() : new TranslateTransform(right ? 80 : 90, right ? 0 : below ? 70 : -70);
            var tap = new TranslateTransform();
            var tg = new TransformGroup();
            if (right) tg.Children.Add(new RotateTransform(-90, hand / 2, hand / 2));
            else if (!below) tg.Children.Add(new ScaleTransform(1, -1, hand / 2, hand / 2));
            tg.Children.Add(tap);
            tg.Children.Add(enter);
            img.RenderTransform = tg;
            Add(img, hx, hy);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            if (!Still)
            {
            enter.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(650)) { EasingFunction = ease });
            enter.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(650)) { EasingFunction = ease });
            tap.BeginAnimation(right ? TranslateTransform.XProperty : TranslateTransform.YProperty, new DoubleAnimation(0, right || below ? -5 : 5, TimeSpan.FromMilliseconds(420))
            {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromMilliseconds(700), EasingFunction = new SineEase(),
            });
            }

            // 말풍선 (손가락 옆, 넘치면 왼쪽)
            var bubble = new Border
            {
                Background = accent, CornerRadius = new CornerRadius(11), Padding = new Thickness(10, 5, 10, 6), IsHitTestVisible = false,
                Child = new TextBlock { Text = Call, Foreground = Brushes.White, FontSize = 12.5, FontWeight = FontWeights.Bold, FontFamily = Theme.Body },
            };
            bubble.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double bw = bubble.DesiredSize.Width, bh = bubble.DesiredSize.Height;
            double bx = hx + hand + 4;
            double by = hy + (hand - bh) / 2;
            if (bx + bw > W + 8)
            {
                if (right) { bx = r.X; by = r.Bottom + 8; }
                else bx = hx - bw - 4;
            }
            bubble.Opacity = Still ? 1 : 0;
            Add(bubble, bx, by);
            if (!Still) bubble.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300)) { BeginTime = TimeSpan.FromMilliseconds(500) });
        }
    }
}
