using System.Diagnostics;
using System.IO;

namespace GumballZ.IPhoneFF.AirPlay;

/// <summary>
/// Receiver AirPlay qua UxPlay (FDH2/UxPlay, GPLv3) đóng gói bởi
/// leapbtw/uxplay-windows (GPLv3). Bản portable nằm ở thư mục con
/// "airplay" cạnh exe chính, được scripts/fetch-binaries.ps1 tải từ
/// GitHub release chính thức và kiểm SHA-256 lúc build; repo không
/// commit binary. Cửa sổ hình là cửa sổ riêng của uxplay-windows
/// (Qt6/GStreamer), không nhúng vào app: keymap chạy qua global hook
/// nên vẫn khóa chuột/chơi được khi cửa sổ đó đang focus/toàn màn hình.
/// </summary>
internal sealed class AirPlayReceiver : IDisposable
{
    public const string ServerName = "GumballZ iPhone FF";

    private Process? _process;

    public bool IsRunning => _process is { HasExited: false };

    public event Action<int>? Exited;

    public static string ReceiverDirectory =>
        Path.Combine(AppContext.BaseDirectory, "airplay");

    public static string ReceiverExePath =>
        Path.Combine(ReceiverDirectory, "uxplay-windows.exe");

    public void Start()
    {
        if (IsRunning) return;
        if (!File.Exists(ReceiverExePath))
            throw new InvalidOperationException(
                "Thiếu bộ nhận AirPlay (airplay/uxplay-windows.exe). " +
                "Tải lại bản đóng gói đầy đủ hoặc build lại để fetch-binaries tải UxPlay.");

        WriteArgumentsFile();

        var startInfo = new ProcessStartInfo
        {
            FileName = ReceiverExePath,
            WorkingDirectory = ReceiverDirectory,
            UseShellExecute = false,
            CreateNoWindow = false,
        };
        _process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Không khởi chạy được bộ nhận AirPlay (uxplay-windows.exe).");
        _process.EnableRaisingEvents = true;
        _process.Exited += (_, _) =>
        {
            var code = _process?.ExitCode ?? -1;
            AppLog.Write("airplay-exit", $"exit_code={code}");
            Exited?.Invoke(code);
        };
        AppLog.Write("airplay-start",
            $"pid={_process.Id} name=\"{ServerName}\" exe={ReceiverExePath}");
    }

    public void Stop()
    {
        var process = _process;
        _process = null;
        if (process is null) return;
        try
        {
            if (!process.HasExited)
            {
                // Đóng sạch trước (GUI Qt nhận WM_CLOSE), quá hạn thì kill
                // cả cây tiến trình để không sót receiver/mDNSResponder con.
                process.CloseMainWindow();
                if (!process.WaitForExit(3000))
                    process.Kill(entireProcessTree: true);
                process.WaitForExit(3000);
            }
            AppLog.Write("airplay-stop", $"exit_code={(process.HasExited ? process.ExitCode : -1)}");
        }
        catch (Exception error)
        {
            AppLog.Write("airplay-stop-error", error.Message);
        }
        finally
        {
            process.Dispose();
        }
    }

    public void Dispose() => Stop();

    /// <summary>
    /// uxplay-windows đọc tham số UxPlay từ arguments.txt cạnh exe hoặc
    /// %AppData%\leapbtw\uxplay-windows\arguments.txt. Ghi vào AppData để
    /// không cần quyền ghi thư mục cài; -n đặt tên hiện trên iPhone,
    /// -nh bỏ hậu tố @hostname cho tên gọn đúng một dòng hướng dẫn.
    /// </summary>
    private static void WriteArgumentsFile()
    {
        try
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "leapbtw", "uxplay-windows");
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "arguments.txt"),
                $"-n \"{ServerName}\" -nh" + Environment.NewLine);
        }
        catch (Exception error)
        {
            // Không ghi được thì receiver dùng tên mặc định của nó; app vẫn
            // chiếu được, chỉ là tên trên iPhone khác dòng hướng dẫn.
            AppLog.Write("airplay-arguments-error", error.Message);
        }
    }
}
