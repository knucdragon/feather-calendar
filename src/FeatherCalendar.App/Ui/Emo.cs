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
        Inbox = "inbox", Seedling = "seedling", Laptop = "laptop", House = "house", Tada = "party";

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

    /// <summary>그림 하나 (없으면 빈 자리)</summary>
    public static FrameworkElement Img(string name, double size, string? tip = null)
    {
        var src = Src(name);
        if (src == null) return new Border { Width = size, Height = size, ToolTip = tip };
        var img = new Image { Source = src, Width = size, Height = size, Stretch = Stretch.Uniform, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center, SnapsToDevicePixels = true };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        return img;
    }

    /// <summary>글 줄 안에 넣는 작은 그림</summary>
    public static InlineUIContainer Inline(string name, double size, double lift = -2)
    {
        var img = Img(name, size);
        img.Margin = new Thickness(0, 0, 3, 0);
        return new InlineUIContainer(img) { BaselineAlignment = BaselineAlignment.Center };
    }

    /// <summary>그림 + 글 (단추 안 내용 등)</summary>
    public static StackPanel With(string name, string text, double size = 16, double fontSize = 13, FontWeight? weight = null, Brush? fg = null)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var img = Img(name, size);
        img.Margin = new Thickness(0, 0, 6, 0);
        p.Children.Add(img);
        var t = new TextBlock { Text = text, FontSize = fontSize, VerticalAlignment = VerticalAlignment.Center };
        if (weight != null) t.FontWeight = weight.Value;
        if (fg != null) t.Foreground = fg;
        p.Children.Add(t);
        return p;
    }
}
