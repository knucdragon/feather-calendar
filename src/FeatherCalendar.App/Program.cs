using System.IO.Pipes;
using System.Text;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FeatherCalendar.App.Ui;
using FeatherCalendar.App.Windows;

namespace FeatherCalendar.App;

internal static class Program
{
    private static string PipeName => "FeatherCalendar-" + Environment.UserName;

    [STAThread]
    public static int Main(string[] args)
    {
        UseKorean();
        var dataDir = Environment.GetEnvironmentVariable("FEATHER_CALENDAR_DATA")
                      ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FeatherCalendar");
        if (args.Length >= 2 && args[0] == "/smoke") return Smoke.Run(args[1]);

        using var mutex = new Mutex(true, "Local\\FeatherCalendar-" + Environment.UserName, out bool first);
        if (!first)
        {
            Send(args.Length == 0 ? "/show" : string.Join(' ', args));
            if (args.Contains("/quit"))
            {
                // 설치 파일이 파일을 바꾸기 전에 완전히 꺼질 때까지 기다림 (최대 15초)
                try { if (mutex.WaitOne(15000)) mutex.ReleaseMutex(); }
                catch (AbandonedMutexException) { }
            }
            return 0;
        }
        if (args.Contains("/quit")) return 0; // 떠 있는 것이 없음

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var host = new AppHost(dataDir);
        app.DispatcherUnhandledException += (_, e) =>
        {
            Diagnostics.Log("UI 오류: " + e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Diagnostics.Log("치명적 오류: " + e.ExceptionObject);
            // 꺼지기 직전에 미뤄 둔 저장을 마저 함 (쓰던 편집 내용은 임시 보관함에 이미 있음)
            try { host.Store.Flush(); host.Google.Flush(); } catch { }
        };
        TaskScheduler.UnobservedTaskException += (_, e) => { Diagnostics.Log("작업 오류: " + e.Exception.Message); e.SetObserved(); };
        app.Startup += (_, _) =>
        {
            host.Start(showToday: !args.Contains("/startup"));
            StartPipeServer(host);
        };
        app.SessionEnding += (_, _) => { host.ShuttingDown = true; host.Store.Flush(); host.SaveSettings(); };
        app.Exit += (_, _) => { host.Store.Flush(); host.Google.Flush(); };
        app.Run();
        return 0;
    }

    /// <summary>날짜 고르기 칸 등이 윈도 언어와 상관없이 한국어 형식으로 보이게</summary>
    internal static void UseKorean()
    {
        try
        {
            var ko = System.Globalization.CultureInfo.GetCultureInfo("ko-KR");
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = ko;
            System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = ko;
            System.Globalization.CultureInfo.CurrentCulture = ko;
            System.Globalization.CultureInfo.CurrentUICulture = ko;
            FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
                new FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage("ko-KR")));
        }
        catch { }
    }

    private static void Send(string message)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(2000);
            var bytes = Encoding.UTF8.GetBytes(message);
            client.Write(bytes, 0, bytes.Length);
        }
        catch { }
    }

    private static void StartPipeServer(AppHost host)
    {
        var t = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1);
                    server.WaitForConnection();
                    using var ms = new MemoryStream();
                    server.CopyTo(ms);
                    var msg = Encoding.UTF8.GetString(ms.ToArray());
                    host.Dispatcher.BeginInvoke(new Action(() => Handle(host, msg)));
                }
                catch (Exception ex)
                {
                    Diagnostics.Log("pipe: " + ex.Message);
                    Thread.Sleep(1000);
                }
            }
        }) { IsBackground = true, Name = "FeatherCalendarPipe" };
        t.Start();
    }

    private static void Handle(AppHost host, string msg)
    {
        if (msg.Contains("/quit")) host.Quit();
        else if (msg.Contains("/quickadd")) host.OpenQuickAdd();
        else if (msg.Contains("/settings")) host.OpenSettings(null);
        else host.ShowCalendarToday();
    }
}

/// <summary>
/// 자동 빌드에서 쓰는 화면 점검: 시험용 자료를 넣고 창들을 그림 파일로 그려 저장한 뒤 끝냄.
/// 표시글 편집기 왕복도 확인 (형광펜·체크 상자가 저장 후 그대로인지)
/// </summary>
internal static class Smoke
{
    public static int Run(string outDir)
    {
        Program.UseKorean();
        CalendarWindow.Diag = true;
        Directory.CreateDirectory(outDir);
        var dataDir = Path.Combine(outDir, "data");
        if (Directory.Exists(dataDir)) Directory.Delete(dataDir, true);
        var log = new StringBuilder();
        int code = 0;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var logPath = Path.Combine(outDir, "smoke.log");
        // 배치가 끝없이 도는지 보려고: 크기가 바뀐 화면 조각 종류를 셈
        var sizeCounts = new Dictionary<string, int>();
        int layoutPasses = 0;
        EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((sender, _) =>
        {
            var key = sender.GetType().Name + (sender is FrameworkElement f && f.Parent is FrameworkElement pa ? " ← " + pa.GetType().Name : "");
            sizeCounts[key] = sizeCounts.TryGetValue(key, out var c) ? c + 1 : 1;
        }), true);
        // 멈춤 감시: 2분 뒤에도 안 끝나면 화면 스레드가 어디에 있는지 적고 끝냄
        var watchdog = new Thread(() =>
        {
            Thread.Sleep(120_000);
            string info;
            try
            {
                info = app.Dispatcher.Invoke(() =>
                {
                    var sb = new StringBuilder();
                    sb.AppendLine($"달력 그리기 {CalendarWindow.RenderCount}번 · 자리 잡기 {CalendarWindow.PlaceCount}번 · 크기 알림 {CalendarWindow.SizeChangedCount}번 · 배율 알림 {CalendarWindow.DpiChangedCount}번 · 화면 바뀜 알림 {CalendarWindow.DisplayChangeCount}번");
                    var c0 = Application.Current.Windows.OfType<CalendarWindow>().FirstOrDefault();
                    if (c0 != null) sb.AppendLine($"달력 창 크기 {c0.ActualWidth}×{c0.ActualHeight} · Width={c0.Width} Height={c0.Height} · SizeToContent={c0.SizeToContent}");
                    sb.AppendLine("마지막으로 그리게 한 곳:\n" + CalendarWindow.LastRenderCaller);
                    sb.AppendLine($"배치 횟수 {layoutPasses} · 크기 바뀐 조각(많은 순):");
                    foreach (var kv in sizeCounts.OrderByDescending(k => k.Value).Take(12)) sb.AppendLine($"  {kv.Value} × {kv.Key}");
                    foreach (Window w in Application.Current.Windows)
                        sb.AppendLine($"- {w.GetType().Name} '{w.Title}' 보임={w.IsVisible} 글: {Texts(w, 300)}");
                    sb.AppendLine("스택:\n" + Environment.StackTrace);
                    return sb.ToString();
                }, System.Windows.Threading.DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromSeconds(15));
            }
            catch (Exception ex) { info = "화면 스레드 응답 없음 (계속 바쁨): " + ex.GetType().Name; }
            try { File.AppendAllText(logPath, "\n멈춤 확인 (120초):\n" + log + "\n" + info); } catch { }
            Environment.Exit(7);
        }) { IsBackground = true, Name = "SmokeWatchdog" };
        watchdog.Start();
        app.DispatcherUnhandledException += (_, e) =>
        {
            log.AppendLine("UI 오류: " + e.Exception);
            try { File.AppendAllText(Path.Combine(outDir, "smoke.log"), "UI 오류: " + e.Exception + Environment.NewLine); } catch { }
            code = 2;
            e.Handled = true;
        };
        app.Startup += (_, _) =>
        {
            try
            {
                var host = new AppHost(dataDir);
                Seed(host);
                host.Settings.FirstRunDone = true;
                log.AppendLine("시작…");
                File.WriteAllText(logPath, log.ToString());
                host.Start(false);
                log.AppendLine("시작 끝 · 창 " + Application.Current.Windows.Count + "개");
                foreach (Window w in Application.Current.Windows) w.LayoutUpdated += (_, _) => layoutPasses++;
                File.WriteAllText(logPath, log.ToString());
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    log.AppendLine("촬영 시작");
                    File.WriteAllText(logPath, log.ToString());
                    try { code = Shoot(host, outDir, log) ? code : 3; }
                    catch (Exception ex) { log.AppendLine("촬영 오류: " + ex); code = 4; }
                    File.WriteAllText(Path.Combine(outDir, "smoke.log"), log.ToString());
                    host.Quit();
                };
                timer.Start();
            }
            catch (Exception ex)
            {
                log.AppendLine("시작 오류: " + ex);
                code = 5;
                File.WriteAllText(Path.Combine(outDir, "smoke.log"), log.ToString());
                app.Shutdown();
            }
        };
        app.Run();
        Console.WriteLine(log.ToString());
        return code;
    }

    private static void Seed(AppHost host)
    {
        var s = host.Store;
        var today = DateOnly.FromDateTime(DateTime.Today);
        DateTime At(int addDays, int h, int m = 0) => today.AddDays(addDays).ToDateTime(new TimeOnly(h, m));
        s.Save(new EventItem { Title = "주간 업무 회의", Start = At(0, 10), End = At(0, 11), CategoryId = CategoryItem.Work, Recurrence = new Recurrence { Kind = RepeatKind.Weekly, Days = new() { today.DayOfWeek, today.AddDays(2).DayOfWeek } }, Reminders = new() { 30, 10 } });
        s.Save(new EventItem { Title = "고결 투자 검토", Start = At(0, 10, 30), End = At(0, 12), CategoryId = CategoryItem.Work, Location = "3층 회의실" });
        s.Save(new EventItem { Title = "창업도약패키지 신청 마감", Start = today.AddDays(3).ToDateTime(TimeOnly.MinValue), End = today.AddDays(4).ToDateTime(TimeOnly.MinValue), AllDay = true, IsDeadline = true, CategoryId = CategoryItem.Work });
        s.Save(new EventItem { Title = "가족 저녁", Start = At(2, 19), End = At(2, 21), CategoryId = CategoryItem.Family, Highlight = "pink" });
        s.Save(new EventItem { Title = "어머니 생신", Start = today.AddDays(9).ToDateTime(TimeOnly.MinValue), End = today.AddDays(10).ToDateTime(TimeOnly.MinValue), AllDay = true, CategoryId = CategoryItem.Family, Recurrence = new Recurrence { Kind = RepeatKind.LunarYearly } });
        s.Save(new TodoItem { Title = "사업계획서 초안", Date = today.AddDays(-2), CategoryId = CategoryItem.Work });
        s.Save(new TodoItem { Title = "주간보고 작성", Date = today, CategoryId = CategoryItem.Work, Recurrence = new Recurrence { Kind = RepeatKind.Weekly } });
        s.Save(new TodoItem { Title = "우유 사기", Date = today, CategoryId = CategoryItem.Personal, Done = true });
        s.Save(new TodoItem { Title = "논문 계획서 수정", Date = today.AddDays(5), CategoryId = CategoryItem.Personal, IsDeadline = true });
        s.Save(new DayMemoItem { Id = DayMemoItem.IdFor(today), Date = today, Text = "{h:yellow}오후 2시{/h} 도약 사업 회의 자료 {b}꼭{/b} 챙기기\n[ ] 참석자 명단\n[x] 회의실 예약" });
        s.Save(new HighlightItem { Id = HighlightItem.IdFor(today.AddDays(3)), Date = today.AddDays(3), Color = "orange" });
        s.Save(new HighlightItem { Id = HighlightItem.IdFor(today.AddDays(6)), Date = today.AddDays(6), Color = "sky" });
        s.Save(new NoteItem { Text = "[ ] 고결 특허 목록 확인\n[ ] 한동대 협약서 {h:green}검토{/h}\n[x] MFST 지분 서류", Color = "yellow" });
        s.Flush();
    }

    private static bool Save(Visual v, double w, double h, string path, StringBuilder log, bool dark = false)
    {
        try
        {
            if (v is FrameworkElement fe)
            {
                fe.Measure(new Size(w, h));
                fe.Arrange(new Rect(0, 0, w, h));
                fe.UpdateLayout();
            }
            var rtb = new RenderTargetBitmap((int)Math.Ceiling(w), (int)Math.Ceiling(h), 96, 96, PixelFormats.Pbgra32);
            // 투명 창은 바탕화면 대신 사진 같은 배경 위에 그려 봄
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                var bg = dark
                    ? new LinearGradientBrush(Color.FromRgb(0x1D, 0x2B, 0x3A), Color.FromRgb(0x3B, 0x2F, 0x4A), 30)
                    : new LinearGradientBrush(Color.FromRgb(0x9C, 0xC3, 0xD5), Color.FromRgb(0xE8, 0xDF, 0xC8), 30);
                dc.DrawRectangle(bg, null, new Rect(0, 0, w, h));
                dc.DrawRectangle(new VisualBrush(v), null, new Rect(0, 0, w, h));
            }
            rtb.Render(dv);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(path);
            enc.Save(fs);
            log.AppendLine("그림 저장: " + Path.GetFileName(path));
            Progress(path, log);
            return true;
        }
        catch (Exception ex)
        {
            log.AppendLine($"그림 실패 {Path.GetFileName(path)}: {ex}");
            return false;
        }
    }

    private static double MiniHeight(Window w)
    {
        if (w.Content is not FrameworkElement fe) return 780;
        fe.Measure(new Size(380, double.PositiveInfinity));
        return Math.Ceiling(Math.Max(200, fe.DesiredSize.Height));
    }

    /// <summary>창 밖에 떠 있는 조각(팝오버 등)을 그림으로</summary>
    private static bool SaveLoose(UIElement content, double w, string path, StringBuilder log)
    {
        var holder = new Border { Child = content, Width = w };
        TextElement.SetFontFamily(holder, Theme.Body);
        holder.Measure(new Size(w, double.PositiveInfinity));
        double h = Math.Ceiling(holder.DesiredSize.Height) + 4;
        return Save(holder, w, h, path, log);
    }

    private static bool Shoot(AppHost host, string outDir, StringBuilder log)
    {
        bool ok = true;
        if (Theme.StyleError != null) { log.AppendLine("모양 사전 오류: " + Theme.StyleError); ok = false; }
        int loaded = new[] { Emo.Search, Emo.Calendar, Emo.Monkey, Emo.MascotHappy, Emo.MascotSleepy }.Count(n => Emo.Src(n) != null);
        log.AppendLine($"그림 읽기: {loaded}/5");
        if (loaded < 5) ok = false;

        // 1) 큰 달력 (밝은 종이 · 어두운 종이 · 가림 모드)
        var cal = host.Calendar!;
        cal.Width = 1500; cal.Height = 900;
        cal.ForcePalette(Pal.Light);
        cal.Render();
        ok &= Save((Visual)cal.Content, 1500, 900, Path.Combine(outDir, "1-big.png"), log);
        cal.ForcePalette(Pal.DarkPal);
        cal.Render();
        ok &= Save((Visual)cal.Content, 1500, 900, Path.Combine(outDir, "1b-big-dark.png"), log, dark: true);
        // 다른 스킨 (칸 · 처음 모양) — 큰 달력만 바꿔 찍고 다시 기본(정돈)으로
        log.AppendLine("스킨: " + host.Settings.Skin);
        foreach (var (kind, file) in new[] { (SkinKind.Tiles, "1c-big-tiles.png"), (SkinKind.Classic, "1d-big-classic.png") })
        {
            Theme.ApplySkin(kind);
            cal.ForcePalette(Pal.Light);
            cal.Render();
            ok &= Save((Visual)cal.Content, 1500, 900, Path.Combine(outDir, file), log);
        }
        Theme.ApplySkin(SkinKind.Classic);
        cal.ForcePalette(Pal.DarkPal);
        cal.Render();
        ok &= Save((Visual)cal.Content, 1500, 900, Path.Combine(outDir, "1e-big-classic-dark.png"), log, dark: true);
        Theme.ApplySkin(Theme.ParseSkin(host.Settings.Skin));
        cal.ForcePalette(Pal.Light);
        host.Settings.PrivacyOn = true;
        cal.Render();
        ok &= Save((Visual)cal.Content, 1500, 900, Path.Combine(outDir, "2-privacy.png"), log);
        host.Settings.PrivacyOn = false;
        // 날짜 칸 메뉴 · 더 보기 메뉴
        var today = DateOnly.FromDateTime(DateTime.Today);
        ok &= SaveLoose(Popover.Card(cal.BuildCellMenu(today)), 300, Path.Combine(outDir, "2b-cell-menu.png"), log);
        ok &= SaveLoose(Popover.Card(cal.BuildMoreMenu()), 290, Path.Combine(outDir, "2c-more-menu.png"), log);
        ok &= SaveLoose(Popover.Card(cal.BuildOpacityPanel()), 340, Path.Combine(outDir, "2e-opacity.png"), log);
        // 날짜 고르기
        ok &= SaveLoose(Popover.Card(new MiniMonth(today, _ => { })), 300, Path.Combine(outDir, "2d-date-picker.png"), log);

        // 3) 작은 위젯 (밝게 · 어둡게)
        host.ToggleMode();
        host.Calendar!.ForcePalette(Pal.Light);
        host.Calendar.Render();
        ok &= Save((Visual)host.Calendar.Content, 380, MiniHeight(host.Calendar), Path.Combine(outDir, "3-mini.png"), log);
        host.Calendar.ForcePalette(Pal.DarkPal);
        host.Calendar.Render();
        ok &= Save((Visual)host.Calendar.Content, 380, MiniHeight(host.Calendar), Path.Combine(outDir, "3b-mini-dark.png"), log, dark: true);
        host.ToggleMode();

        // 4) 창들 — 새 일정 창 하나는 구글 연결 전 모양, 나머지는 구글 캘린더가 연결된 모양으로 (주고받지는 않음)
        host.NewEvent(today.AddDays(1), null);
        host.Google.Offline = true;
        host.Settings.GoogleAccounts.Add(new GoogleAccountInfo
        {
            Email = "team@featherx.kr",
            Calendars =
            {
                new GoogleCalendarInfo { Id = "team@featherx.kr", Name = "내 캘린더", Primary = true, AccessRole = "owner", Color = "#4285F4" },
                new GoogleCalendarInfo { Id = "biz@group.calendar.google.com", Name = "기술사업팀", AccessRole = "writer", Color = "#33B679" },
            },
        });
        // 네이버도 연결된 모양 (주고받지는 않음) — 넣을 곳: 내 할 일 · 구글 · 네이버 · 구글+네이버
        host.Settings.GoogleAccounts.Add(new GoogleAccountInfo
        {
            Email = "naver:featherx", Provider = "naver",
            Calendars = { new GoogleCalendarInfo { Id = "/caldav/featherx/calendar/1/", Name = "내 캘린더", Primary = true, AccessRole = "owner", Color = "#03C75A" } },
        });
        log.AppendLine("넣을 곳: " + string.Join(" · ", host.Destinations().Select(d => d.Label)) + $" (기본 {host.DefaultDestination()})");
        log.AppendLine($"새 일정 기본 자리: {host.DefaultEventTarget()} · 깃털에만 있는 일정 {host.LocalOnlyEvents().Count}개");
        log.AppendLine("창 여는 중…");
        Progress(Path.Combine(outDir, "x"), log);
        host.OpenDay(today);
        host.NewEvent(today, new TimeOnly(10, 15));
        host.NewTodo(today);
        // 반복 일정·반복 할 일 고치기 창 (반복 설명 줄 확인)
        var weeklyEv = host.Store.Live<EventItem>().First(e => e.Recurrence?.Kind == RepeatKind.Weekly);
        host.OpenRef(weeklyEv.Id, today, false);
        var weeklyTodo = host.Store.Live<TodoItem>().First(t => t.Recurrence != null);
        host.OpenTodo(weeklyTodo, today);
        host.OpenSettings("view");
        host.OpenSearch();
        host.OpenHistory(0);
        host.Toast("일정을 넣었어요", "투자심의위원회\n12월 15일(화) 오후 3시~5시", null, new[] { new ToastWindow.ToastAction("열기", () => { }), new ToastWindow.ToastAction("5분 뒤 다시", () => { }) });
        // 작성 중 자동 저장: 저장하지 못하고 꺼졌던 일정이 이어 쓰기로 되살아나는지
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        host.Drafts.Put(new Services.Draft
        {
            Key = "event:new:smoke", Kind = "event", Title = "자동 저장 확인",
            Fields = new()
            {
                ["title"] = "자동 저장 확인", ["allDay"] = "0", ["sd"] = today.AddDays(1).ToString("yyyy-MM-dd", inv), ["st"] = "14:00",
                ["ed"] = today.AddDays(1).ToString("yyyy-MM-dd", inv), ["et"] = "15:30", ["repeat"] = "none", ["reminder"] = "10",
                ["location"] = "3층 회의실", ["deadline"] = "0", ["note"] = "쓰던 메모 {h:yellow}그대로{/h}",
            },
        });
        var restorable = host.Drafts.Unfinished().Count;
        host.OpenDraft(host.Drafts.Get("event:new:smoke")!);
        log.AppendLine($"임시 보관 이어 쓰기: {restorable}개");
        host.OpenQuickAdd(); // 빠른 입력은 다른 창이 앞에 오면 닫히므로 마지막에
        int n = 4;
        foreach (Window w in Application.Current.Windows)
        {
            if (w is CalendarWindow || w is NoteWindow || w.Content is not Visual vis) continue;
            log.AppendLine("찍는 중: " + w.GetType().Name);
            Progress(Path.Combine(outDir, "x"), log);
            if (w is SearchWindow sw && sw.Content is FrameworkElement)
            {
                // 검색어를 넣어 결과 모양 확인
                var box = FindChild<TextBox>(sw);
                if (box != null) { box.Text = "ㅈㄱ"; }
            }
            if (w is QuickAddWindow qa)
            {
                var box = FindChild<TextBox>(qa);
                if (box != null) box.Text = "다음주 화요일 오후 3시~5시 투자심의위원회 #업무";
            }
            DoEvents();
            double ww = w.ActualWidth > 100 ? w.ActualWidth : double.IsNaN(w.Width) ? 600 : w.Width;
            double hh = w is ToastWindow || w is QuickAddWindow ? Math.Max(140, w.ActualHeight > 0 ? w.ActualHeight : 260)
                : w.ActualHeight > 100 ? w.ActualHeight : double.IsNaN(w.Height) || w.Height < 100 ? 700 : w.Height;
            ok &= Save(vis, ww, hh, Path.Combine(outDir, $"{n++}-{w.GetType().Name}.png"), log);
        }
        // 설정의 다른 쪽
        var settings = Application.Current.Windows.OfType<SettingsWindow>().FirstOrDefault();
        if (settings != null)
            foreach (var page in new[] { "google", "naver", "sync", "alarm", "privacy" })
            {
                settings.Go(page);
                DoEvents();
                ok &= Save((Visual)settings.Content, settings.Width, settings.Height, Path.Combine(outDir, $"{n++}-settings-{page}.png"), log);
            }
        // 네이버 연결 따라 하기 안내 — 장면마다
        NaverGuideWindow.Still = true;
        NaverGuideWindow.Open(host);
        var guide = Application.Current.Windows.OfType<NaverGuideWindow>().FirstOrDefault();
        if (guide != null)
        {
            for (int i = 0; i < guide.SceneCount; i++)
            {
                guide.ShowScene(i);
                DoEvents();
                ok &= Save((Visual)guide.Content, guide.Width, guide.ActualHeight > 100 ? guide.ActualHeight : guide.Height, Path.Combine(outDir, $"{n++}-naver-guide-{i + 1}.png"), log);
            }
            guide.Close();
        }
        // 5) 메모지
        foreach (Window w in Application.Current.Windows)
            if (w is NoteWindow nw && nw.Content is Visual nv)
                ok &= Save(nv, 260, 240, Path.Combine(outDir, "9-note.png"), log);

        // 6) 표시글 편집기 왕복
        var sample = "[ ] 할 일 {h:yellow}형광펜{/h} {b}굵게{/b}\n[x] 끝낸 일\n{u}밑줄{/u} {s}취소{/s} 보통";
        var ed = new MarkupEditor(sample);
        var back = ed.GetMarkup();
        log.AppendLine(back == sample ? "표시글 왕복: 같음" : $"표시글 왕복: 다름\n  원래: {sample}\n  결과: {back}");
        if (back != sample) ok = false;

        // 7) 아이콘 위치·바탕화면 밝기 읽기 (실패해도 계속)
        try { log.AppendLine($"바탕화면 아이콘 {Native.DesktopIcons.GetIconRects().Count}개 읽음"); } catch (Exception ex) { log.AppendLine("아이콘 읽기 실패: " + ex.Message); }
        log.AppendLine($"공휴일 {KoreanHolidays.NameOf(new DateOnly(2027, 2, 9))} · 항목 {host.Store.Count}개");
        log.AppendLine($"구글 연결 키: {(host.Google.Config.IsConfigured ? "들어 있음" : "없음 (설정에서 넣어야 함)")}");
        log.AppendLine($"달력 그리기 {CalendarWindow.RenderCount}번 · 자리 잡기 {CalendarWindow.PlaceCount}번 · 배율 알림 {CalendarWindow.DpiChangedCount}번 · 화면 바뀜 알림 {CalendarWindow.DisplayChangeCount}번");
        return ok;
    }

    /// <summary>진행을 바로 파일에 남김 (멈췄을 때 어디까지 했는지 보이게)</summary>
    private static void Progress(string anyPathInOut, StringBuilder log)
    {
        try { File.WriteAllText(Path.Combine(Path.GetDirectoryName(anyPathInOut)!, "smoke.log"), log.ToString()); } catch { }
    }

    private static string Texts(DependencyObject root, int max)
    {
        var sb = new StringBuilder();
        void Walk(DependencyObject d)
        {
            if (sb.Length > max) return;
            if (d is TextBlock tb && !string.IsNullOrWhiteSpace(tb.Text)) sb.Append(tb.Text).Append(" | ");
            int n = d is Visual ? VisualTreeHelper.GetChildrenCount(d) : 0;
            for (int i = 0; i < n; i++) Walk(VisualTreeHelper.GetChild(d, i));
        }
        try { Walk(root); } catch { }
        return sb.ToString();
    }

    private static void DoEvents()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
        Thread.Sleep(250);
        var frame2 = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame2.Continue = false));
        Dispatcher.PushFrame(frame2);
    }

    private static T? FindChild<T>(DependencyObject root) where T : DependencyObject
    {
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) return t;
            var r = FindChild<T>(c);
            if (r != null) return r;
        }
        return null;
    }
}
