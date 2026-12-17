namespace GumballZ.IPhoneFF.Native;

/// <summary>
/// Dịch các chuỗi chẩn đoán tiếng Trung đã biết từ core (DeviceManager.cpp
/// diagnostic/status + CoreApi.cpp last_error trên đường USB viewer) sang
/// tiếng Việt ở phía app, để log/UI không lọt tiếng Trung. Chuỗi lạ giữ
/// nguyên văn để còn chẩn đoán được. Thay theo đoạn (fragment) vì diagnostic
/// của core được ghép từ câu gốc + hậu tố libusb/UsbDk.
/// </summary>
internal static class CoreText
{
    // Xếp đoạn dài trước để không bị đoạn ngắn ăn mất một phần.
    private static readonly (string Source, string Target)[] Map =
    [
        // --- DeviceManager.cpp: diagnostic môi trường USB ---
        ("Apple 配对通道与 libusb0 直接采集后端已就绪。",
            "Kênh ghép nối Apple và backend thu hình trực tiếp libusb0 đã sẵn sàng."),
        ("未检测到 Apple Mobile Device Support。请安装 Apple Devices 或 iTunes 驱动；有线采集还需要兼容的 USB 过滤驱动。",
            "Chưa thấy Apple Mobile Device Support. Hãy cài Apple Devices hoặc driver iTunes; chiếu qua cáp còn cần bộ lọc USB tương thích."),
        ("Apple Devices 已安装，但后台 USB 服务尚未运行。连接并解锁 iPhone 后应自动启动；若未启动请打开 Apple Devices 修复。",
            "Apple Devices đã cài nhưng dịch vụ USB chạy nền chưa chạy. Cắm cáp và mở khóa iPhone thì dịch vụ sẽ tự khởi động; nếu không, mở Apple Devices để sửa."),
        ("Apple 配对通道和 libusb 设备枚举可用；开始投屏时将验证隐藏配置访问权限。",
            "Kênh ghép nối Apple và liệt kê thiết bị libusb dùng được; quyền truy cập cấu hình ẩn sẽ được kiểm tra khi bắt đầu chiếu."),
        ("Apple 配对通道可用；连接 iPhone 后将检测直接 QuickTime USB 后端。",
            "Kênh ghép nối Apple dùng được; cắm iPhone vào sẽ kiểm tra backend QuickTime USB trực tiếp."),
        ("Windows 采集 usbmuxd 已就绪。",
            "usbmuxd thu hình trên Windows đã sẵn sàng."),
        ("Apple USB 服务存在，但 usbmux 端口不可用。",
            "Dịch vụ USB của Apple có mặt nhưng cổng usbmux không dùng được."),
        ("，UsbDk 后端尚未探测（开始投屏时才会访问 USB 后端）。",
            ", backend UsbDk chưa dò (chỉ truy cập backend USB khi bắt đầu chiếu)."),
        ("，UsbDk 后端不可用。", ", backend UsbDk không dùng được."),
        ("，UsbDk 后端可用。", ", backend UsbDk dùng được."),
        (" libusb 用户态运行库不可用。", " Thư viện libusb phía người dùng không dùng được."),
        (" libusb0 运行库文件存在；设备枚举将在开始投屏时进行。",
            " File thư viện libusb0 có mặt; việc liệt kê thiết bị sẽ diễn ra khi bắt đầu chiếu."),
        (" 已加载", " đã tải"),

        // --- DeviceManager.cpp: trạng thái thiết bị ---
        ("设备已连接，但 Lockdown 拒绝访问：", "Thiết bị đã kết nối nhưng Lockdown từ chối truy cập: "),
        ("等待在 iPhone 上信任此电脑", "Đang chờ bấm Tin cậy máy tính này trên iPhone"),
        ("已连接并已配对", "Đã kết nối và đã ghép nối"),
        ("已连接；设备信息可读，配对记录未确认",
            "Đã kết nối; đọc được thông tin thiết bị, bản ghi ghép nối chưa xác nhận"),
        ("已配对；请解锁 iPhone 后重试", "Đã ghép nối; hãy mở khóa iPhone rồi thử lại"),
        ("已配对，正在验证设备会话", "Đã ghép nối, đang xác minh phiên thiết bị"),
        ("USB 已连接", "USB đã kết nối"),

        // --- CoreApi.cpp: last_error trên đường USB viewer ---
        ("Apple USB 配置正在切换；本次设备刷新已跳过",
            "Cấu hình USB của Apple đang chuyển; lượt dò thiết bị này đã bỏ qua"),
        ("USB 后端无法打开所选 iPhone：", "Backend USB không mở được iPhone đã chọn: "),
        ("投屏停止时 USB 资源恢复失败", "Khôi phục tài nguyên USB khi dừng chiếu thất bại"),
        ("D3D11 预览初始化失败：", "Khởi tạo xem trước D3D11 thất bại: "),
        ("核心已在预览初始化期间关闭", "Core đã đóng trong lúc khởi tạo xem trước"),
        ("当前没有已连接的预览窗口", "Hiện không có cửa sổ xem trước nào đang kết nối"),
        ("NV12/P010 缩放视频帧布局无效", "Bố cục khung hình video NV12/P010 khi co giãn không hợp lệ"),
        ("NV12/P010 视频帧布局无效", "Bố cục khung hình video NV12/P010 không hợp lệ"),
        ("正在等待首个解码视频帧", "Đang chờ khung hình video đầu tiên được giải mã"),
        ("EnvironmentInfo 结构版本不匹配", "Phiên bản cấu trúc EnvironmentInfo không khớp"),
        ("CaptureStatus 结构版本不匹配", "Phiên bản cấu trúc CaptureStatus không khớp"),
        ("VideoFrameInfo 结构版本不匹配", "Phiên bản cấu trúc VideoFrameInfo không khớp"),
        ("初始化核心时发生未知错误", "Lỗi không rõ khi khởi tạo core"),
        ("刷新 Apple 设备时发生异常", "Ngoại lệ khi dò lại thiết bị Apple"),
        ("读取驱动环境时发生异常", "Ngoại lệ khi đọc trạng thái driver"),
        ("本地渲染尺寸或帧率参数无效", "Tham số kích thước hiển thị cục bộ hoặc FPS không hợp lệ"),
        ("音量必须位于 0.0 到 1.0 之间", "Âm lượng phải nằm trong khoảng 0.0 đến 1.0"),
        ("CaptureOptions 参数无效", "Tham số CaptureOptions không hợp lệ"),
        ("视频时间戳指针无效", "Con trỏ dấu thời gian video không hợp lệ"),
        ("缩放视频帧参数无效", "Tham số co giãn khung hình video không hợp lệ"),
        ("缩放视频帧尺寸过大", "Kích thước khung hình video khi co giãn quá lớn"),
        ("预览窗口句柄无效", "Handle cửa sổ xem trước không hợp lệ"),
        ("预览圆角参数无效", "Tham số bo góc xem trước không hợp lệ"),
        ("当前没有投屏会话", "Hiện không có phiên chiếu nào"),
        ("设备列表缓冲区不足", "Bộ đệm danh sách thiết bị không đủ"),
        ("视频帧尺寸过大", "Kích thước khung hình video quá lớn"),
        ("初始化 Winsock 失败", "Khởi tạo Winsock thất bại"),
        ("count 不能为空", "count không được để trống"),
        ("核心尚未初始化", "Core chưa được khởi tạo"),
        ("必须选择 iPhone", "Phải chọn iPhone"),
        ("等待设备", "Đang chờ thiết bị"),
        ("未知错误", "Lỗi không rõ"),
    ];

    public static string Translate(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var result = text;
        foreach (var (source, target) in Map)
            result = result.Replace(source, target, StringComparison.Ordinal);
        return result;
    }
}
