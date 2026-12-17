using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace GumballZ.IPhoneFF.Controls;

public sealed class NativePreviewHost : HwndHost
{
    private const int ChildPreviewStyle = 0x50000004; // WS_CHILD | WS_VISIBLE | SS_BLACKRECT

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(
        int extendedStyle, string className, string windowName, int style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint hwnd);

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        var window = CreateWindowEx(0, "STATIC", "", ChildPreviewStyle,
            0, 0, 1, 1, hwndParent.Handle, 0, 0, 0);
        if (window == 0) throw new Win32Exception();
        return new HandleRef(this, window);
    }

    protected override void DestroyWindowCore(HandleRef hwnd) => DestroyWindow(hwnd.Handle);
}
