using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;

namespace FontTest;

/// <summary>
/// 글자 선명도 비교 — 창을 실제 화면에 띄운 뒤 화면 그대로(ClearType 포함) 찍어서 비교함.
/// RenderTargetBitmap은 항상 회색조로 그려서 실제 화면과 다르므로 쓰지 않음.
/// </summary>
public static class Program
{
    static readonly Color Ink = (Color)ColorConverter.ConvertFromString("#2A2C33");
    static readonly Color Sub = (Color)ColorConverter.ConvertFromString("#868B95");
    static readonly Color Back = (Color)ColorConverter.ConvertFromString("#F7F4EE");
    static readonly Color Surface = Colors.White;

    const string Line1 = "저장할 때 이 날만 바꿀지, 반복 전체를 바꿀지 물어봐요 · 10분 전 · 매주 수·금요일";
    const string Line2 = "알림 2개 (30분 전, 10분 전) — 바꾸지 않으면 그대로 둬요 · 12월 9일 (수) 10:00";
    const string Line3 = "주간 업무 회의 · 구글 캘린더에 넣기";

    static string _out = "";
    static bool _auto;
    static readonly StringBuilder Log = new();

    [STAThread]
    public static int Main(string[] args)
    {
        _auto = args.Contains("/auto");
        var dirArg = args.FirstOrDefault(a => !a.StartsWith('/'));
        _out = dirArg ?? Path.Combine(AppContext.BaseDirectory, "비교 결과");
        Directory.CreateDirectory(_out);
        var app = new Application { ShutdownMode = _auto ? ShutdownMode.OnExplicitShutdown : ShutdownMode.OnLastWindowClose };
        app.Startup += (_, _) => Run();
        app.DispatcherUnhandledException += (_, e) => { Log.AppendLine("오류: " + e.Exception); Save(); e.Handled = true; app.Shutdown(1); };
        return app.Run();
    }

    static FontFamily F(string spec)
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "fonts") + Path.DirectorySeparatorChar;
        return new FontFamily(new Uri(dir), spec);
    }

    sealed record Variant(string Name, FontFamily Font, TextFormattingMode Mode, FontWeight Weight, double SizeAdd = 0);

    static List<Variant> Variants() => new()
    {
        new("① Pretendard OTF (지금 쓰는 글꼴) · Display", F("./#Pretendard, Malgun Gothic"), TextFormattingMode.Display, FontWeights.Normal),
        new("② Pretendard OTF · Ideal", F("./#Pretendard, Malgun Gothic"), TextFormattingMode.Ideal, FontWeights.Normal),
        new("③ Pretendard TTF (힌팅 없음) · Display", F("./#PretendardTTF, Malgun Gothic"), TextFormattingMode.Display, FontWeights.Normal),
        new("④ Pretendard TTF 자동 힌팅 · Display", F("./#PretendardHinted, Malgun Gothic"), TextFormattingMode.Display, FontWeights.Normal),
        new("⑤ 맑은 고딕 · Display", new FontFamily("Malgun Gothic"), TextFormattingMode.Display, FontWeights.Normal),
        new("⑥ Pretendard OTF Medium · Display", F("./#Pretendard, Malgun Gothic"), TextFormattingMode.Display, FontWeights.Medium),
        new("⑦ Pretendard OTF · Display · 글자 0.5 크게", F("./#Pretendard, Malgun Gothic"), TextFormattingMode.Display, FontWeights.Normal, 0.5),
        new("⑧ 나눔고딕 · Ideal (고른 것)", F("./#NanumGothic, Malgun Gothic"), TextFormattingMode.Ideal, FontWeights.Normal),
    };

    static UIElement Sample(Variant v, bool label = true)
    {
        var sp = new StackPanel { Margin = new Thickness(16, 6, 16, 8) };
        if (label)
            sp.Children.Add(new TextBlock { Text = v.Name, FontFamily = new FontFamily("Segoe UI, Malgun Gothic"), FontSize = 11, Foreground = new SolidColorBrush(Colors.IndianRed), Margin = new Thickness(0, 0, 0, 2) });
        TextBlock T(string s, double size, Color c, FontWeight w) => new()
        {
            Text = s, FontFamily = v.Font, FontSize = size + v.SizeAdd, Foreground = new SolidColorBrush(c), FontWeight = w,
            Margin = new Thickness(0, 1, 0, 1),
        };
        sp.Children.Add(T(Line3, 15, Ink, FontWeights.SemiBold));
        sp.Children.Add(T(Line1, 13, Ink, v.Weight));
        sp.Children.Add(T(Line2, 12, Sub, v.Weight));
        TextOptions.SetTextFormattingMode(sp, v.Mode);
        return sp;
    }

    /// <summary>깃털 창과 같은 모양 (WindowChrome + 유리 테두리 1px → 그림자·둥근 모서리)</summary>
    static double _w = 980;

    static Window ChromeWindow(string title, UIElement content, bool clearTypeHint)
    {
        var w = new Window
        {
            Title = title, Width = _w, SizeToContent = SizeToContent.Height, Background = new SolidColorBrush(Back),
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 10, Top = 10, UseLayoutRounding = true, ShowActivated = true,
        };
        WindowChrome.SetWindowChrome(w, new WindowChrome
        {
            CaptionHeight = 30, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1),
            CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false,
        });
        var close = new Button { Content = "닫기 ✕", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 6, 10, 0), HorizontalAlignment = HorizontalAlignment.Right, FontFamily = new FontFamily("Malgun Gothic") };
        close.Click += (_, _) => w.Close();
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        var head = new DockPanel();
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(new TextBlock { Text = title, FontSize = 12, Margin = new Thickness(16, 8, 0, 4), FontFamily = new FontFamily("Malgun Gothic") });
        var root = new Border { Background = new SolidColorBrush(Back), Child = new StackPanel { Children = { head, content } } };
        if (clearTypeHint) RenderOptions.SetClearTypeHint(root, ClearTypeHint.Enabled);
        w.Content = root;
        return w;
    }

    /// <summary>빠른 입력·알림 창처럼 투명 창 + 그림자 효과 카드</summary>
    static Window LayeredWindow(string title, bool fixShadow)
    {
        var w = new Window
        {
            Title = title, Width = _w, SizeToContent = SizeToContent.Height, WindowStyle = WindowStyle.None, AllowsTransparency = true,
            Background = Brushes.Transparent, WindowStartupLocation = WindowStartupLocation.Manual, Left = 10, Top = 10, UseLayoutRounding = true,
        };
        var v = Variants()[0];
        var inner = new StackPanel { Children = { new TextBlock { Text = title, FontSize = 12, Margin = new Thickness(16, 8, 0, 4), FontFamily = new FontFamily("Malgun Gothic") }, Sample(v, false) } };
        UIElement card;
        if (!fixShadow)
        {
            card = new Border
            {
                Background = new SolidColorBrush(Surface), CornerRadius = new CornerRadius(20), Margin = new Thickness(18), Child = inner,
                Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Direction = 270, Opacity = 0.22 },
            };
        }
        else
        {
            // 그림자는 뒤쪽 빈 판에만, 글자가 있는 판은 그림자 없이 위에 겹침 + ClearType 허용
            var shadow = new Border
            {
                Background = new SolidColorBrush(Surface), CornerRadius = new CornerRadius(20), Margin = new Thickness(18),
                Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Direction = 270, Opacity = 0.22 },
            };
            var face = new Border { Background = new SolidColorBrush(Surface), CornerRadius = new CornerRadius(20), Margin = new Thickness(18), Child = inner };
            RenderOptions.SetClearTypeHint(face, ClearTypeHint.Enabled);
            card = new Grid { Children = { shadow, face } };
        }
        w.Content = card;
        w.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) w.Close(); else w.DragMove(); };
        return w;
    }

    static readonly Queue<(string File, Func<Window> Make)> Jobs = new();

    static void Run()
    {
        Log.AppendLine($"글꼴 다듬기(시스템): {(Spi(0x004A) != 0 ? "켜짐" : "꺼짐")} · 방식: {(Spi(0x200A) == 2 ? "ClearType" : "회색조(표준)")}");
        Log.AppendLine($"맑은 고딕 설치: {Fonts.SystemFontFamilies.Any(f => f.Source.Contains("Malgun", StringComparison.OrdinalIgnoreCase))}");
        Log.AppendLine($"화면 배율: {VisualTreeHelper.GetDpi(new Border()).PixelsPerDip}");

        var wa = SystemParameters.WorkArea;
        if (!_auto) _w = Math.Min(860, Math.Floor((wa.Width - 60) / 2));
        Window A() => ChromeWindow("A. 지금 깃털 창 그대로 (ClearType 꺼짐)", Sample(Variants()[0]), false);
        Window B()
        {
            var all = new StackPanel();
            foreach (var v in Variants()) all.Children.Add(Sample(v));
            all.Children.Add(new TextBlock
            {
                Text = "가장 또렷하고 읽기 편한 번호를 알려 주세요. 다 보셨으면 창을 닫으면 됩니다.", FontFamily = new FontFamily("Malgun Gothic"),
                FontSize = 12, Margin = new Thickness(16, 4, 16, 12), Foreground = new SolidColorBrush(Colors.IndianRed),
            });
            return ChromeWindow("B. ClearType 다시 켠 창 — 글꼴·그리기 방식 7가지", all, true);
        }
        Window C() => LayeredWindow("C. 지금 빠른 입력·알림 창 그대로 (ClearType 꺼짐)", false);
        Window D() => LayeredWindow("D. 빠른 입력·알림 창 고친 것 (그림자를 뒤판으로 + ClearType)", true);
        if (_auto)
        {
            Jobs.Enqueue(("A-now.png", A));
            Jobs.Enqueue(("B-cleartype.png", B));
            Jobs.Enqueue(("C-layered-now.png", C));
            Jobs.Enqueue(("D-layered-fixed.png", D));
            Next();
            return;
        }
        // 화면에 나란히 띄워 두고(B는 왼쪽, A·C·D는 오른쪽 위에서부터) 1.5초 뒤 한 장씩 찍어 둠
        var b = B(); b.Left = wa.Left + 20; b.Top = wa.Top + 20;
        var a = A(); a.Left = wa.Left + 40 + _w; a.Top = wa.Top + 20;
        var c = C(); c.Left = a.Left - 18; 
        var d = D(); d.Left = a.Left - 18;
        var shown = new List<(string, Window)> { ("B-cleartype.png", b), ("A-now.png", a), ("C-layered-now.png", c), ("D-layered-fixed.png", d) };
        b.Show(); a.Show();
        a.Dispatcher.BeginInvoke(new Action(() =>
        {
            c.Top = a.Top + a.ActualHeight + 4; c.Show();
            c.Dispatcher.BeginInvoke(new Action(() => { d.Top = c.Top + c.ActualHeight - 10; d.Show(); }), DispatcherPriority.Loaded);
        }), DispatcherPriority.Loaded);
        b.Activate();
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            foreach (var (file, win) in shown)
            {
                try { Capture(win, Path.Combine(_out, file)); Log.AppendLine("찍음: " + file); }
                catch (Exception ex) { Log.AppendLine($"찍기 실패 {file}: {ex.Message}"); }
            }
            Save();
        };
        t.Start();
    }

    static void Next()
    {
        if (Jobs.Count == 0) { Save(); Application.Current.Shutdown(0); return; }
        var (file, make) = Jobs.Dequeue();
        var w = make();
        w.Show();
        w.Activate();
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            try { Capture(w, Path.Combine(_out, file)); Log.AppendLine("찍음: " + file); }
            catch (Exception ex) { Log.AppendLine($"찍기 실패 {file}: {ex.Message}"); }
            w.Close();
            Next();
        };
        t.Start();
    }

    static void Save() => File.WriteAllText(Path.Combine(_out, "fonttest.log"), Log.ToString());

    // ── 화면 그대로 찍기 (BitBlt)
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfo(int action, int param, ref int value, int winIni);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }

    static int Spi(int action) { int v = 0; SystemParametersInfo(action, 0, ref v, 0); return v; }

    static void Capture(Window w, string path)
    {
        var h = new WindowInteropHelper(w).Handle;
        GetWindowRect(h, out var r);
        int width = r.R - r.L, height = r.B - r.T;
        var screen = GetDC(IntPtr.Zero);
        var mem = CreateCompatibleDC(screen);
        var bmp = CreateCompatibleBitmap(screen, width, height);
        var old = SelectObject(mem, bmp);
        BitBlt(mem, 0, 0, width, height, screen, r.L, r.T, 0x00CC0020 | 0x40000000);
        SelectObject(mem, old);
        var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(src));
        using (var fs = File.Create(path)) enc.Save(fs);
        DeleteObject(bmp);
        DeleteDC(mem);
        ReleaseDC(IntPtr.Zero, screen);
    }
}
