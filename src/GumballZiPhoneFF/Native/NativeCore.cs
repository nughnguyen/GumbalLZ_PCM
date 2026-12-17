using System;
using System.Runtime.InteropServices;

namespace GumballZ.IPhoneFF.Native;

public enum ConnectionState : int
{
    Disconnected = 0,
    UsbPresentNoMux = 1,
    Connected = 2,
    Paired = 3,
    Ready = 4,
    Error = 5,
}

public enum CaptureState : int
{
    Idle = 0,
    ActivatingUsb = 1,
    WaitingForDevice = 2,
    Handshaking = 3,
    Streaming = 4,
    Stopping = 5,
    Stopped = 6,
    Error = 7,
}

public enum CaptureFailureKind : int
{
    None = 0,
    UsbConnection = 1,
    SessionCreation = 2,
    Driver = 3,
    VideoStream = 4,
    InvalidVideoDimensions = 5,
    NoVideoFrames = 6,
    SystemClosed = 7,
    DeviceDisconnected = 8,
    Timeout = 9,
    ExistingSession = 10,
    ChildProcessExited = 11,
    Unknown = 100,
}

public enum CaptureFailureStage : int
{
    None = 0,
    UsbPreflight = 1,
    UsbActivation = 2,
    DeviceReenumeration = 3,
    InterfaceOpen = 4,
    QuickTimeHandshake = 5,
    VideoStream = 6,
    Decoder = 7,
    SessionTeardown = 8,
    DeviceDiscovery = 9,
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
public struct DeviceInfo
{
    public uint StructSize;
    public uint ApiVersion;
    public uint DeviceId;
    public uint MuxPort;
    public ConnectionState State;
    public int UsbConnected;
    public int PairRecordPresent;
    public int LockdownAccessible;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
    public string Udid;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
    public string Name;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
    public string ProductType;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
    public string OsVersion;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
    public string ConnectionType;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 384)]
    public string Status;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
public struct EnvironmentInfo
{
    public uint StructSize;
    public uint ApiVersion;
    public int AppleMobileDeviceServiceInstalled;
    public int AppleMobileDeviceServiceRunning;
    public int StandardUsbmuxAvailable;
    public int CaptureUsbmuxAvailable;
    public uint PhysicalAppleUsbDevices;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 512)]
    public string Diagnostic;
    public int LibusbRuntimeAvailable;
    public int UsbdkBackendAvailable;
    public uint LibusbAppleDevices;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
    public string LibusbVersion;
    public int UsbdkBackendKnown;
    public int LibusbAppleDevicesKnown;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
public struct CaptureStatus
{
    public uint StructSize;
    public uint ApiVersion;
    public CaptureState State;
    public uint Width;
    public uint Height;
    public double Fps;
    public double LatencyMs;
    public ulong VideoFrames;
    public ulong AudioPackets;
    public uint AudioSampleRate;
    public uint AudioChannels;
    public CaptureFailureKind FailureKind;
    public CaptureFailureStage FailureStage;
    public int ErrorCode;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 384)]
    public string Message;
}

[StructLayout(LayoutKind.Sequential)]
public struct CaptureOptions
{
    public uint StructSize;
    public uint ApiVersion;
    public uint RequestedWidth;
    public uint RequestedHeight;
    public uint TargetFps;
    public int PlayAudio;
    public float AudioVolume;
    [MarshalAs(UnmanagedType.ByValArray, SizeConst = 5)]
    public uint[] Reserved;
}

internal static class NativeCore
{
    private const string Library = "iPhoneMirror.Core.dll";
    private const uint ApiVersion = 18;

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int im_initialize();

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern void im_shutdown();

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint im_api_version();

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    public static extern int im_refresh_devices_ex(
        [Out] DeviceInfo[]? devices,
        ref uint count,
        int refreshMetadata);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    public static extern int im_get_environment(ref EnvironmentInfo environment);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    public static extern int im_usb_viewer_session_create(
        string udid,
        ref CaptureOptions options,
        out ulong handle);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int im_session_attach_preview(ulong handle, nint hwnd);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern void im_session_detach_preview(ulong handle, nint hwnd);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_session_get_status(ulong handle, ref CaptureStatus status);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int im_session_preview_has_presented_video(ulong handle, nint hwnd);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int im_session_set_preview_max_fps(ulong handle, nint hwnd, uint fps);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int im_session_stop(ulong handle);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern void im_session_destroy(ulong handle);

    // const wchar_t* — bộ nhớ do core sở hữu, không được giải phóng.
    // Trả về IntPtr rồi tự đọc bằng PtrToStringUni để null-safe.
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint im_last_error();

    /// <summary>
    /// Chi tiết lỗi native gần nhất (im_last_error). PHẢI đọc ngay sau call
    /// thất bại, trước bất kỳ native call nào khác — call sau có thể ghi đè.
    /// Trả chuỗi rỗng nếu core không có chi tiết.
    /// </summary>
    public static string LastError()
    {
        try
        {
            var ptr = im_last_error();
            return ptr == 0
                ? string.Empty
                : CoreText.Translate(Marshal.PtrToStringUni(ptr)?.Trim());
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// Dựng exception tiếng Việt kèm mã + chi tiết im_last_error().
    /// Đọc chi tiết ngay tại đây nên caller phải gọi ngay sau call lỗi,
    /// trước mọi native call khác (kể cả im_session_destroy dọn dẹp).
    /// </summary>
    public static InvalidOperationException Error(string message, int code)
    {
        var detail = LastError();
        var text = $"{message} (mã {code}).";
        if (!string.IsNullOrWhiteSpace(detail))
            text += $"\nChi tiết: {detail}";
        return new InvalidOperationException(text);
    }

    public static EnvironmentInfo ReadEnvironment()
    {
        var env = new EnvironmentInfo
        {
            StructSize = (uint)Marshal.SizeOf<EnvironmentInfo>(),
            ApiVersion = ApiVersion,
            Diagnostic = string.Empty,
            LibusbVersion = string.Empty,
        };
        int res = im_get_environment(ref env);
        if (res != 0)
        {
            throw Error("Không đọc được trạng thái USB", res);
        }
        env.Diagnostic = CoreText.Translate(env.Diagnostic);
        return env;
    }

    public static DeviceInfo[] EnumerateDevices()
    {
        uint count = 0;
        int res = im_refresh_devices_ex(null, ref count, 1);
        if (res != 0)
        {
            throw Error("Không dò được iPhone qua USB", res);
        }
        if (count == 0)
        {
            return Array.Empty<DeviceInfo>();
        }

        var devices = new DeviceInfo[count];
        res = im_refresh_devices_ex(devices, ref count, 1);
        if (res != 0)
        {
            throw Error("Không đọc được danh sách iPhone", res);
        }

        if (count < devices.Length)
        {
            Array.Resize(ref devices, (int)count);
        }
        for (var i = 0; i < devices.Length; i++)
            devices[i].Status = CoreText.Translate(devices[i].Status);
        return devices;
    }

    public static CaptureStatus ReadStatus(ulong handle)
    {
        // The caller must supply the size before the native function fills the struct.
        var status = new CaptureStatus { StructSize = (uint)Marshal.SizeOf<CaptureStatus>() };
        var result = im_session_get_status(handle, ref status);
        if (result != 0)
            throw Error("Không đọc được trạng thái phiên chiếu", result);
        status.Message = CoreText.Translate(status.Message);
        return status;
    }

    public static CaptureOptions CreateUsbCaptureOptions()
    {
        return new CaptureOptions
        {
            StructSize = (uint)Marshal.SizeOf<CaptureOptions>(),
            ApiVersion = ApiVersion,
            TargetFps = 60,
            PlayAudio = 1,
            AudioVolume = 1.0f,
            Reserved = new uint[5]
        };
    }
}
