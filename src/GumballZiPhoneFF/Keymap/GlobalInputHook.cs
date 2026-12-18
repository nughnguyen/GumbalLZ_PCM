using System.Runtime.InteropServices;
using System.Windows.Input;

namespace GumballZ.IPhoneFF.Keymap;

/// <summary>
/// Hook phím/chuột toàn cục (WH_KEYBOARD_LL + WH_MOUSE_LL) cho chế độ
/// AirPlay: cửa sổ hình là cửa sổ riêng của uxplay-windows nên phím/chuột
/// không đi qua MainWindow. Hook chỉ cài khi AirPlay đang chạy; F8/Esc
/// được bắt ở mọi focus, còn phím chơi/click/di chuột chỉ bị nuốt và
/// chuyển thành chạm khi đang khóa chuột (IsLocked). Ngoài lúc khóa,
/// mọi input đi qua bình thường.
/// </summary>
internal sealed class GlobalInputHook : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WhMouseLl = 14;
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int WmSysKeyDown = 0x0104;
    private const int WmSysKeyUp = 0x0105;
    private const int WmMouseMove = 0x0200;
    private const int WmLButtonDown = 0x0201;
    private const int WmLButtonUp = 0x0202;
    private const int WmRButtonDown = 0x0204;
    private const int WmRButtonUp = 0x0205;
    private const uint LlkhfInjected = 0x10;
    private const uint LlMhfInjected = 0x1;

    private delegate nint HookProc(int code, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint VkCode;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MsLlHookStruct
    {
        public Point Pt;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWindowsHookEx(int idHook, HookProc proc, nint module, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(nint hook);

    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint GetModuleHandle(string? moduleName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    private readonly HookProc _keyboardProc;
    private readonly HookProc _mouseProc;
    private nint _keyboardHook;
    private nint _mouseHook;
    private bool _ignoreNextMove;
    private readonly HashSet<Key> _heldKeys = new();

    public GlobalInputHook()
    {
        _keyboardProc = KeyboardHook;
        _mouseProc = MouseHook;
    }

    /// <summary>Đang khóa chuột: nuốt input chơi và chuyển thành chạm.</summary>
    public bool IsLocked { get; set; }

    public event Action? ToggleLockRequested;
    public event Action? UnlockRequested;
    public event Action<Key, bool>? KeyDown;
    public event Action<Key>? KeyUp;
    public event Action<bool>? MouseButtonDown;
    public event Action<bool>? MouseButtonUp;
    public event Action<double, double>? MouseDelta;

    public bool IsInstalled => _keyboardHook != 0 || _mouseHook != 0;

    public void Install()
    {
        if (IsInstalled) return;
        var module = GetModuleHandle(null);
        _keyboardHook = SetWindowsHookEx(WhKeyboardLl, _keyboardProc, module, 0);
        _mouseHook = SetWindowsHookEx(WhMouseLl, _mouseProc, module, 0);
        AppLog.Write("global-hook",
            $"install keyboard={_keyboardHook != 0} mouse={_mouseHook != 0}");
    }

    public void Uninstall()
    {
        if (_keyboardHook != 0) UnhookWindowsHookEx(_keyboardHook);
        if (_mouseHook != 0) UnhookWindowsHookEx(_mouseHook);
        _keyboardHook = 0;
        _mouseHook = 0;
        IsLocked = false;
        _heldKeys.Clear();
    }

    public void Dispose() => Uninstall();

    /// <summary>Đưa con trỏ về tâm màn hình khi bắt đầu khóa/giữa các delta.</summary>
    public void RecenterCursor()
    {
        var width = GetSystemMetrics(0);   // SM_CXSCREEN
        var height = GetSystemMetrics(1);  // SM_CYSCREEN
        if (width <= 0 || height <= 0) return;
        _ignoreNextMove = true;
        SetCursorPos(width / 2, height / 2);
    }

    private nint KeyboardHook(int code, nint wParam, nint lParam)
    {
        if (code >= 0)
        {
            var info = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
            var injected = (info.Flags & LlkhfInjected) != 0;
            if (!injected)
            {
                var key = KeyInterop.KeyFromVirtualKey((int)info.VkCode);
                var down = wParam is WmKeyDown or WmSysKeyDown;
                var up = wParam is WmKeyUp or WmSysKeyUp;
                if (down && key == Key.F8)
                {
                    ToggleLockRequested?.Invoke();
                    return 1;
                }
                if (IsLocked)
                {
                    if (down && key == Key.Escape)
                    {
                        UnlockRequested?.Invoke();
                        return 1;
                    }
                    if (down) KeyDown?.Invoke(key, !_heldKeys.Add(key));
                    else if (up)
                    {
                        _heldKeys.Remove(key);
                        KeyUp?.Invoke(key);
                    }
                    // Nuốt phím khi đang chơi để cửa sổ AirPlay/app khác
                    // không nhận WASD/click phím tắt.
                    return 1;
                }
            }
        }
        return CallNextHookEx(_keyboardHook, code, wParam, lParam);
    }

    private nint MouseHook(int code, nint wParam, nint lParam)
    {
        if (code >= 0 && IsLocked)
        {
            var info = Marshal.PtrToStructure<MsLlHookStruct>(lParam);
            if ((info.Flags & LlMhfInjected) == 0)
            {
                switch ((int)wParam)
                {
                    case WmMouseMove:
                        if (_ignoreNextMove)
                        {
                            _ignoreNextMove = false;
                            return 1;
                        }
                        var centerX = GetSystemMetrics(0) / 2;
                        var centerY = GetSystemMetrics(1) / 2;
                        var deltaX = info.Pt.X - centerX;
                        var deltaY = info.Pt.Y - centerY;
                        if (deltaX != 0 || deltaY != 0)
                        {
                            MouseDelta?.Invoke(deltaX, deltaY);
                            RecenterCursor();
                        }
                        return 1;
                    case WmLButtonDown:
                        MouseButtonDown?.Invoke(true);
                        return 1;
                    case WmLButtonUp:
                        MouseButtonUp?.Invoke(true);
                        return 1;
                    case WmRButtonDown:
                        MouseButtonDown?.Invoke(false);
                        return 1;
                    case WmRButtonUp:
                        MouseButtonUp?.Invoke(false);
                        return 1;
                }
            }
        }
        return CallNextHookEx(_mouseHook, code, wParam, lParam);
    }
}
