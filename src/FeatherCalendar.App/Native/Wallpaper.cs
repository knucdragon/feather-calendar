using System.Text;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace FeatherCalendar.App.Native;

/// <summary>바탕화면 그림의 밝기를 재서 글자색을 자동으로 정함 (밝은 배경 → 어두운 글자)</summary>
internal static class Wallpaper
{
    private static string? _cachedPath;
    private static DateTime _cachedTime;
    private static BitmapSource? _cachedImage;

    public static string? CurrentPath()
    {
        var sb = new StringBuilder(520);
        if (Win32.SystemParametersInfo(Win32.SPI_GETDESKWALLPAPER, (uint)sb.Capacity, sb, 0))
        {
            var p = sb.ToString();
            if (!string.IsNullOrWhiteSpace(p) && File.Exists(p)) return p;
        }
        var transcoded = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Themes", "TranscodedWallpaper");
        return File.Exists(transcoded) ? transcoded : null;
    }

    private static Color? SolidColor()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Colors");
            var v = k?.GetValue("Background") as string;
            if (v == null) return null;
            var p = v.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(byte.Parse).ToArray();
            return p.Length == 3 ? Color.FromRgb(p[0], p[1], p[2]) : null;
        }
        catch { return null; }
    }

    private static BitmapSource? Load(string path)
    {
        var t = File.GetLastWriteTimeUtc(path);
        if (_cachedPath == path && _cachedTime == t && _cachedImage != null) return _cachedImage;
        var bi = new BitmapImage();
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.DecodePixelWidth = 480;
            bi.StreamSource = fs;
            bi.EndInit();
        }
        bi.Freeze();
        var conv = new FormatConvertedBitmap(bi, PixelFormats.Bgra32, null, 0);
        conv.Freeze();
        _cachedPath = path;
        _cachedTime = t;
        _cachedImage = conv;
        return conv;
    }

    /// <summary>
    /// 모니터(물리 픽셀 사각형) 안의 영역 밝기 0~1. 바탕화면 그림이 '채우기'로 깔렸다고 보고 계산.
    /// 알 수 없으면 null
    /// </summary>
    public static double? Luminance(Win32.RECT monitor, Win32.RECT region)
    {
        try
        {
            var path = CurrentPath();
            if (path == null)
            {
                var c = SolidColor();
                return c == null ? null : Lum(c.Value.R, c.Value.G, c.Value.B);
            }
            var img = Load(path);
            if (img == null) return null;
            double mw = monitor.Right - monitor.Left, mh = monitor.Bottom - monitor.Top;
            double iw = img.PixelWidth, ih = img.PixelHeight;
            double scale = Math.Max(mw / iw, mh / ih);
            double ox = (mw - iw * scale) / 2, oy = (mh - ih * scale) / 2;
            int x0 = (int)Math.Clamp((region.Left - monitor.Left - ox) / scale, 0, iw - 1);
            int y0 = (int)Math.Clamp((region.Top - monitor.Top - oy) / scale, 0, ih - 1);
            int x1 = (int)Math.Clamp((region.Right - monitor.Left - ox) / scale, x0 + 1, iw);
            int y1 = (int)Math.Clamp((region.Bottom - monitor.Top - oy) / scale, y0 + 1, ih);
            int w = x1 - x0, h = y1 - y0;
            var px = new byte[w * h * 4];
            img.CopyPixels(new Int32Rect(x0, y0, w, h), px, w * 4, 0);
            double sum = 0;
            int n = 0;
            for (int i = 0; i < px.Length; i += 4 * 3)
            {
                sum += Lum(px[i + 2], px[i + 1], px[i]);
                n++;
            }
            return n == 0 ? null : sum / n;
        }
        catch
        {
            return null;
        }
    }

    private static double Lum(byte r, byte g, byte b) => (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0;
}
