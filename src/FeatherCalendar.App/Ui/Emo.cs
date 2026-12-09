using System.Windows.Media.Imaging;

namespace FeatherCalendar.App.Ui;

/// <summary>
/// 토스페이스 그림과 깃털이(마스코트) 그림.
/// WPF는 컬러 이모지 글꼴을 흑백으로만 그려서, 빌드할 때 토스페이스를 PNG로 미리 그려 넣고 그림으로 씀.
/// 처음 쓸 때 한 번만 읽고 얼려서 다시 씀 (가볍게)
/// </summary>
internal static class Emo
{
    private static readonly Dictionary<string, ImageSource?> Cache = new();

    // 이름 → 파일 (res/emoji/{이름}.png)
    public const string Calendar = "calendar", Spiral = "spiral", Search = "search", Memo = "memo", Monkey = "monkey", Cloud = "cloud",
        Gear = "gear", Alarm = "alarm", Warn = "warn", Check = "check", Repeat = "repeat", Bell = "bell", Pin = "pin", Crayon = "crayon",
        Clip = "clip", Party = "party", Sun = "sun", SunCloud = "suncloud", Moon = "moon", Work = "work", Trash = "trash", Clock = "clock",
        Pencil = "pencil", Floppy = "floppy", Lock = "lock", Sparkles = "sparkles", Desktop = "desktop", Eye = "eye", Dividers = "dividers",
        Sync = "sync", Bulb = "bulb", Hourglass = "hourglass", Pushpin = "pushpin", Label = "label", Feather = "feather", Wave = "wave",
        Link = "link", Plus = "plus", Phone = "phone", Key = "key", Speech = "speech", Coffee = "coffee", Return = "return", Star = "star",
        Inbox = "inbox", Seedling = "seedling", Laptop = "laptop", House = "house", Tada = "party",
        Point = "point", Clipboard = "clipboard", Shield = "shield", Mouse = "mouse", LockKey = "lockkey";

    // 깃털이 (res/mascot/{이름}.png)
    public const string MascotHappy = "m-happy", MascotSleepy = "m-sleepy", MascotCheer = "m-cheer", MascotSearch = "m-search", MascotShy = "m-shy";

    public static ImageSource? Src(string name)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(name, out var hit)) return hit;
            ImageSource? src = null;
            try
            {
                var folder = name.StartsWith("m-") ? "mascot" : "emoji";
                var file = name.StartsWith("m-") ? name[2..] : name;
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri($"pack://application:,,,/FeatherCalendar;component/res/{folder}/{file}.png", UriKind.Absolute);
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
                bmp.Freeze();
                src = bmp;
            }
            catch (Exception ex)
            {
                Diagnostics.Log($"emoji {name}: {ex.Message}");
            }
            Cache[name] = src;
            return src;
        }
    }

    // 새 스킨(정돈·칸)에서 작은 그림(단추·메뉴·칸 제목)은 윈도 기본 단색 선 아이콘으로 그림 — 글자색을 따라가고 또렷함.
    // 큰 그림(인사·빈 화면·설정 쪽 머리·마스코트)은 토스페이스 그대로
    // 글자 번호는 마이크로소프트 'Segoe MDL2 Assets' 아이콘 목록에서 확인한 것만 씀
    private static readonly Dictionary<string, char> Glyphs = new()
    {
        [Calendar] = '\uE787', [Spiral] = '\uE787', [Search] = '\uE721', [Memo] = '\uE70B', [Monkey] = '\uE72E', [Cloud] = '\uE753',
        [Gear] = '\uE713', [Alarm] = '\uE823', [Warn] = '\uE7BA', [Check] = '\uE73E', [Repeat] = '\uE8EE', [Bell] = '\uEA8F',
        [Pin] = '\uE707', [Crayon] = '\uE7E6', [Clip] = '\uE723', [Trash] = '\uE74D', [Clock] = '\uE823', [Pencil] = '\uE70F',
        [Floppy] = '\uE74E', [Lock] = '\uE72E', [Sparkles] = '\uE734', [Desktop] = '\uE7F4', [Eye] = '\uE890', [Dividers] = '\uE8F1',
        [Sync] = '\uE895', [Bulb] = '\uEA80', [Hourglass] = '\uE916', [Pushpin] = '\uE718', [Label] = '\uE8EC', [Link] = '\uE71B',
        [Plus] = '\uE710', [Phone] = '\uE8EA', [Key] = '\uE8D7', [Speech] = '\uE8BD', [Return] = '\uE7A7', [Star] = '\uE734',
        [Inbox] = '\uE715', [Seedling] = '\uE8BE', [Laptop] = '\uE7F8', [House] = '\uE80F', [Work] = '\uE821', [Moon] = '\uE708',
        [Sun] = '\uE706', [SunCloud] = '\uE706', [Clipboard] = '\uE77F', [Shield] = '\uEA18', [Mouse] = '\uE962', [LockKey] = '\uE8D7',
    };
    private static FontFamily? _iconFont;
    private static FontFamily IconFont => _iconFont ??= new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

    /// <summary>이 크기·이름이면 단색 선 아이콘으로 그리는지</summary>
    public static bool IsGlyph(string name, double size) => Theme.Modern && size <= 24 && Glyphs.ContainsKey(name);

    /// <summary>단색 선 아이콘 (글자색을 따라감)</summary>
    private static FrameworkElement Glyph(char g, double size, string? tip) => new Border
    {
        Width = size, Height = size, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent,
        Child = new TextBlock
        {
            Text = g.ToString(), FontFamily = IconFont, FontSize = Math.Max(8, Math.Round(size * 0.86)),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        },
    };

    /// <summary>그림 하나 (없으면 빈 자리)</summary>
    public static FrameworkElement Img(string name, double size, string? tip = null)
    {
        if (IsGlyph(name, size)) return Glyph(Glyphs[name], size, tip);
        var src = Src(name);
        if (src == null) return new Border { Width = size, Height = size, ToolTip = tip };
        var img = new Image { Source = src, Width = size, Height = size, Stretch = Stretch.Uniform, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center, SnapsToDevicePixels = true };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        return img;
    }

    /// <summary>그림 + 글 (단추 안 내용 등)</summary>
    public static StackPanel With(string name, string text, double size = 16, double fontSize = 13, FontWeight? weight = null, Brush? fg = null)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var img = Img(name, size);
        img.Margin = new Thickness(0, 0, 6, 0);
        if (fg != null) TextElement.SetForeground(img, fg);
        p.Children.Add(img);
        var t = new TextBlock { Text = text, FontSize = fontSize, VerticalAlignment = VerticalAlignment.Center };
        if (weight != null) t.FontWeight = weight.Value;
        if (fg != null) t.Foreground = fg;
        p.Children.Add(t);
        return p;
    }
}
