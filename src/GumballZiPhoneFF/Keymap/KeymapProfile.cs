using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GumballZ.IPhoneFF.Keymap;

/// <summary>
/// Profile keymap Free Fire. Mọi tọa độ là chuẩn hóa 0..1 theo khung hình
/// NGANG như người chơi nhìn thấy (x sang phải, y xuống dưới). Việc đổi sang
/// hệ tọa độ của cảm ứng iPhone nằm ở <see cref="CoordinateTransform"/>.
/// </summary>
public sealed class KeymapProfile
{
    public string Name { get; set; } = "Free Fire mặc định (ngang)";

    /// <summary>
    /// Cách đổi tọa độ khung ngang -> tọa độ chạm gửi cho bridge:
    /// "none" (gửi thẳng), "landscapeTopRight" (đỉnh máy hướng sang phải),
    /// "landscapeTopLeft" (đỉnh máy hướng sang trái).
    /// Cảm ứng HID của iPhone làm việc theo khung dọc gốc nên khi chơi ngang
    /// thường phải xoay; nếu chạm bị lệch 90 độ, đổi lựa chọn này trong app.
    /// </summary>
    public string CoordinateTransform { get; set; } = "landscapeTopRight";

    /// <summary>Độ nhạy chuột: phần khung hình dịch chuyển trên mỗi pixel chuột.</summary>
    public double MouseSensitivity { get; set; } = 0.0018;

    public JoystickSettings Joystick { get; set; } = new();
    public CameraSettings Camera { get; set; } = new();
    public Dictionary<string, ButtonPosition> Buttons { get; set; } = DefaultButtons();

    public sealed class JoystickSettings
    {
        public double X { get; set; } = 0.13;
        public double Y { get; set; } = 0.72;
        public double RadiusX { get; set; } = 0.045;
        public double RadiusY { get; set; } = 0.097;
        /// <summary>Giữ Shift thì đẩy joystick xa hơn bấy nhiêu lần (chạy nhanh).</summary>
        public double SprintMultiplier { get; set; } = 1.55;
    }

    public sealed class CameraSettings
    {
        public double X { get; set; } = 0.55;
        public double Y { get; set; } = 0.45;
        public double MinX { get; set; } = 0.34;
        public double MaxX { get; set; } = 0.86;
        public double MinY { get; set; } = 0.14;
        public double MaxY { get; set; } = 0.82;
    }

    public sealed class ButtonPosition
    {
        public string Label { get; set; } = "";
        public double X { get; set; }
        public double Y { get; set; }
    }

    public static Dictionary<string, ButtonPosition> DefaultButtons() => new()
    {
        ["fire"] = new() { Label = "Bắn (click trái)", X = 0.82, Y = 0.62 },
        ["scope"] = new() { Label = "Ngắm (click phải)", X = 0.70, Y = 0.42 },
        ["jump"] = new() { Label = "Nhảy (Space)", X = 0.93, Y = 0.55 },
        ["crouch"] = new() { Label = "Ngồi (C)", X = 0.93, Y = 0.75 },
        ["prone"] = new() { Label = "Nằm (Z)", X = 0.85, Y = 0.84 },
        ["reload"] = new() { Label = "Nạp đạn (R)", X = 0.62, Y = 0.86 },
        ["interact"] = new() { Label = "Nhặt / tương tác (F)", X = 0.68, Y = 0.68 },
        ["weapon1"] = new() { Label = "Súng 1 (phím 1)", X = 0.44, Y = 0.88 },
        ["weapon2"] = new() { Label = "Súng 2 (phím 2)", X = 0.54, Y = 0.88 },
        ["grenade"] = new() { Label = "Lựu đạn (G)", X = 0.75, Y = 0.30 },
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    /// <summary>Thư mục profile của user: %AppData%\GumballZ-iPhone-FF\</summary>
    public static string UserProfilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GumballZ-iPhone-FF", "profile.json");

    public static KeymapProfile Load()
    {
        foreach (var path in new[]
                 {
                     UserProfilePath,
                     Path.Combine(AppContext.BaseDirectory, "profiles", "ff-default.json"),
                 })
        {
            try
            {
                if (!File.Exists(path)) continue;
                var profile = JsonSerializer.Deserialize<KeymapProfile>(
                    File.ReadAllText(path), JsonOptions);
                if (profile is not null)
                {
                    profile.FillMissingButtons();
                    return profile;
                }
            }
            catch
            {
                // Profile hỏng thì dùng mặc định, không chặn app mở.
            }
        }
        return new KeymapProfile();
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(UserProfilePath)!);
        File.WriteAllText(UserProfilePath, JsonSerializer.Serialize(this, JsonOptions));
    }

    private void FillMissingButtons()
    {
        foreach (var (key, value) in DefaultButtons())
            Buttons.TryAdd(key, value);
    }

    /// <summary>Đổi tọa độ khung ngang (người chơi nhìn) sang tọa độ gửi bridge.</summary>
    public (double X, double Y) Transform(double x, double y) => CoordinateTransform switch
    {
        // Đỉnh máy hướng phải: phải của khung nhìn = xuống của khung dọc,
        // xuống của khung nhìn = trái của khung dọc.
        "landscapeTopRight" => (1.0 - y, x),
        // Đỉnh máy hướng trái: ngược lại.
        "landscapeTopLeft" => (y, 1.0 - x),
        _ => (x, y),
    };
}
