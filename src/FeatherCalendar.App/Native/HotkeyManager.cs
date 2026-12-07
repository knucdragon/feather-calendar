using System.Windows.Interop;

namespace FeatherCalendar.App.Native;

/// <summary>어디서든 누르는 단축키 (RegisterHotKey)</summary>
internal sealed class HotkeyManager : IDisposable
{
    private const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;
    private readonly HwndSource _src;
    private readonly Dictionary<int, Action> _actions = new();
    private int _nextId = 1;

    public HotkeyManager()
    {
        var p = new HwndSourceParameters("FeatherCalendarHotkeys") { Width = 0, Height = 0, WindowStyle = 0, ParentWindow = new IntPtr(-3) /* HWND_MESSAGE */ };
        _src = new HwndSource(p);
        _src.AddHook(Hook);
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32.WM_HOTKEY && _actions.TryGetValue(wParam.ToInt32(), out var a))
        {
            handled = true;
            try { a(); } catch { }
        }
        return IntPtr.Zero;
    }

    public void UnregisterAll()
    {
        foreach (var id in _actions.Keys) Win32.UnregisterHotKey(_src.Handle, id);
        _actions.Clear();
    }

    /// <summary>"Ctrl+Alt+A" 같은 글로 등록. 다른 프로그램이 이미 쓰고 있으면 false</summary>
    public bool Register(string? text, Action action)
    {
        if (!TryParse(text, out var mods, out var key)) return false;
        int id = _nextId++;
        uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (!Win32.RegisterHotKey(_src.Handle, id, mods | MOD_NOREPEAT, vk)) return false;
        _actions[id] = action;
        return true;
    }

    public static bool TryParse(string? text, out uint mods, out Key key)
    {
        mods = 0;
        key = Key.None;
        if (string.IsNullOrWhiteSpace(text)) return false;
        foreach (var part in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl": case "control": mods |= MOD_CONTROL; break;
                case "alt": mods |= MOD_ALT; break;
                case "shift": mods |= MOD_SHIFT; break;
                case "win": mods |= MOD_WIN; break;
                default:
                    var p = part.Length == 1 && char.IsDigit(part[0]) ? "D" + part : part;
                    if (!Enum.TryParse(p, true, out key)) return false;
                    break;
            }
        }
        return key != Key.None && mods != 0 && !ShiftOnlyTyping(mods == MOD_SHIFT, key);
    }

    /// <summary>Shift만 누른 글자 키(Shift+A 등)는 어디서든 대문자를 못 치게 되므로 받지 않음 (F1~F24는 괜찮음)</summary>
    private static bool ShiftOnlyTyping(bool shiftOnly, Key key) => shiftOnly && key is not (>= Key.F1 and <= Key.F24);

    /// <summary>키 입력을 "Ctrl+Alt+A" 글로</summary>
    public static string? Format(ModifierKeys mods, Key key)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System)
            return null;
        if (mods == ModifierKeys.None) return null;
        if (ShiftOnlyTyping(mods == ModifierKeys.Shift, key)) return null;
        var parts = new List<string>();
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        var k = key.ToString();
        if (k.Length == 2 && k[0] == 'D' && char.IsDigit(k[1])) k = k[1..];
        parts.Add(k);
        return string.Join("+", parts);
    }

    public void Dispose()
    {
        UnregisterAll();
        _src.Dispose();
    }
}
