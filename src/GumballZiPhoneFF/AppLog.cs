using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace GumballZ.IPhoneFF;

/// <summary>
/// Log chẩn đoán của app: %AppData%\GumballZ-iPhone-FF\logs\app-YYYYMMDD.log
/// Ghi sự kiện chính + mã lỗi/chi tiết native để user gửi file khi lỗi.
/// Không bao giờ ghi UDID/serial đầy đủ (che còn 4 ký tự cuối) và không
/// bao giờ ném exception ra ngoài — log hỏng không được làm hỏng app.
/// </summary>
internal static partial class AppLog
{
    private static readonly object Gate = new();
    private static bool _pruned;

    public static string LogDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GumballZ-iPhone-FF", "logs");

    public static string CurrentLogPath => Path.Combine(
        LogDirectory, $"app-{DateTime.Now:yyyyMMdd}.log");

    /// <summary>Che định danh thiết bị: chỉ giữ 4 ký tự cuối.</summary>
    public static string MaskId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return "(không có id)";
        var trimmed = id.Trim();
        return trimmed.Length <= 4 ? "****" : "****" + trimmed[^4..];
    }

    public static void Write(string eventName, string? detail = null)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(LogDirectory);
                if (!_pruned)
                {
                    _pruned = true;
                    PruneOldLogs();
                }
                var line = new StringBuilder()
                    .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"))
                    .Append(" [").Append(eventName).Append(']');
                if (!string.IsNullOrWhiteSpace(detail))
                    line.Append(' ').Append(Sanitize(detail.Trim()));
                line.AppendLine();
                File.AppendAllText(CurrentLogPath, line.ToString(), Encoding.UTF8);
            }
        }
        catch
        {
            // Log là phụ trợ chẩn đoán; lỗi ghi log không được chặn app.
        }
    }

    /// <summary>Mở thư mục log trong Explorer để user lấy file gửi đi.</summary>
    public static void OpenLogFolder()
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            Process.Start(new ProcessStartInfo(LogDirectory) { UseShellExecute = true });
        }
        catch
        {
            // Không mở được Explorer thì thôi; đường dẫn đã ghi trong log/UI.
        }
    }

    private static void PruneOldLogs()
    {
        try
        {
            var cutoff = DateTime.Now.AddDays(-14);
            foreach (var file in Directory.EnumerateFiles(LogDirectory, "app-*.log"))
            {
                if (File.GetLastWriteTime(file) < cutoff)
                    File.Delete(file);
            }
        }
        catch
        {
            // Dọn log cũ thất bại không sao.
        }
    }

    // Che mọi chuỗi trông như UDID/serial dài lọt vào chi tiết lỗi hoặc
    // output của bridge: dạng 00008101-001A2B3C4D5E6F70 và hex 40 ký tự.
    [GeneratedRegex(@"\b[0-9A-Fa-f]{8}-[0-9A-Fa-f]{16}\b|\b[0-9A-Fa-f]{40}\b")]
    private static partial Regex UdidPattern();

    private static string Sanitize(string text) =>
        UdidPattern().Replace(text, match => MaskId(match.Value));
}
