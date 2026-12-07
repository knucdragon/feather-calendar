using System.Globalization;
using System.Windows.Markup;
using System.Windows.Media.Effects;

namespace FeatherCalendar.App.Ui;

/// <summary>깃털 캘린더 모양 — 프리텐다드(본문)·페이퍼로지(제목)·토스페이스(이모지, 설치된 경우)</summary>
internal static class Theme
{
    // 캐시는 아래 색 필드보다 먼저 만들어져야 함 (정적 필드는 적힌 순서대로 초기화)
    private static readonly Dictionary<string, Color> HexCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<uint, SolidColorBrush> BrushCache = new();

    public static readonly Color Accent = Hex("#4F6BED");
    public static readonly Color AccentSoft = Hex("#E8EDFF");
    public static readonly Color Ink = Hex("#1E2228");
    public static readonly Color Sub = Hex("#6B7280");
    public static readonly Color Line = Hex("#E5E7EB");
    public static readonly Color Surface = Hex("#FFFFFF");
    public static readonly Color Back = Hex("#F6F7F9");
    public static readonly Color Holiday = Hex("#E5484D");
    public static readonly Color Saturday = Hex("#3B6FE0");
    public static readonly Color Warn = Hex("#F59E0B");
    public static readonly Color Ok = Hex("#10B981");

    public static FontFamily Body { get; private set; } = new("Malgun Gothic");
    public static FontFamily Title { get; private set; } = new("Malgun Gothic");
    public static FontFamily Emoji { get; private set; } = new("Segoe UI Emoji");

    public static void Init()
    {
        var fontsDir = Path.Combine(AppContext.BaseDirectory, "fonts") + Path.DirectorySeparatorChar;
        var baseUri = new Uri(fontsDir);
        bool hasTossface = Fonts.SystemFontFamilies.Any(f => f.Source.Contains("Tossface", StringComparison.OrdinalIgnoreCase));
        string emoji = hasTossface ? "Tossface, Segoe UI Emoji" : "Segoe UI Emoji";
        bool hasPretendard = File.Exists(Path.Combine(fontsDir, "Pretendard-Regular.otf"));
        bool hasPaperlogy = File.Exists(Path.Combine(fontsDir, "Paperlogy-8ExtraBold.ttf"));
        Body = hasPretendard
            ? new FontFamily(baseUri, $"./#Pretendard, {emoji}, Malgun Gothic")
            : new FontFamily($"Pretendard, {emoji}, Malgun Gothic");
        Title = hasPaperlogy
            ? new FontFamily(baseUri, $"./#Paperlogy, ./#Pretendard, {emoji}, Malgun Gothic")
            : Body;
        Emoji = new FontFamily(emoji);

        var app = Application.Current;
        app.Resources["BodyFont"] = Body;
        app.Resources["TitleFont"] = Title;
        try
        {
            var dict = (ResourceDictionary)XamlReader.Parse(StylesXaml);
            app.Resources.MergedDictionaries.Add(dict);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("styles: " + ex.Message);
        }
    }

    public static Color Hex(string hex)
    {
        lock (HexCache)
        {
            if (HexCache.TryGetValue(hex, out var hit)) return hit;
            Color c;
            try { c = (Color)ColorConverter.ConvertFromString(hex.StartsWith('#') ? hex : "#" + hex); }
            catch { c = Colors.Gray; }
            if (HexCache.Count < 2048) HexCache[hex] = c;
            return c;
        }
    }

    public static SolidColorBrush Brush(string hex, double opacity = 1) => Brush(Hex(hex), opacity);

    /// <summary>얼린 붓을 색마다 하나만 만들어 다시 씀 (달력을 그릴 때마다 수백 개씩 만들지 않게)</summary>
    public static SolidColorBrush Brush(Color c, double opacity = 1)
    {
        var col = opacity >= 1 ? c : Color.FromArgb((byte)Math.Round(255 * Math.Clamp(opacity, 0, 1)), c.R, c.G, c.B);
        uint key = (uint)(col.A << 24 | col.R << 16 | col.G << 8 | col.B);
        lock (BrushCache)
        {
            if (BrushCache.TryGetValue(key, out var hit)) return hit;
            var b = new SolidColorBrush(col);
            b.Freeze();
            if (BrushCache.Count < 4096) BrushCache[key] = b;
            return b;
        }
    }

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static DropShadowEffect Shadow(double blur = 18, double depth = 3, double opacity = 0.16) =>
        new() { BlurRadius = blur, ShadowDepth = depth, Direction = 270, Opacity = opacity, Color = Colors.Black };

    public static readonly CultureInfo Ko = CultureInfo.GetCultureInfo("ko-KR");

    public static string DateLabel(DateOnly d) => d.ToString("M월 d일 (ddd)", Ko);

    /// <summary>기본 모양 (단추·입력칸·목록·메뉴). 코드 대신 XAML 글로 둬서 한눈에 보이게 함</summary>
    private const string StylesXaml = """
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
  <SolidColorBrush x:Key="Accent" Color="#4F6BED"/>
  <SolidColorBrush x:Key="Ink" Color="#1E2228"/>
  <SolidColorBrush x:Key="Sub" Color="#6B7280"/>
  <SolidColorBrush x:Key="Line" Color="#E5E7EB"/>

  <Style TargetType="Button">
    <Setter Property="Foreground" Value="#1E2228"/>
    <Setter Property="Background" Value="#FFFFFF"/>
    <Setter Property="BorderBrush" Value="#DADDE3"/>
    <Setter Property="BorderThickness" Value="1"/>
    <Setter Property="Padding" Value="12,6"/>
    <Setter Property="FontSize" Value="13"/>
    <Setter Property="Cursor" Value="Hand"/>
    <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="Button">
          <Border x:Name="b" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}"
                  BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="8" Padding="{TemplateBinding Padding}">
            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True">
              <Setter TargetName="b" Property="Opacity" Value="0.86"/>
            </Trigger>
            <Trigger Property="IsPressed" Value="True">
              <Setter TargetName="b" Property="Opacity" Value="0.7"/>
            </Trigger>
            <Trigger Property="IsEnabled" Value="False">
              <Setter TargetName="b" Property="Opacity" Value="0.45"/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key="Primary" TargetType="Button" BasedOn="{StaticResource {x:Type Button}}">
    <Setter Property="Background" Value="#4F6BED"/>
    <Setter Property="BorderBrush" Value="#4F6BED"/>
    <Setter Property="Foreground" Value="White"/>
    <Setter Property="FontWeight" Value="SemiBold"/>
  </Style>

  <Style x:Key="Danger" TargetType="Button" BasedOn="{StaticResource {x:Type Button}}">
    <Setter Property="Foreground" Value="#E5484D"/>
  </Style>

  <Style x:Key="Ghost" TargetType="Button" BasedOn="{StaticResource {x:Type Button}}">
    <Setter Property="Background" Value="Transparent"/>
    <Setter Property="BorderBrush" Value="Transparent"/>
    <Setter Property="Padding" Value="6,3"/>
  </Style>

  <Style TargetType="TextBox">
    <Setter Property="Padding" Value="8,6"/>
    <Setter Property="FontSize" Value="13"/>
    <Setter Property="BorderBrush" Value="#DADDE3"/>
    <Setter Property="Background" Value="White"/>
    <Setter Property="VerticalContentAlignment" Value="Center"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="TextBox">
          <Border x:Name="b" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" CornerRadius="8">
            <ScrollViewer x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}" VerticalAlignment="{TemplateBinding VerticalContentAlignment}"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsKeyboardFocused" Value="True">
              <Setter TargetName="b" Property="BorderBrush" Value="#4F6BED"/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType="PasswordBox">
    <Setter Property="Padding" Value="8,6"/>
    <Setter Property="FontSize" Value="13"/>
  </Style>

  <Style TargetType="CheckBox">
    <Setter Property="FontSize" Value="13"/>
    <Setter Property="VerticalContentAlignment" Value="Center"/>
    <Setter Property="Margin" Value="0,3"/>
    <Setter Property="Cursor" Value="Hand"/>
  </Style>

  <Style TargetType="RadioButton">
    <Setter Property="FontSize" Value="13"/>
    <Setter Property="VerticalContentAlignment" Value="Center"/>
    <Setter Property="Margin" Value="0,3,14,3"/>
    <Setter Property="Cursor" Value="Hand"/>
  </Style>

  <Style TargetType="ComboBox">
    <Setter Property="FontSize" Value="13"/>
    <Setter Property="Padding" Value="8,5"/>
    <Setter Property="MinHeight" Value="30"/>
  </Style>

  <Style TargetType="DatePicker">
    <Setter Property="FontSize" Value="13"/>
    <Setter Property="Padding" Value="4,3"/>
  </Style>

  <Style TargetType="ToolTip">
    <Setter Property="FontFamily" Value="{DynamicResource BodyFont}"/>
    <Setter Property="FontSize" Value="12"/>
    <Setter Property="Padding" Value="8,5"/>
  </Style>

  <Style TargetType="ContextMenu">
    <Setter Property="FontFamily" Value="{DynamicResource BodyFont}"/>
    <Setter Property="FontSize" Value="13"/>
    <Setter Property="Padding" Value="4"/>
  </Style>

  <Style TargetType="MenuItem">
    <Setter Property="Padding" Value="8,5"/>
  </Style>

  <Style TargetType="ScrollBar">
    <Setter Property="Width" Value="8"/>
    <Setter Property="MinWidth" Value="8"/>
  </Style>
</ResourceDictionary>
""";
}

/// <summary>문제 기록 (자료 폴더의 log.txt, 1MB 넘으면 새로)</summary>
internal static class Diagnostics
{
    private static readonly object Gate = new();
    public static string? LogPath { get; set; }

    public static void Log(string msg)
    {
        try
        {
            if (LogPath == null) return;
            lock (Gate)
            {
                var fi = new FileInfo(LogPath);
                if (fi.Exists && fi.Length > 1_000_000) File.Move(LogPath, LogPath + ".old", true);
                File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}{Environment.NewLine}");
            }
        }
        catch { }
    }
}
