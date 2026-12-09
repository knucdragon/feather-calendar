using System.Text.Json;
using FeatherCalendar.Core.Util;

namespace FeatherCalendar.Core.Store;

public enum WidgetMode { Big, Mini }
public enum TextTheme { Auto, Dark, Light }

public sealed class NotePlacement
{
    public double X { get; set; } = double.NaN;
    public double Y { get; set; } = double.NaN;
    public double W { get; set; } = 240;
    public double H { get; set; } = 220;
    public bool Hidden { get; set; }
    public bool Collapsed { get; set; }
}

public sealed class GoogleCalendarInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#4285F4";
    public bool Primary { get; set; }
    public string AccessRole { get; set; } = "reader";
    public List<int> DefaultReminders { get; set; } = new();
    /// <summary>이 기기에서 보이기 (기기별 보기 범위)</summary>
    public bool Visible { get; set; } = true;
    /// <summary>대한민국 공휴일 같은 휴일 달력 — 칸 공휴일 표시와 겹치므로 기본 숨김</summary>
    public bool IsHolidayCalendar => Id.Contains("#holiday@group.v.calendar.google.com", StringComparison.Ordinal);
    public bool CanWrite => AccessRole is "owner" or "writer";
}

public sealed class GoogleAccountInfo
{
    /// <summary>구글은 메일 주소, 네이버는 'naver:아이디'</summary>
    public string Email { get; set; } = "";
    /// <summary>google · naver</summary>
    public string Provider { get; set; } = "google";
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsNaver => Provider == "naver";
    /// <summary>DPAPI로 암호화한 갱신 토큰 (네이버는 애플리케이션 비밀번호)</summary>
    public string RefreshTokenProtected { get; set; } = "";
    public List<GoogleCalendarInfo> Calendars { get; set; } = new();
    public bool NeedsReconnect { get; set; }
}

public sealed class Hotkeys
{
    public string QuickAdd { get; set; } = "Ctrl+Alt+A";
    public string Search { get; set; } = "Ctrl+Alt+F";
    public string Privacy { get; set; } = "Ctrl+Alt+H";
    public string ToggleMode { get; set; } = "Ctrl+Alt+M";
    public string NewNote { get; set; } = "Ctrl+Alt+N";
    public string Today { get; set; } = "Ctrl+Alt+T";
}

/// <summary>이 기기에만 해당하는 설정 (동기화하지 않음)</summary>
public sealed class DeviceSettings
{
    public string DeviceId { get; set; } = "";
    public string DeviceName { get; set; } = Environment.MachineName;
    public bool FirstRunDone { get; set; }

    // 화면
    public WidgetMode Mode { get; set; } = WidgetMode.Big;
    /// <summary>달력을 띄울 모니터 (비면 주 모니터)</summary>
    public string? Monitor { get; set; }
    public double BigMarginTop { get; set; } = 24;
    public double BigMarginRight { get; set; } = 24;
    public double BigMarginBottom { get; set; } = 24;
    public double BigMarginLeft { get; set; } = 24;
    /// <summary>큰 달력 너비 비율 (작업 영역 대비, 아이콘 영역 뺀 뒤)</summary>
    public double BigWidthRatio { get; set; } = 1.0;
    public double MiniX { get; set; } = double.NaN;
    public double MiniY { get; set; } = double.NaN;
    public double MiniWidth { get; set; } = 340;
    /// <summary>칸 배경 진하기 0~100 (0이면 빈 곳 클릭이 바탕화면으로 감)</summary>
    public int CellOpacity { get; set; } = 18;
    /// <summary>스킨: clean(정돈 — 선만) · tiles(칸 — 옅은 회색 칸) · classic(처음 모양 — 베이지 칸). 기본은 정돈</summary>
    public string Skin { get; set; } = "clean";
    /// <summary>달력 종이 진하기 20~100 (낮을수록 바탕화면이 비침)</summary>
    public int CardOpacity { get; set; } = 92;
    public double FontScale { get; set; } = 1.0;
    public bool ShowLunar { get; set; } = true;
    /// <summary>음력을 날마다 보이기 (끄면 초하루·보름만)</summary>
    public bool LunarEveryDay { get; set; }
    public bool ShowWeekNumbers { get; set; } // 처음엔 끔 (칸이 덜 복잡하게) — 설정 › 화면에서 켬
    public bool WeekStartsMonday { get; set; }
    public bool AvoidIcons { get; set; } = true;
    public TextTheme TextTheme { get; set; } = TextTheme.Auto;
    public bool ShowDeadlineBar { get; set; } = true;
    public bool ShowTodoPanel { get; set; } = true;
    public bool ShowWorkdayInfo { get; set; } = true;

    // 보기 범위
    public List<string> HiddenCategoryIds { get; set; } = new();
    public bool ShowNotes { get; set; } = true;
    public string DefaultCategoryId { get; set; } = Model.CategoryItem.Personal;
    public bool ShowUncategorized { get; set; } = true;
    /// <summary>마지막으로 일정을 넣은 곳 ("cat:분류" 또는 "g:계정|달력")</summary>
    public string? LastEventTarget { get; set; }
    /// <summary>지난번 고른 네이버 달력 ("g:naver:아이디|달력 주소")</summary>
    public string? LastNaverTarget { get; set; }
    /// <summary>지난번 고른 넣을 곳 (google · naver · both · local)</summary>
    public string? LastDestination { get; set; }
    /// <summary>빠른 입력 기본 저장 곳 (비면 LastEventTarget)</summary>
    public string? QuickAddTarget { get; set; }

    // 가림 모드
    public bool PrivacyOn { get; set; }
    public bool AutoPrivacyOnPresentation { get; set; } = true;

    public Hotkeys Hotkeys { get; set; } = new();

    // 알림
    public int DefaultEventReminder { get; set; } = 10;
    public List<int> DeadlineSteps { get; set; } = new() { 7, 3, 1, 0 };
    public int DeadlineHour { get; set; } = 9;
    public bool GoogleReminders { get; set; } = true;
    public bool ReminderSound { get; set; } = true;
    public bool TodoMorningSummary { get; set; } = true;

    public List<DayOfWeek> WorkDays { get; set; } = WorkCalendarDefaults();

    // 구글
    public List<GoogleAccountInfo> GoogleAccounts { get; set; } = new();
    public string? GoogleClientIdOverride { get; set; }
    public string? GoogleClientSecretOverride { get; set; }

    // 동기화
    public bool SyncEnabled { get; set; }
    public string? SyncCodeProtected { get; set; }
    public string? SyncAuthRefreshProtected { get; set; }
    public DateTime? LastSyncUtc { get; set; }

    // AI 문장 입력 (선택)
    public string? GeminiKeyProtected { get; set; }

    public Dictionary<string, NotePlacement> Notes { get; set; } = new();

    public bool StartWithWindows { get; set; } = true;

    private static List<DayOfWeek> WorkCalendarDefaults() => Time.WorkCalendar.DefaultWorkDays.ToList();

    public static DeviceSettings Load(string dir)
    {
        var path = Path.Combine(dir, "settings.json");
        var s = SafeFile.ReadJson(path, t => JsonSerializer.Deserialize<DeviceSettings>(t, Json.Options)) ?? new DeviceSettings();
        if (string.IsNullOrEmpty(s.DeviceId)) s.DeviceId = "pc-" + Ids.New()[..12];
        return s;
    }

    public void Save(string dir) =>
        SafeFile.WriteAllText(Path.Combine(dir, "settings.json"), JsonSerializer.Serialize(this, Json.Pretty));

    public bool IsCategoryVisible(string? categoryId) =>
        categoryId == null ? ShowUncategorized : !HiddenCategoryIds.Contains(categoryId);
}
