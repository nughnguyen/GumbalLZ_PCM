using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace GumballZ.IPhoneFF.Touch;

/// <summary>Một điểm chạm gửi cho bridge. Tọa độ đã ở hệ của bridge (0..1).</summary>
public readonly record struct BridgeTouchPoint(int PointerId, string Action, double X, double Y);

public interface ITouchSink
{
    void Send(IReadOnlyList<BridgeTouchPoint> points);
}

/// <summary>
/// Cầu nối gọn tới tiến trình bridge Python (tools/usb_touch_bridge.py của
/// repo gốc, đóng gói PyInstaller thành tools/iUsbBridge/iUsbBridge.exe).
///
/// Protocol (docs/USB_TOUCH_BRIDGE_USAGE.md):
/// - stdin: khung 4 byte little-endian độ dài + JSON UTF-8,
///   schema "iphoneMirror.touch.v2", kind "touch_batch".
/// - stdout: mỗi dòng một JSON event; chỉ gửi chạm sau event
///   {"event":"ready","protocol":2,"gateOpen":true}.
/// </summary>
public sealed class TouchBridgeClient : ITouchSink, IDisposable
{
    private readonly object _writeLock = new();
    private Process? _process;
    private long _seq;

    public bool IsReady { get; private set; }
    public bool IsRunning => _process is { HasExited: false };

    /// <summary>Thông điệp trạng thái tiếng Việt để hiện lên UI.</summary>
    public event Action<string>? StatusChanged;
    public event Action<bool>? ReadyChanged;

    public static string? FindBridgeExe()
    {
        var fromEnv = Environment.GetEnvironmentVariable("GUMBALLZ_BRIDGE_EXE");
        var candidates = new[]
        {
            fromEnv,
            Path.Combine(AppContext.BaseDirectory, "tools", "iUsbBridge", "iUsbBridge.exe"),
            Path.Combine(AppContext.BaseDirectory, "iUsbBridge", "iUsbBridge.exe"),
            Path.Combine(AppContext.BaseDirectory, "iUsbBridge.exe"),
        };
        return candidates.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p));
    }

    public void Start(string? udid)
    {
        Stop();
        var exe = FindBridgeExe();
        if (exe is null)
        {
            StatusChanged?.Invoke(
                "Không thấy tools\\iUsbBridge\\iUsbBridge.exe cạnh app — chưa gửi chạm được. " +
                "Hãy dùng bản build đầy đủ (có thư mục tools).");
            return;
        }

        var args = "--usb --rate-hz 120";
        if (!string.IsNullOrWhiteSpace(udid)) args += $" --udid \"{udid}\"";
        var startInfo = new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
        };
        _process = Process.Start(startInfo)
                   ?? throw new InvalidOperationException("Không khởi động được bridge chạm.");
        IsReady = false;
        StatusChanged?.Invoke(
            "Đang kết nối chạm qua USB… Lần đầu có thể mất vài phút để chuẩn bị DDI " +
            "(cần mạng, iPhone mở khóa và đã bật Developer Mode).");
        _ = Task.Run(ReadStdoutAsync);
        _ = Task.Run(ReadStderrAsync);
    }

    private async Task ReadStdoutAsync()
    {
        var process = _process;
        if (process is null) return;
        try
        {
            while (await process.StandardOutput.ReadLineAsync() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                string? evt = null, code = null, message = null;
                var gateOpen = false;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    evt = GetString(root, "event");
                    code = GetString(root, "code");
                    message = GetString(root, "message");
                    gateOpen = root.TryGetProperty("gateOpen", out var gate)
                               && gate.ValueKind == JsonValueKind.True;
                }
                catch (JsonException)
                {
                    continue;
                }

                switch (evt)
                {
                    case "ready" when gateOpen:
                        IsReady = true;
                        ReadyChanged?.Invoke(true);
                        StatusChanged?.Invoke(
                            "Chạm đã sẵn sàng. Bấm F8 để khóa chuột + bật keymap, Esc để nhả.");
                        break;
                    case "user_action_required":
                        StatusChanged?.Invoke(
                            "Cần thao tác trên iPhone: " + DescribeCode(code, message));
                        break;
                    case "error":
                        IsReady = false;
                        ReadyChanged?.Invoke(false);
                        StatusChanged?.Invoke("Bridge chạm báo lỗi: " + DescribeCode(code, message));
                        break;
                    case "status":
                        StatusChanged?.Invoke(DescribeCode(code, message));
                        break;
                }
            }
        }
        catch
        {
            // Tiến trình đã đóng; phần dưới báo trạng thái cuối.
        }

        if (ReferenceEquals(_process, process))
        {
            var wasReady = IsReady;
            IsReady = false;
            ReadyChanged?.Invoke(false);
            StatusChanged?.Invoke(wasReady
                ? "Bridge chạm đã ngắt. Bấm \"Kết nối chạm\" để nối lại."
                : "Bridge chạm đã dừng trước khi sẵn sàng. Kiểm tra: cáp USB, mở khóa + Trust, " +
                  "Developer Mode, rồi bấm \"Kết nối chạm\" thử lại.");
        }
    }

    private async Task ReadStderrAsync()
    {
        var process = _process;
        if (process is null) return;
        try
        {
            while (await process.StandardError.ReadLineAsync() is { } line)
            {
                if (!string.IsNullOrWhiteSpace(line))
                    StatusChanged?.Invoke("Bridge: " + line.Trim());
            }
        }
        catch
        {
            // Bỏ qua khi tiến trình đóng.
        }
    }

    private static string? GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string DescribeCode(string? code, string? message) => code switch
    {
        "developer_mode_revealed" =>
            "mở Cài đặt > Quyền riêng tư & Bảo mật > Developer Mode trên iPhone, bật lên, " +
            "khởi động lại máy rồi bấm \"Kết nối chạm\" lại.",
        "connecting_device" => "Đang thiết lập phiên USB với iPhone…",
        "initializing_touch" => "Đang khởi tạo kênh chạm…",
        _ => message ?? code ?? "đang xử lý…",
    };

    public void Send(IReadOnlyList<BridgeTouchPoint> points)
    {
        var process = _process;
        if (!IsReady || process is null || process.HasExited || points.Count == 0) return;

        var payload = new
        {
            schema = "iphoneMirror.touch.v2",
            kind = "touch_batch",
            seq = Interlocked.Increment(ref _seq),
            timestampNs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L,
            points = points.Select(p => new
            {
                pointerId = p.PointerId,
                action = p.Action,
                normalizedX = Math.Clamp(p.X, 0.0, 1.0),
                normalizedY = Math.Clamp(p.Y, 0.0, 1.0),
            }).ToArray(),
        };
        var json = JsonSerializer.SerializeToUtf8Bytes(payload);
        lock (_writeLock)
        {
            try
            {
                var stream = process.StandardInput.BaseStream;
                Span<byte> header = stackalloc byte[4];
                BitConverter.TryWriteBytes(header, json.Length); // little-endian trên x64
                stream.Write(header);
                stream.Write(json);
                stream.Flush();
            }
            catch
            {
                IsReady = false;
                ReadyChanged?.Invoke(false);
            }
        }
    }

    public void Stop()
    {
        var process = _process;
        _process = null;
        IsReady = false;
        if (process is null) return;
        try
        {
            process.StandardInput.Close();
            if (!process.WaitForExit(2000))
                process.Kill(entireProcessTree: true);
        }
        catch
        {
            // Đã thoát rồi thì thôi.
        }
        finally
        {
            process.Dispose();
        }
    }

    public void Dispose() => Stop();
}
