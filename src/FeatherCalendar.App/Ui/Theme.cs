using System.Globalization;
using System.Windows.Markup;

namespace FeatherCalendar.App.Ui;

/// <summary>바탕화면 달력 색 묶음 — 밝은 종이 / 어두운 종이 (바탕화면 밝기에 맞춰 자동으로 고름)</summary>
/// <summary>스킨: 처음 모양(베이지 칸) · 정돈(선만) · 칸(옅은 회색 칸)</summary>
internal enum SkinKind { Classic, Clean, Tiles }

internal sealed record Pal(
    bool Dark, Color Paper, Color Tile, Color Ink, Color Sub, Color Faint, Color Line, Color Accent, Color AccentSoft,
    Color Holiday, Color Saturday, Color Warn, Color Ok, Color Panel, Color Btn, Color BtnLine)
{
    /// <summary>어느 스킨의 색인지 (칸 모양·그림도 이것으로 가름)</summary>
    public SkinKind Kind { get; init; } = SkinKind.Classic;
    public bool Modern => Kind != SkinKind.Classic;

    /// <summary>지금 스킨의 밝은 종이·어두운 종이</summary>
    public static Pal Light => Theme.Skin switch { SkinKind.Clean => CleanLight, SkinKind.Tiles => TilesLight, _ => ClassicLight };
    public static Pal DarkPal => Theme.Skin switch { SkinKind.Clean => CleanDark, SkinKind.Tiles => TilesDark, _ => ClassicDark };

    // 정돈(B): 흰 종이, 칸은 칠하지 않고 주마다 가는 선
    private static readonly Pal CleanLight = new(false,
        Theme.Hex("#FFFFFF"), Theme.Hex("#FFFFFF"), Theme.Hex("#191F28"), Theme.Hex("#6B7684"), Theme.Hex("#B0B8C1"), Theme.Hex("#EBEDF0"),
        Theme.Hex("#4F6BED"), Theme.Hex("#EEF1FE"), Theme.Hex("#F04452"), Theme.Hex("#3D7BF0"), Theme.Hex("#E8890C"), Theme.Hex("#20A974"),
        Theme.Hex("#F7F8FA"), Color.FromArgb(0, 255, 255, 255), Color.FromArgb(0, 255, 255, 255)) { Kind = SkinKind.Clean };
    private static readonly Pal CleanDark = new(true,
        Theme.Hex("#1B1D22"), Theme.Hex("#1B1D22"), Theme.Hex("#ECEEF1"), Theme.Hex("#9AA1AB"), Theme.Hex("#5D646E"), Theme.Hex("#2C3038"),
        Theme.Hex("#8096FF"), Theme.Hex("#2C3459"), Theme.Hex("#FF6B73"), Theme.Hex("#7EA6FF"), Theme.Hex("#FFB547"), Theme.Hex("#3BD39A"),
        Theme.Hex("#23262C"), Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0, 0, 0, 0)) { Kind = SkinKind.Clean };
    // 칸(C): 흰 종이 + 옅은 회색 칸 하나로
    private static readonly Pal TilesLight = CleanLight with { Tile = Theme.Hex("#F4F5F7"), Kind = SkinKind.Tiles };
    private static readonly Pal TilesDark = CleanDark with { Tile = Theme.Hex("#25282E"), Kind = SkinKind.Tiles };

    // 처음 모양(A): 베이지 종이 + 칸마다 색
    private static readonly Pal ClassicLight = new(false,
        Theme.Hex("#FFFCF6"), Theme.Hex("#F6F2EA"), Theme.Hex("#2A2C33"), Theme.Hex("#878B95"), Theme.Hex("#B8BBC3"), Theme.Hex("#ECE6DC"),
        Theme.Hex("#4F6BED"), Theme.Hex("#E9EDFF"), Theme.Hex("#EE5A5F"), Theme.Hex("#4677E6"), Theme.Hex("#F29A0B"), Theme.Hex("#20A974"),
        Theme.Hex("#FFFFFF"), Theme.Hex("#FFFFFF"), Theme.Hex("#E8E2D8"));

    private static readonly Pal ClassicDark = new(true,
        Theme.Hex("#22242A"), Theme.Hex("#2C2F36"), Theme.Hex("#F0F1F4"), Theme.Hex("#A1A7B2"), Theme.Hex("#6E7480"), Theme.Hex("#363942"),
        Theme.Hex("#8096FF"), Theme.Hex("#343C66"), Theme.Hex("#FF7B80"), Theme.Hex("#8CAEFF"), Theme.Hex("#FFB547"), Theme.Hex("#3BD39A"),
        Theme.Hex("#2A2D34"), Theme.Hex("#30333B"), Theme.Hex("#3D414B"));
}

/// <summary>깃털 캘린더 모양 — 프리텐다드(본문)·페이퍼로지(제목)·토스페이스(그림 파일로 넣음)</summary>
internal static class Theme
{
    // 캐시는 아래 색 필드보다 먼저 만들어져야 함 (정적 필드는 적힌 순서대로 초기화)
    private static readonly Dictionary<string, Color> HexCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<uint, SolidColorBrush> BrushCache = new();

    // 창(편집·설정)에 쓰는 밝은 색
    public static Color Accent { get; private set; } = Hex("#4F6BED");
    public static Color AccentDeep { get; private set; } = Hex("#3D57D6");
    public static Color AccentSoft { get; private set; } = Hex("#ECEFFE");
    public static Color Ink { get; private set; } = Hex("#2A2C33");
    public static Color Sub { get; private set; } = Hex("#868B95");
    public static Color Faint { get; private set; } = Hex("#B5B8C0");
    public static Color Line { get; private set; } = Hex("#ECE6DC");
    public static Color LineStrong { get; private set; } = Hex("#E2DBCF");
    public static Color Surface { get; private set; } = Hex("#FFFFFF");
    public static Color Back { get; private set; } = Hex("#F7F4EE");
    public static Color Hover { get; private set; } = Hex("#F4F0E9");
    public static Color Holiday { get; private set; } = Hex("#EE5A5F");
    public static Color DangerSoft { get; private set; } = Hex("#FDECEC");
    public static Color Saturday { get; private set; } = Hex("#4677E6");
    public static Color Warn { get; private set; } = Hex("#F29A0B");
    public static Color WarnSoft { get; private set; } = Hex("#FFF4DE");
    public static Color Ok { get; private set; } = Hex("#20A974");
    public static Color OkSoft { get; private set; } = Hex("#E3F6EE");
    public static Color Feather { get; private set; } = Hex("#FFC43D");
    public static Color FeatherSoft { get; private set; } = Hex("#FFF6D9");

    /// <summary>창 테두리 (겹친 창끼리 경계가 보이게)</summary>
    public static Color WindowEdge { get; private set; } = Hex("#D3CCBF");

    /// <summary>설정 묶음 칸 바탕 (처음 모양은 살짝 따뜻한 흰색)</summary>
    public static Color GroupBack { get; private set; } = Hex("#FFFDF9");

    /// <summary>지금 스킨 — 처음 모양 · 정돈 · 칸</summary>
    public static SkinKind Skin { get; private set; } = SkinKind.Classic;
    public static bool Modern => Skin != SkinKind.Classic;

    public static SkinKind ParseSkin(string? key) => key switch { "classic" => SkinKind.Classic, "tiles" => SkinKind.Tiles, _ => SkinKind.Clean };
    public static string SkinKey(SkinKind k) => k switch { SkinKind.Classic => "classic", SkinKind.Tiles => "tiles", _ => "clean" };

    // 처음 모양의 베이지 계열 → 새 스킨의 차분한 회색 계열 (모양 사전 XAML 글에도 같은 표로 바꿔 넣음)
    private static readonly (string Classic, string Modern)[] SkinSwap =
    {
        ("#2A2C33", "#191F28"), ("#868B95", "#6B7684"), ("#B5B8C0", "#B0B8C1"), ("#ECE6DC", "#EBEDF0"), ("#E2DBCF", "#E1E4E8"),
        ("#F7F4EE", "#F5F6F8"), ("#F4F0E9", "#F2F4F6"), ("#CFC7BA", "#C9CED4"), ("#E8E2D8", "#E5E8EB"), ("#CFC8BC", "#CDD1D6"),
        ("#DDD7CC", "#DFE2E6"), ("#D7D0C4", "#D5D9DE"), ("#9A9EA7", "#8B95A1"), ("#33353D", "#333D4B"), ("#FFFDF9", "#FFFFFF"),
    };

    private static ResourceDictionary? _styles;

    /// <summary>스킨 바꾸기 — 창 색과 기본 모양(단추·입력칸 등)을 다시 만듦. 이미 떠 있는 창은 새로 열어야 바뀜</summary>
    public static void ApplySkin(SkinKind k)
    {
        Skin = k;
        string C(string classic) => k == SkinKind.Classic ? classic : SkinSwap.First(x => x.Classic == classic).Modern;
        Ink = Hex(C("#2A2C33"));
        Sub = Hex(C("#868B95"));
        Faint = Hex(C("#B5B8C0"));
        Line = Hex(C("#ECE6DC"));
        LineStrong = Hex(C("#E2DBCF"));
        Back = Hex(C("#F7F4EE"));
        Hover = Hex(C("#F4F0E9"));
        GroupBack = Hex(C("#FFFDF9"));
        WindowEdge = Hex(k == SkinKind.Classic ? "#D3CCBF" : "#CDD2D8");
        AccentSoft = Hex(k == SkinKind.Classic ? "#ECEFFE" : "#EEF1FE");
        Holiday = Hex(k == SkinKind.Classic ? "#EE5A5F" : "#F04452");
        Saturday = Hex(k == SkinKind.Classic ? "#4677E6" : "#3D7BF0");
        var app = Application.Current;
        if (app == null) return;
        try
        {
            var xaml = StylesXaml;
            if (k != SkinKind.Classic)
                foreach (var (a, b) in SkinSwap) xaml = xaml.Replace(a, b, StringComparison.OrdinalIgnoreCase);
            var dict = (ResourceDictionary)XamlReader.Parse(xaml);
            if (_styles != null) app.Resources.MergedDictionaries.Remove(_styles);
            app.Resources.MergedDictionaries.Add(dict);
            _styles = dict;
            StyleError = null;
        }
        catch (Exception ex)
        {
            Diagnostics.Log("styles: " + ex.Message);
            StyleError = ex.Message;
        }
    }

    public static FontFamily Body { get; private set; } = new("Malgun Gothic");
    public static FontFamily Title { get; private set; } = new("Malgun Gothic");

    public static void Init(string? skin = null)
    {
        var fontsDir = Path.Combine(AppContext.BaseDirectory, "fonts") + Path.DirectorySeparatorChar;
        var baseUri = new Uri(fontsDir);
        // 본문: 나눔고딕 — 작은 글씨를 화면 칸에 맞춰 주는 힌팅이 들어 있어 윈도 100% 화면에서도 또렷함
        // (프리텐다드는 힌팅이 없어 12~13px 한글이 흐려 보였음. 2026.12 실제 화면 비교로 고름)
        bool hasNanum = File.Exists(Path.Combine(fontsDir, "NanumGothic.ttf"));
        bool hasPaperlogy = File.Exists(Path.Combine(fontsDir, "Paperlogy-8ExtraBold.ttf"));
        Body = hasNanum
            ? new FontFamily(baseUri, "./#NanumGothic, Segoe UI Symbol, Segoe UI Emoji, Malgun Gothic")
            : new FontFamily("NanumGothic, Segoe UI Symbol, Segoe UI Emoji, Malgun Gothic");
        // ☐·☑ 같은 기호가 그림 글꼴(검은 네모)로 섞여 나오지 않게 기호 글꼴을 먼저 씀
        Title = hasPaperlogy
            ? new FontFamily(baseUri, "./#Paperlogy, ./#NanumGothic, Segoe UI Symbol, Segoe UI Emoji, Malgun Gothic")
            : Body;

        var app = Application.Current;
        app.Resources["BodyFont"] = Body;
        app.Resources["TitleFont"] = Title;
        ApplySkin(ParseSkin(skin));
    }

    /// <summary>모양 사전 읽기 실패 내용 (화면 점검에서 확인)</summary>
    public static string? StyleError { get; private set; }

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
        var col = opacity >= 1 ? c : Color.FromArgb((byte)Math.Round(c.A * Math.Clamp(opacity, 0, 1)), c.R, c.G, c.B);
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

    /// <summary>두 색 섞기 (t=0이면 a, 1이면 b) — 반투명 대신 불투명 파스텔을 만들 때</summary>
    public static Color Mix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    }

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>작은 떠 있는 창(알림·빠른 입력·팝오버)에 쓰는 그림자</summary>
    public static System.Windows.Media.Effects.DropShadowEffect Shadow(double blur = 18, double depth = 3, double opacity = 0.16) =>
        new() { BlurRadius = blur, ShadowDepth = depth, Direction = 270, Opacity = opacity, Color = Colors.Black };

    /// <summary>
    /// 가벼운 그림자: 효과(Effect) 대신 테두리 몇 겹으로 흉내 냄.
    /// 투명 창은 효과를 쓰면 CPU로 다시 그려서 무거워지므로 바탕화면 달력에는 이것을 씀
    /// </summary>
    public static UIElement SoftShadow(UIElement child, double radius, bool dark = false)
    {
        // 음수 여백 없이: 내용을 안쪽(10,8,10,12)에 두고 그림자 테두리를 그 바깥으로 조금씩 넓힘
        var g = new Grid();
        double[] alphas = dark ? new[] { 0.10, 0.07, 0.04 } : new[] { 0.045, 0.03, 0.018 };
        var inner = new Thickness(10, 8, 10, 12);
        for (int i = 0; i < alphas.Length; i++)
        {
            double grow = (i + 1) * 2.0;
            g.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(radius + grow),
                Background = Brush(Colors.Black, alphas[i]),
                Margin = new Thickness(inner.Left - grow, inner.Top - grow + 2, inner.Right - grow, inner.Bottom - grow - 3),
                IsHitTestVisible = false,
            });
        }
        if (child is FrameworkElement fe) fe.Margin = inner;
        g.Children.Add(child);
        return g;
    }

    public static readonly CultureInfo Ko = CultureInfo.GetCultureInfo("ko-KR");

    public static string DateLabel(DateOnly d) => d.ToString("M월 d일 (ddd)", Ko);

    /// <summary>기본 모양 (단추·입력칸·고르기·체크·스위치·끌기 막대·스크롤·풍선 도움말). 코드 대신 XAML 글로 둬서 한눈에 보이게 함</summary>
    private const string StylesXaml = """
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    xmlns:ui="clr-namespace:FeatherCalendar.App.Ui;assembly=FeatherCalendar">

  <ui:HalfHeightConverter x:Key="Half"/>

  <!-- 단추: 배경 위에 글자색을 살짝 덮어 눌림·올림을 보여 줌 (스타일마다 따로 만들 필요 없음) -->
  <ControlTemplate x:Key="BtnT" TargetType="Button">
    <Grid>
      <Border x:Name="b" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}"
              BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="12"/>
      <Border x:Name="h" Background="{TemplateBinding Foreground}" CornerRadius="12" Opacity="0"/>
      <ContentPresenter Margin="{TemplateBinding Padding}" HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}"
                        VerticalAlignment="Center" RecognizesAccessKey="False"/>
    </Grid>
    <ControlTemplate.Triggers>
      <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="h" Property="Opacity" Value="0.07"/></Trigger>
      <Trigger Property="IsPressed" Value="True"><Setter TargetName="h" Property="Opacity" Value="0.15"/></Trigger>
      <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.45"/></Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate>

  <ControlTemplate x:Key="PillT" TargetType="Button">
    <Grid>
      <Border x:Name="b" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}"
              BorderThickness="{TemplateBinding BorderThickness}"
              CornerRadius="{Binding ActualHeight, RelativeSource={RelativeSource TemplatedParent}, Converter={StaticResource Half}}"/>
      <Border x:Name="h" Background="{TemplateBinding Foreground}" Opacity="0"
              CornerRadius="{Binding ActualHeight, RelativeSource={RelativeSource TemplatedParent}, Converter={StaticResource Half}}"/>
      <ContentPresenter Margin="{TemplateBinding Padding}" HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}"
                        VerticalAlignment="Center" RecognizesAccessKey="False"/>
    </Grid>
    <ControlTemplate.Triggers>
      <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="h" Property="Opacity" Value="0.08"/></Trigger>
      <Trigger Property="IsPressed" Value="True"><Setter TargetName="h" Property="Opacity" Value="0.16"/></Trigger>
      <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.45"/></Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate>

  <Style TargetType="Button">
    <Setter Property="Foreground" Value="#2A2C33"/>
    <Setter Property="Background" Value="#FFFFFF"/>
    <Setter Property="BorderBrush" Value="#E2DBCF"/>
    <Setter Property="BorderThickness" Value="1"/>
    <Setter Property="Padding" Value="14,7"/>
    <Setter Property="FontSize" Value="13"/>
    <Setter Property="FontWeight" Value="Medium"/>
    <Setter Property="Cursor" Value="Hand"/>
    <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
    <Setter Property="HorizontalContentAlignment" Value="Center"/>
    <Setter Property="Template" Value="{StaticResource BtnT}"/>
  </Style>

  <Style x:Key="Primary" TargetType="Button" BasedOn="{StaticResource {x:Type Button}}">
    <Setter Property="Background" Value="#4F6BED"/>
    <Setter Property="BorderBrush" Value="#4F6BED"/>
    <Setter Property="Foreground" Value="White"/>
    <Setter Property="FontWeight" Value="SemiBold"/>
  </Style>

  <Style x:Key="Danger" TargetType="Button" BasedOn="{StaticResource {x:Type Button}}">
    <Setter Property="Foreground" Value="#E5484D"/>
    <Setter Property="BorderBrush" Value="#F6D3D4"/>
  </Style>

  <Style x:Key="DangerFill" TargetType="Button" BasedOn="{StaticResource {x:Type Button}}">
    <Setter Property="Background" Value="#E5484D"/>
    <Setter Property="BorderBrush" Value="#E5484D"/>
    <Setter Property="Foreground" Value="White"/>
    <Setter Property="FontWeight" Value="SemiBold"/>
  </Style>

  <Style x:Key="Soft" TargetType="Button" BasedOn="{StaticResource {x:Type Button}}">
    <Setter Property="Background" Value="#ECEFFE"/>
    <Setter Property="BorderBrush" Value="#ECEFFE"/>
    <Setter Property="Foreground" Value="#3D57D6"/>
    <Setter Property="FontWeight" Value="SemiBold"/>
  </Style>

  <Style x:Key="Ghost" TargetType="Button" BasedOn="{StaticResource {x:Type Button}}">
    <Setter Property="Background" Value="Transparent"/>
    <Setter Property="BorderBrush" Value="Transparent"/>
    <Setter Property="Padding" Value="8,5"/>
  </Style>

  <Style x:Key="Pill" TargetType="Button" BasedOn="{StaticResource {x:Type Button}}">
    <Setter Property="Template" Value="{StaticResource PillT}"/>
    <Setter Property="Padding" Value="12,6"/>
  </Style>

  <Style x:Key="PrimaryPill" TargetType="Button" BasedOn="{StaticResource Primary}">
    <Setter Property="Template" Value="{StaticResource PillT}"/>
    <Setter Property="Padding" Value="16,8"/>
  </Style>

  <Style x:Key="SoftPill" TargetType="Button" BasedOn="{StaticResource Soft}">
    <Setter Property="Template" Value="{StaticResource PillT}"/>
    <Setter Property="Padding" Value="12,6"/>
  </Style>

  <Style x:Key="GhostPill" TargetType="Button" BasedOn="{StaticResource Ghost}">
    <Setter Property="Template" Value="{StaticResource PillT}"/>
  </Style>

  <!-- 입력칸 -->
  <Style TargetType="TextBox">
    <Setter Property="Padding" Value="10,7"/>
    <Setter Property="FontSize" Value="13.5"/>
    <Setter Property="Foreground" Value="#2A2C33"/>
    <Setter Property="BorderBrush" Value="#E2DBCF"/>
    <Setter Property="Background" Value="White"/>
    <Setter Property="CaretBrush" Value="#4F6BED"/>
    <Setter Property="SelectionBrush" Value="#4F6BED"/>
    <Setter Property="VerticalContentAlignment" Value="Center"/>
    <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="TextBox">
          <Border x:Name="b" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" CornerRadius="12">
            <ScrollViewer x:Name="PART_ContentHost" VerticalAlignment="{TemplateBinding VerticalContentAlignment}"
                          Focusable="False" HorizontalScrollBarVisibility="Hidden"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="b" Property="BorderBrush" Value="#CFC7BA"/></Trigger>
            <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="b" Property="BorderBrush" Value="#4F6BED"/></Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.55"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- 테두리 없이 크게 쓰는 제목 칸 -->
  <Style x:Key="TitleBox" TargetType="TextBox">
    <Setter Property="FontSize" Value="20"/>
    <Setter Property="FontWeight" Value="SemiBold"/>
    <Setter Property="Foreground" Value="#2A2C33"/>
    <Setter Property="CaretBrush" Value="#4F6BED"/>
    <Setter Property="Background" Value="Transparent"/>
    <Setter Property="Padding" Value="2,6"/>
    <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="TextBox">
          <Border x:Name="b" Background="{TemplateBinding Background}" BorderBrush="#E2DBCF" BorderThickness="0,0,0,1.5">
            <ScrollViewer x:Name="PART_ContentHost" Focusable="False" HorizontalScrollBarVisibility="Hidden"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="b" Property="BorderBrush" Value="#4F6BED"/></Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.6"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType="PasswordBox">
    <Setter Property="Padding" Value="10,7"/>
    <Setter Property="FontSize" Value="13.5"/>
    <Setter Property="Foreground" Value="#2A2C33"/>
    <Setter Property="BorderBrush" Value="#E2DBCF"/>
    <Setter Property="Background" Value="White"/>
    <Setter Property="CaretBrush" Value="#4F6BED"/>
    <Setter Property="SelectionBrush" Value="#4F6BED"/>
    <Setter Property="VerticalContentAlignment" Value="Center"/>
    <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="PasswordBox">
          <Border x:Name="b" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" CornerRadius="12">
            <ScrollViewer x:Name="PART_ContentHost" VerticalAlignment="{TemplateBinding VerticalContentAlignment}"
                          Focusable="False" HorizontalScrollBarVisibility="Hidden"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="b" Property="BorderBrush" Value="#CFC7BA"/></Trigger>
            <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="b" Property="BorderBrush" Value="#4F6BED"/></Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.55"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- 고르기 칸 -->
  <ControlTemplate x:Key="ComboToggle" TargetType="ToggleButton">
    <Border x:Name="b" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" CornerRadius="12">
      <Path x:Name="arrow" HorizontalAlignment="Right" VerticalAlignment="Center" Margin="0,1,12,0" Data="M0,0 L4.5,4.5 L9,0"
            Stroke="#9A9EA7" StrokeThickness="1.7" StrokeStartLineCap="Round" StrokeEndLineCap="Round" StrokeLineJoin="Round"/>
    </Border>
    <ControlTemplate.Triggers>
      <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="b" Property="BorderBrush" Value="#CFC7BA"/></Trigger>
      <Trigger Property="IsChecked" Value="True"><Setter TargetName="b" Property="BorderBrush" Value="#4F6BED"/><Setter TargetName="arrow" Property="Stroke" Value="#4F6BED"/></Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate>

  <Style TargetType="ComboBox">
    <Setter Property="FontSize" Value="13"/>
    <Setter Property="Foreground" Value="#2A2C33"/>
    <Setter Property="Background" Value="#FFFFFF"/>
    <Setter Property="BorderBrush" Value="#E2DBCF"/>
    <Setter Property="Padding" Value="12,7,32,7"/>
    <Setter Property="MinHeight" Value="34"/>
    <Setter Property="Cursor" Value="Hand"/>
    <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
    <Setter Property="MaxDropDownHeight" Value="300"/>
    <Setter Property="ScrollViewer.HorizontalScrollBarVisibility" Value="Disabled"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ComboBox">
          <Grid>
            <ToggleButton x:Name="tg" Template="{StaticResource ComboToggle}" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}"
                          Focusable="False" ClickMode="Press"
                          IsChecked="{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}"/>
            <ContentPresenter x:Name="cp" IsHitTestVisible="False" Margin="{TemplateBinding Padding}" VerticalAlignment="Center" HorizontalAlignment="Left"
                              Content="{TemplateBinding SelectionBoxItem}" ContentTemplate="{TemplateBinding SelectionBoxItemTemplate}"
                              ContentTemplateSelector="{TemplateBinding ItemTemplateSelector}"/>
            <TextBox x:Name="PART_EditableTextBox" Style="{x:Null}" Visibility="Hidden" Margin="6,0,28,0" Padding="4,0,0,0" VerticalAlignment="Center"
                     Background="Transparent" BorderThickness="0" IsReadOnly="{TemplateBinding IsReadOnly}"
                     FontSize="{TemplateBinding FontSize}" Foreground="{TemplateBinding Foreground}" CaretBrush="#4F6BED"/>
            <Popup x:Name="PART_Popup" Placement="Bottom" VerticalOffset="4" AllowsTransparency="True" Focusable="False" PopupAnimation="Fade"
                   IsOpen="{Binding IsDropDownOpen, RelativeSource={RelativeSource TemplatedParent}}">
              <Grid Margin="0,0,10,12" MinWidth="{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}" MaxHeight="{TemplateBinding MaxDropDownHeight}">
                <!-- 그림자는 뒤판에만 (글자 판에 그림자를 걸면 글자가 회색조로 흐려짐) -->
                <Border Background="#FFFFFF" CornerRadius="14" IsHitTestVisible="False">
                  <Border.Effect><DropShadowEffect BlurRadius="16" ShadowDepth="3" Direction="270" Opacity="0.13"/></Border.Effect>
                </Border>
                <Border Background="#FFFFFF" BorderBrush="#E8E2D8" BorderThickness="1" CornerRadius="14" Padding="5" RenderOptions.ClearTypeHint="Enabled">
                  <ScrollViewer SnapsToDevicePixels="True" VerticalScrollBarVisibility="Auto">
                    <ItemsPresenter KeyboardNavigation.DirectionalNavigation="Contained"/>
                  </ScrollViewer>
                </Border>
              </Grid>
            </Popup>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property="IsEditable" Value="True">
              <Setter TargetName="PART_EditableTextBox" Property="Visibility" Value="Visible"/>
              <Setter TargetName="cp" Property="Visibility" Value="Hidden"/>
            </Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.5"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key="PillCombo" TargetType="ComboBox" BasedOn="{StaticResource {x:Type ComboBox}}">
    <Setter Property="Background" Value="#F4F0E9"/>
    <Setter Property="BorderBrush" Value="#F4F0E9"/>
    <Setter Property="FontWeight" Value="Medium"/>
    <Setter Property="Padding" Value="12,6,32,6"/>
    <Setter Property="MinHeight" Value="32"/>
  </Style>

  <Style TargetType="ComboBoxItem">
    <Setter Property="Padding" Value="10,7"/>
    <Setter Property="Cursor" Value="Hand"/>
    <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ComboBoxItem">
          <Border x:Name="b" Background="Transparent" CornerRadius="9" Padding="{TemplateBinding Padding}">
            <ContentPresenter/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsHighlighted" Value="True"><Setter TargetName="b" Property="Background" Value="#F4F0E9"/></Trigger>
            <Trigger Property="IsSelected" Value="True"><Setter TargetName="b" Property="Background" Value="#ECEFFE"/><Setter Property="Foreground" Value="#3D57D6"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- 체크 상자: 둥근 네모 -->
  <Style TargetType="CheckBox">
    <Setter Property="FontSize" Value="13"/>
    <Setter Property="Foreground" Value="#2A2C33"/>
    <Setter Property="Cursor" Value="Hand"/>
    <Setter Property="Margin" Value="0,4"/>
    <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="CheckBox">
          <Grid Background="Transparent">
            <Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
            <Border x:Name="box" Width="19" Height="19" CornerRadius="6" BorderThickness="1.6" BorderBrush="#CFC8BC" Background="#FFFFFF" VerticalAlignment="Center">
              <Path x:Name="mark" Data="M3.6,8.6 L7,11.8 L12.6,5.2" Stroke="White" StrokeThickness="2.2" StrokeStartLineCap="Round" StrokeEndLineCap="Round"
                    StrokeLineJoin="Round" Visibility="Collapsed"/>
            </Border>
            <ContentPresenter Grid.Column="1" Margin="8,0,0,0" VerticalAlignment="Center" RecognizesAccessKey="False"/>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="box" Property="BorderBrush" Value="#4F6BED"/></Trigger>
            <Trigger Property="IsChecked" Value="True">
              <Setter TargetName="box" Property="Background" Value="#4F6BED"/>
              <Setter TargetName="box" Property="BorderBrush" Value="#4F6BED"/>
              <Setter TargetName="mark" Property="Visibility" Value="Visible"/>
            </Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.5"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- 켜고 끄는 스위치: 글은 왼쪽, 스위치는 오른쪽 -->
  <Style x:Key="Switch" TargetType="CheckBox">
    <Setter Property="FontSize" Value="13.5"/>
    <Setter Property="Foreground" Value="#2A2C33"/>
    <Setter Property="Cursor" Value="Hand"/>
    <Setter Property="Margin" Value="0,5"/>
    <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
    <Setter Property="HorizontalAlignment" Value="Stretch"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="CheckBox">
          <Grid Background="Transparent">
            <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
            <ContentPresenter VerticalAlignment="Center" Margin="0,0,14,0" RecognizesAccessKey="False"/>
            <Border x:Name="track" Grid.Column="1" Width="40" Height="23" CornerRadius="12" Background="#DDD7CC" VerticalAlignment="Center">
              <Border x:Name="thumb" Width="19" Height="19" CornerRadius="10" Background="White" HorizontalAlignment="Left" Margin="2,0,0,0"/>
            </Border>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property="IsChecked" Value="True">
              <Setter TargetName="track" Property="Background" Value="#4F6BED"/>
              <Setter TargetName="thumb" Property="HorizontalAlignment" Value="Right"/>
              <Setter TargetName="thumb" Property="Margin" Value="0,0,2,0"/>
            </Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.5"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType="RadioButton">
    <Setter Property="FontSize" Value="13"/>
    <Setter Property="Foreground" Value="#2A2C33"/>
    <Setter Property="Margin" Value="0,4,16,4"/>
    <Setter Property="Cursor" Value="Hand"/>
    <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="RadioButton">
          <Grid Background="Transparent">
            <Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
            <Border x:Name="ring" Width="19" Height="19" CornerRadius="10" BorderThickness="1.6" BorderBrush="#CFC8BC" Background="White" VerticalAlignment="Center">
              <Ellipse x:Name="dot" Width="9" Height="9" Fill="#4F6BED" Visibility="Collapsed"/>
            </Border>
            <ContentPresenter Grid.Column="1" Margin="8,0,0,0" VerticalAlignment="Center" RecognizesAccessKey="False"/>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="ring" Property="BorderBrush" Value="#4F6BED"/></Trigger>
            <Trigger Property="IsChecked" Value="True">
              <Setter TargetName="ring" Property="BorderBrush" Value="#4F6BED"/>
              <Setter TargetName="dot" Property="Visibility" Value="Visible"/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- 끌기 막대 -->
  <Style x:Key="SliderFill" TargetType="RepeatButton">
    <Setter Property="Focusable" Value="False"/>
    <Setter Property="IsTabStop" Value="False"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="RepeatButton"><Border Height="6" CornerRadius="3" Background="#4F6BED"/></ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key="SliderEmpty" TargetType="RepeatButton">
    <Setter Property="Focusable" Value="False"/>
    <Setter Property="IsTabStop" Value="False"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="RepeatButton"><Border Background="Transparent"/></ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key="SliderThumb" TargetType="Thumb">
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="Thumb"><Ellipse Width="20" Height="20" Fill="White" Stroke="#4F6BED" StrokeThickness="2.5"/></ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType="Slider">
    <Setter Property="Cursor" Value="Hand"/>
    <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="Slider">
          <Grid Height="26" Background="Transparent">
            <Border Height="6" CornerRadius="3" Background="#E8E2D8" VerticalAlignment="Center" Margin="2,0"/>
            <Track x:Name="PART_Track" VerticalAlignment="Center">
              <Track.DecreaseRepeatButton><RepeatButton Style="{StaticResource SliderFill}" Command="Slider.DecreaseLarge"/></Track.DecreaseRepeatButton>
              <Track.IncreaseRepeatButton><RepeatButton Style="{StaticResource SliderEmpty}" Command="Slider.IncreaseLarge"/></Track.IncreaseRepeatButton>
              <Track.Thumb><Thumb Style="{StaticResource SliderThumb}"/></Track.Thumb>
            </Track>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- 얇은 스크롤 막대 -->
  <Style x:Key="ScrollThumb" TargetType="Thumb">
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="Thumb"><Border CornerRadius="4" Background="#D7D0C4"/></ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key="ScrollPage" TargetType="RepeatButton">
    <Setter Property="Focusable" Value="False"/>
    <Setter Property="IsTabStop" Value="False"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="RepeatButton"><Border Background="Transparent"/></ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType="ScrollBar">
    <Setter Property="Width" Value="10"/>
    <Setter Property="MinWidth" Value="10"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ScrollBar">
          <Grid Background="Transparent">
            <Track x:Name="PART_Track" IsDirectionReversed="True" Margin="2,3">
              <Track.DecreaseRepeatButton><RepeatButton Style="{StaticResource ScrollPage}" Command="ScrollBar.PageUpCommand"/></Track.DecreaseRepeatButton>
              <Track.IncreaseRepeatButton><RepeatButton Style="{StaticResource ScrollPage}" Command="ScrollBar.PageDownCommand"/></Track.IncreaseRepeatButton>
              <Track.Thumb><Thumb Style="{StaticResource ScrollThumb}"/></Track.Thumb>
            </Track>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
    <Style.Triggers>
      <Trigger Property="Orientation" Value="Horizontal">
        <Setter Property="Width" Value="Auto"/>
        <Setter Property="MinWidth" Value="0"/>
        <Setter Property="Height" Value="10"/>
        <Setter Property="MinHeight" Value="10"/>
        <Setter Property="Template">
          <Setter.Value>
            <ControlTemplate TargetType="ScrollBar">
              <Grid Background="Transparent">
                <Track x:Name="PART_Track" IsDirectionReversed="False" Margin="3,2">
                  <Track.DecreaseRepeatButton><RepeatButton Style="{StaticResource ScrollPage}" Command="ScrollBar.PageLeftCommand"/></Track.DecreaseRepeatButton>
                  <Track.IncreaseRepeatButton><RepeatButton Style="{StaticResource ScrollPage}" Command="ScrollBar.PageRightCommand"/></Track.IncreaseRepeatButton>
                  <Track.Thumb><Thumb Style="{StaticResource ScrollThumb}"/></Track.Thumb>
                </Track>
              </Grid>
            </ControlTemplate>
          </Setter.Value>
        </Setter>
      </Trigger>
    </Style.Triggers>
  </Style>

  <!-- 풍선 도움말: 짙은 둥근 말풍선 -->
  <Style TargetType="ToolTip">
    <Setter Property="FontFamily" Value="{DynamicResource BodyFont}"/>
    <Setter Property="FontSize" Value="12"/>
    <Setter Property="Foreground" Value="White"/>
    <Setter Property="HasDropShadow" Value="False"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ToolTip">
          <Border Background="#33353D" CornerRadius="9" Padding="10,6">
            <ContentPresenter/>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- 글 입력칸의 오른쪽 단추 메뉴 (잘라내기·복사·붙여넣기) -->
  <Style TargetType="ContextMenu">
    <Setter Property="FontFamily" Value="{DynamicResource BodyFont}"/>
    <Setter Property="FontSize" Value="13"/>
    <Setter Property="Foreground" Value="#2A2C33"/>
    <Setter Property="HasDropShadow" Value="False"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ContextMenu">
          <Border Background="White" BorderBrush="#E8E2D8" BorderThickness="1" CornerRadius="12" Padding="5" MinWidth="150">
            <StackPanel IsItemsHost="True" KeyboardNavigation.DirectionalNavigation="Cycle"/>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType="MenuItem">
    <Setter Property="Cursor" Value="Hand"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="MenuItem">
          <Border x:Name="b" Background="Transparent" CornerRadius="8" Padding="10,6">
            <ContentPresenter ContentSource="Header" RecognizesAccessKey="True"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsHighlighted" Value="True"><Setter TargetName="b" Property="Background" Value="#F4F0E9"/></Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.45"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType="Separator">
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="Separator"><Border Height="1" Background="#ECE6DC" Margin="6,4"/></ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- 목록 줄: 둥근 칸, 올리면 살짝 -->
  <Style TargetType="ListBoxItem">
    <Setter Property="Padding" Value="10,8"/>
    <Setter Property="Cursor" Value="Hand"/>
    <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
    <Setter Property="HorizontalContentAlignment" Value="Stretch"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ListBoxItem">
          <Border x:Name="b" Background="Transparent" CornerRadius="12" Padding="{TemplateBinding Padding}" Margin="0,1">
            <ContentPresenter HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="b" Property="Background" Value="#F4F0E9"/></Trigger>
            <Trigger Property="IsSelected" Value="True"><Setter TargetName="b" Property="Background" Value="#ECEFFE"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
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
