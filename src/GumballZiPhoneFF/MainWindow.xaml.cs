using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using GumballZ.IPhoneFF.AirPlay;
using GumballZ.IPhoneFF.Keymap;
using GumballZ.IPhoneFF.Native;
using GumballZ.IPhoneFF.Touch;
using DriverThemeService = IPhoneMirror.DriverInstaller.Services.DriverThemeService;
using DriverWindow = IPhoneMirror.DriverInstaller.MainWindow;
using DriverCleanupHost = IPhoneMirror.DriverInstaller.Services.DriverCleanupHost;
using OfflineDriverInstall = IPhoneMirror.DriverInstaller.Services.OfflineDriverInstall;
using DeviceCatalog = IPhoneMirror.DriverInstaller.Services.DeviceCatalog;

namespace GumballZ.IPhoneFF;

public partial class MainWindow : Window
{
    private sealed class Device(string id, string name) : INotifyPropertyChanged
    {
        private (uint Width, uint Height) _resolution;

        public string Id { get; } = id;
        public string DisplayName => _resolution.Width == 0 ? name : $"{name} ({_resolution.Width}x{_resolution.Height})";

        public event PropertyChangedEventHandler? PropertyChanged;

        public void SetResolution(uint width, uint height)
        {
            if (_resolution == (width, height)) return;
            _resolution = (width, height);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayName)));
        }
    }

    private readonly DispatcherTimer _timer;
    private readonly Mutex _viewerGate = new(false, @"Local\GumballZ.IPhoneFF.UsbViewer");
    private Task _operation = Task.CompletedTask;
    private ulong _session;
    private nint _previewWindow;
    private bool _initialized;
    private bool _ownsViewerGate;
    private bool _busy;
    private bool _closing;
    private bool _canClose;
    private bool _fullscreen;
    private bool _loggedFirstFrame;
    // Bridge chạm chờ phiên streaming/có frame đầu mới tự khởi động: claim
    // interface trong lúc core đang chuyển cấu hình USB sang QuickTime làm
    // thiết bị không transition được (lỗi -2102 trên máy thật 17/12).
    private string? _pendingBridgeDeviceId;
    // --- Chế độ AirPlay (UxPlay): cửa sổ hình riêng, keymap qua global hook ---
    private readonly AirPlayReceiver _airPlay = new();
    private readonly GlobalInputHook _globalHook = new();
    private bool _airPlayActive;
    private WindowState _previousWindowState;
    private DriverWindow? _driverWindow;

    // --- Keymap FF ---
    private const string DiscordUrl = ""; // Chưa có link Discord: nút tự ẩn.
    private readonly KeymapProfile _profile = KeymapProfile.Load();
    private readonly TouchBridgeClient _bridge = new();
    private readonly KeymapEngine _engine;
    private bool _mouseLocked;
    private bool _calibrating;
    private string? _draggingMarker;
    private uint _frameWidth;
    private uint _frameHeight;

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    public MainWindow()
    {
        AppLog.Write("app-start",
            $"GumballZ iPhone FF v{GetType().Assembly.GetName().Version} log={AppLog.CurrentLogPath} " +
            $"driver_log={IPhoneMirror.DriverInstaller.Services.DriverLogger.Path}");
        _engine = new KeymapEngine(_profile, _bridge);
        InitializeComponent();
        SensitivitySlider.Value = _profile.MouseSensitivity;
        TransformCombo.SelectedItem = TransformCombo.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(item => (string)item.Tag == _profile.CoordinateTransform)
            ?? TransformCombo.Items[0];
        if (!string.IsNullOrWhiteSpace(DiscordUrl)) DiscordButton.Visibility = Visibility.Visible;
        _bridge.StatusChanged += message =>
        {
            AppLog.Write("bridge", message);
            Dispatcher.Invoke(() => TouchStatus.Text = "Chạm: " + message);
        };
        _uiReady = true;
        _bridge.ReadyChanged += ready => Dispatcher.Invoke(() =>
        {
            KeymapButton.IsEnabled = ready;
            if (!ready) SetMouseLocked(false);
        });
        // Global hook cho AirPlay: F8/Esc + input chơi khi cửa sổ
        // uxplay-windows đang focus/toàn màn hình. Callback hook chạy trên
        // thread UI (cài hook từ UI thread) nên gọi thẳng engine được.
        _globalHook.ToggleLockRequested += () =>
        {
            if (_airPlayActive && _bridge.IsReady) SetMouseLocked(!_mouseLocked);
        };
        _globalHook.UnlockRequested += () => SetMouseLocked(false);
        _globalHook.KeyDown += (key, repeat) => _engine.KeyDown(key, repeat);
        _globalHook.KeyUp += key => _engine.KeyUp(key);
        _globalHook.MouseButtonDown += left => _engine.MouseButtonDown(left);
        _globalHook.MouseButtonUp += left => _engine.MouseButtonUp(left);
        _globalHook.MouseDelta += (dx, dy) => _engine.MouseDelta(dx, dy);
        _airPlay.Exited += code => Dispatcher.Invoke(() =>
        {
            if (!_airPlayActive || _closing) return;
            _airPlayActive = false;
            SetMouseLocked(false);
            _globalHook.Uninstall();
            ShowIdle("Bộ nhận AirPlay đã đóng",
                $"uxplay-windows thoát với mã {code}. Bấm Bắt đầu chiếu để mở lại, " +
                "hoặc xem log qua nút \"Mở log\".");
            UpdateButtons();
        });
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick += PollCapture;
        Loaded += (_, _) => Run(RefreshDevicesAsync);
        ShowIdle("Đang dò");
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => Run(RefreshDevicesAsync);

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (_session != 0 || _airPlayActive || _busy || _closing) return;
        if (_driverWindow is not null)
        {
            if (_driverWindow.WindowState == WindowState.Minimized)
                _driverWindow.WindowState = WindowState.Normal;
            _driverWindow.Activate();
            return;
        }

        DriverThemeService.InitializeForViewer();
        _driverWindow = new DriverWindow(previewOnly: false, offerOfflineInstall: true)
        { Owner = this, ShowInTaskbar = false };
        _driverWindow.Closed += (_, _) =>
        {
            _driverWindow = null;
            UpdateButtons();
        };
        _driverWindow.Show();
        UpdateButtons();
    }


    // --- Setup driver 5 bước theo trình tự app PCM gốc ---
    // B1 xoá driver/filter cũ -> B2 Tin cậy -> B3 cài Apple USB ->
    // B4 cài libusb -> B5 rút cáp 5s cắm lại + quét kiểm tra cuối.
    private bool _setupRunning;
    private TaskCompletionSource<bool>? _setupConfirm;

    private void Setup_Click(object sender, RoutedEventArgs e)
    {
        if (_session != 0 || _airPlayActive || _busy || _closing) return;
        SupportPanel.Visibility = Visibility.Collapsed;
        SetupPanel.Visibility = Visibility.Visible;
        if (!_setupRunning) ResetSetupSteps();
    }

    private void ResetSetupSteps()
    {
        Step1Status.Text = "Bước 1 · Xoá driver/filter cũ";
        Step2Status.Text = "Bước 2 · Bấm \u201cTin cậy\u201d trên iPhone";
        Step3Status.Text = "Bước 3 · Cài driver USB Apple";
        Step4Status.Text = "Bước 4 · Cài driver Libusb (bộ lọc USB)";
        Step5Status.Text = "Bước 5 · Rút cáp, đợi 5 giây, cắm lại + quét kiểm tra";
        SetupDetail.Text = "Cắm cáp, mở khóa iPhone rồi bấm Bắt đầu setup.";
        SetupStartButton.Visibility = Visibility.Visible;
        SetupNextButton.Visibility = Visibility.Collapsed;
    }

    private void SetStep(TextBlock step, string icon, string text)
    {
        step.Text = icon + " " + text;
        AppLog.Write("setup", step.Text);
    }

    private async Task<bool> WaitSetupConfirmAsync(string nextLabel)
    {
        SetupNextButton.Content = nextLabel;
        SetupNextButton.Visibility = Visibility.Visible;
        _setupConfirm = new TaskCompletionSource<bool>();
        var ok = await _setupConfirm.Task;
        SetupNextButton.Visibility = Visibility.Collapsed;
        return ok;
    }

    private void SetupNext_Click(object sender, RoutedEventArgs e) =>
        _setupConfirm?.TrySetResult(true);

    // Chạy trình xoá driver trong helper đóng gói riêng với quyền quản trị,
    // chờ xong mới trả về. Trả null khi thành công, ngược lại là lý do lỗi.
    private static async Task<string?> RunDriverCleanupAsync()
    {
        var helper = System.IO.Path.Combine(AppContext.BaseDirectory,
            "drivers", "iPhoneMirror.Driver.exe");
        if (!System.IO.File.Exists(helper))
            return "Thiếu file drivers\\iPhoneMirror.Driver.exe — tải lại bản đầy đủ.";
        try
        {
            var start = new ProcessStartInfo
            {
                FileName = helper,
                Arguments = DriverCleanupHost.Switch,
                UseShellExecute = true,
                Verb = "runas",
            };
            using var process = Process.Start(start);
            if (process is null) return "Windows không mở được trình xoá driver.";
            await process.WaitForExitAsync();
            AppLog.Write("setup", $"driver-cleanup exit={process.ExitCode}");
            return process.ExitCode == 0
                ? null
                : $"Trình xoá driver kết thúc với mã {process.ExitCode}. Xem log qua nút Mở log.";
        }
        catch (Exception error)
        {
            AppLog.Write("setup", "driver-cleanup failed " + error.Message);
            return error.Message;
        }
    }

    private void SetupClose_Click(object sender, RoutedEventArgs e)
    {
        _setupConfirm?.TrySetResult(false);
        SetupPanel.Visibility = Visibility.Collapsed;
    }

    private async void SetupStart_Click(object sender, RoutedEventArgs e)
    {
        if (_setupRunning) return;
        _setupRunning = true;
        SetupStartButton.Visibility = Visibility.Collapsed;
        try
        {
            // B1: xoá driver/filter cũ. Phải chạy qua helper đóng gói riêng
            // (drivers/iPhoneMirror.Driver.exe) vì cơ chế bảo vệ elevation
            // chỉ chấp nhận bản single-file đó; gọi thẳng từ app chính sẽ
            // fail "could not be protected before elevation" (log 18/12).
            while (true)
            {
                SetStep(Step1Status, "⏳", "Bước 1 · Đang xoá driver/filter cũ (chọn Yes khi Windows hỏi)…");
                var cleanupError = await RunDriverCleanupAsync();
                if (cleanupError is null) break;
                SetStep(Step1Status, "⚠️", "Bước 1 · Xoá driver chưa chạy được: " + cleanupError);
                SetupDetail.Text = "Bước xoá driver là bước quan trọng nhất khi máy có driver cũ chồng nhau. " +
                    "Bấm Thử lại, hoặc Đóng để dừng setup.";
                if (!await WaitSetupConfirmAsync("Thử lại bước 1")) return;
            }
            SetStep(Step1Status, "✅", "Bước 1 · Đã xoá driver/filter cũ");

            // B2: Tin cậy máy tính trên iPhone.
            SetStep(Step2Status, "⏳", "Bước 2 · Trên iPhone bấm \u201cTin cậy\u201d (Trust) và nhập mật mã nếu được hỏi…");
            SetupDetail.Text = "Nếu không hiện hộp Tin cậy: rút cáp, cắm lại, mở khóa màn hình.";
            if (!await WaitSetupConfirmAsync("Đã bấm Tin cậy, tiếp tục")) return;
            SetStep(Step2Status, "✅", "Bước 2 · Đã tin cậy máy tính");

            // B3 + B4: helper offline cài Apple USB rồi libusb filter,
            // báo stage Apple/Usb để hiện đúng bước đang chạy.
            SetStep(Step3Status, "⏳", "Bước 3 · Đang cài driver USB Apple…");
            var serial = (Devices.SelectedItem as Device)?.Id ?? string.Empty;
            var result = await OfflineDriverInstall.RunAsync(serial, message =>
                Dispatcher.Invoke(() =>
                {
                    if (!string.IsNullOrWhiteSpace(message.Detail))
                        SetupDetail.Text = message.Detail;
                    if (message.Stage == "Usb" || message.Stage == "ReDetection")
                    {
                        SetStep(Step3Status, "✅", "Bước 3 · Đã cài driver USB Apple");
                        SetStep(Step4Status, "⏳", "Bước 4 · Đang cài driver Libusb (bộ lọc USB)…");
                    }
                }));
            AppLog.Write("setup",
                $"offline-install stage={result.Stage} success={result.Success} detail={result.Detail}");
            if (result.Stage is "Result" or "Replug" && result.Success)
            {
                SetStep(Step3Status, "✅", "Bước 3 · Đã cài driver USB Apple");
                SetStep(Step4Status, "✅", "Bước 4 · Đã cài driver Libusb (bộ lọc USB)");
            }
            else
            {
                SetStep(Step4Status, "⚠️",
                    "Bước 4 · Cài driver chưa xong (" + result.Stage + "). " +
                    (result.Detail ?? "Xem log qua nút Mở log."));
                SetupDetail.Text = "Vẫn thử bước 5: rút/cắm lại rồi quét kiểm tra.";
            }

            // B5: rút cáp đợi 5s cắm lại, rồi quét kiểm tra lần cuối.
            SetStep(Step5Status, "⏳", "Bước 5 · Rút cáp ra, đợi 5 giây, cắm lại, mở khóa iPhone…");
            if (!await WaitSetupConfirmAsync("Đã cắm lại, quét kiểm tra")) return;
            SetupDetail.Text = "Đang quét kiểm tra driver lần cuối…";
            var scan = await Task.Run(() =>
            {
                var catalog = new DeviceCatalog();
                var devices = catalog.GetAppleDevices()
                    .Where(device => device.IsPresent).ToArray();
                var apple = catalog.InspectAppleSupport();
                var libUsb = catalog.InspectLibUsbStack();
                return (Devices: devices, Apple: apple, LibUsb: libUsb);
            });
            var phone = scan.Devices.FirstOrDefault();
            var summary =
                $"iPhone: {(phone is null ? "chưa thấy" : phone.DisplayName)} · " +
                $"Driver Apple: {(scan.Apple.UsbDriverInstalled ? "✓" : "✗")} · " +
                $"Bộ lọc Libusb: {(phone is { HasLibUsb0Filter: true } ? "✓" : "✗")} · " +
                $"Libusb stack: {(scan.LibUsb.FilesMatch ? "✓" : "✗")}";
            AppLog.Write("setup", "final-scan " + summary);
            var ready = phone is { IsHealthy: true, HasLibUsb0Filter: true } &&
                        scan.Apple.UsbDriverInstalled;
            SetStep(Step5Status, ready ? "✅" : "⚠️",
                "Bước 5 · Quét kiểm tra: " + summary);
            if (!scan.Apple.ServiceRunning)
            {
                // apple_service_running=0 là nghi phạm chính khiến ống gửi
                // QuickTime timeout: không có Apple Mobile Device Service
                // tự chuyển cấu hình chiếu như thiết kế gốc.
                AppLog.Write("setup", "apple-service-not-running");
                SetupDetail.Text = "⚠️ Apple Mobile Device Service chưa chạy — đây là nguyên nhân thường gặp " +
                    "khiến chiếu USB không lên hình. Cài iTunes bản classic từ Apple " +
                    "(support.apple.com/en-vn/106372), khởi động lại Windows, rồi chiếu lại. " +
                    "Vẫn có thể bấm Đóng và thử Bắt đầu chiếu trước.";
            }
            else
            {
                SetupDetail.Text = ready
                    ? "Xong! Bấm Đóng rồi Bắt đầu chiếu."
                    : "Chưa đủ điều kiện. Chạy lại setup một lượt nữa, hoặc mở nút bánh răng để xem chi tiết driver.";
            }
            SetupStartButton.Content = "Chạy lại setup";
            SetupStartButton.Visibility = Visibility.Visible;
            Run(RefreshDevicesAsync);
        }
        catch (Exception error)
        {
            AppLog.Write("setup", "failed " + error.Message);
            SetupDetail.Text = "Setup lỗi: " + error.Message +
                " — xem log qua nút Mở log, hoặc chạy lại setup.";
            SetupStartButton.Content = "Chạy lại setup";
            SetupStartButton.Visibility = Visibility.Visible;
        }
        finally
        {
            _setupRunning = false;
        }
    }

    private bool IsAirPlayMode =>
        ModeCombo.SelectedItem is ComboBoxItem { Tag: "airplay" };

    private void Mode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_uiReady) return;
        AppLog.Write("mode", IsAirPlayMode ? "airplay" : "usb");
        UpdateButtons();
    }

    private void Capture_Click(object sender, RoutedEventArgs e)
    {
        if (_airPlayActive)
        {
            Run(StopAirPlayAsync);
        }
        else if (_session != 0)
        {
            Run(DisconnectAsync);
        }
        else if (IsAirPlayMode)
        {
            Run(StartAirPlayAsync);
        }
        else if (Devices.SelectedItem is Device device)
        {
            Run(() => StartCaptureAsync(device));
        }
    }

    private async Task StartAirPlayAsync()
    {
        AppLog.Write("airplay-capture-start", "user requested");
        await Task.Run(_airPlay.Start);
        _airPlayActive = true;
        _globalHook.Install();
        ShowIdle("Đang chờ AirPlay",
            "Trên iPhone: mở Trung tâm điều khiển → Phản chiếu màn hình → " +
            $"chọn \"{AirPlayReceiver.ServerName}\". iPhone và PC phải cùng mạng Wi-Fi. " +
            "Hình hiện ở cửa sổ riêng của bộ nhận AirPlay; cắm cáp USB để dùng chạm/keymap. " +
            "Windows hỏi quyền mạng (Firewall) thì chọn Allow/Cho phép. " +
            "Lần đầu bộ nhận có thể xin quyền quản trị để cài dịch vụ Bonjour/mDNS.");
        // Chạm vẫn qua cáp USB: nối bridge ngay, không chờ hình AirPlay.
        var udid = (Devices.SelectedItem as Device)?.Id;
        AppLog.Write("bridge-start", $"airplay device={AppLog.MaskId(udid)}");
        _bridge.Start(udid);
        UpdateButtons();
    }

    private async Task StopAirPlayAsync()
    {
        AppLog.Write("airplay-capture-stop", "user requested");
        _airPlayActive = false;
        SetMouseLocked(false);
        _engine.ReleaseAll();
        _globalHook.Uninstall();
        _bridge.Stop();
        await Task.Run(_airPlay.Stop);
        ShowIdle("Đã ngắt AirPlay",
            "Bấm Bắt đầu chiếu để mở lại bộ nhận AirPlay, hoặc đổi chế độ chiếu sang USB QuickTime.");
        UpdateButtons();
    }

    private async Task DisconnectAsync()
    {
        AppLog.Write("capture-disconnect", "user requested");
        CancelPendingBridge("user-disconnect");
        SetMouseLocked(false);
        _engine.ReleaseAll();
        _bridge.Stop();
        ShowIdle("Đang ngắt chiếu", "App sẽ tự dò lại iPhone khi kết nối USB đã được dọn.");
        ResetViewerWindow();

        var result = await ReleaseSessionAsync();
        if (_closing) return;
        if (result != 0)
        {
            ShowIdle("Cần cắm lại iPhone",
                "Windows chưa xác nhận khôi phục USB. Rút và cắm lại iPhone, rồi bấm Làm mới.");
            return;
        }

        await RefreshDevicesAsync();
    }

    private void Run(Func<Task> action)
    {
        if (_busy || _closing) return;
        _operation = RunAsync(action);
    }

    private async Task RunAsync(Func<Task> action)
    {
        _busy = true;
        UpdateButtons();
        try
        {
            await action();
        }
        catch (Exception error)
        {
            AppLog.Write("error", error.Message);
            if (!_closing)
                ShowIdle("Có lỗi khi chiếu",
                    error.Message + "\nBấm \"Mở log\" ở thanh trạng thái dưới cùng để lấy file log gửi hỗ trợ.");
        }
        finally
        {
            _busy = false;
            UpdateButtons();
        }
    }

    private async Task RefreshDevicesAsync()
    {
        var selection = Devices.SelectedValue as string;
        if (!_ownsViewerGate) _ownsViewerGate = await WaitForViewerGateAsync();
        if (!_ownsViewerGate || _closing) return;

        ShowIdle("Đang dò");
        if (!_initialized)
        {
            var result = await Task.Run(NativeCore.im_initialize);
            if (result != 0)
                throw NativeCore.Error("Không khởi tạo được bộ chiếu USB", result);
            AppLog.Write("core-init", "im_initialize ok");
            _initialized = true;
        }

        var (environment, connected) = await Task.Run(() =>
            (NativeCore.ReadEnvironment(), NativeCore.EnumerateDevices()));
        var devices = connected
            .Where(device => device.UsbConnected != 0 && !string.IsNullOrWhiteSpace(device.Udid))
            .Select(device => new Device(device.Udid, string.IsNullOrWhiteSpace(device.Name) ? "iPhone" : device.Name))
            .ToArray();
        AppLog.Write("devices",
            $"found={devices.Length} ids=[{string.Join(", ", devices.Select(d => AppLog.MaskId(d.Id)))}] " +
            $"physical_usb={environment.PhysicalAppleUsbDevices} libusb_devices={environment.LibusbAppleDevices} " +
            $"apple_service_running={environment.AppleMobileDeviceServiceRunning} diag={environment.Diagnostic}");
        Devices.ItemsSource = devices;
        Devices.SelectedItem = devices.FirstOrDefault(device => device.Id == selection) ?? devices.FirstOrDefault();

        if (devices.Length > 0)
        {
            ShowIdle("Sẵn sàng");
        }
        else if (environment.PhysicalAppleUsbDevices != 0 && environment.AppleMobileDeviceServiceRunning == 0)
        {
            ShowIdle("Thiếu Apple Mobile Device Service",
                "Windows đã nhận iPhone. Bấm nút bánh răng để kiểm tra hỗ trợ USB, rồi bấm Làm mới.");
        }
        else
        {
            ShowIdle("Chưa tìm thấy iPhone");
        }
    }

    private async Task<bool> WaitForViewerGateAsync()
    {
        // Acquire and release on the WPF dispatcher, even while the window
        // is hidden during teardown. A new window cannot start USB early.
        while (!_closing)
        {
            try
            {
                if (_viewerGate.WaitOne(0)) return true;
            }
            catch (AbandonedMutexException)
            {
                return true;
            }

            ShowIdle("Đang chờ phiên trước",
                "Cửa sổ sẽ dò iPhone khi phiên chiếu trước đã đóng.");
            await Task.Delay(200);
        }
        return false;
    }

    private async Task StartCaptureAsync(Device device)
    {
        AppLog.Write("capture-start", $"device={AppLog.MaskId(device.Id)} name={device.DisplayName}");
        _loggedFirstFrame = false;
        EmptyState.Visibility = Visibility.Collapsed;
        Preview.Visibility = Visibility.Visible;
        var preview = Preview.Handle;
        if (preview == 0)
            throw new InvalidOperationException("Không mở được vùng hiển thị.");

        try { _session = await Task.Run(() => CreateSession(device.Id, preview)); }
        catch
        {
            await ReleaseSessionAsync();
            throw;
        }
        _previewWindow = preview;
        AppLog.Write("capture-session", $"session={_session} device={AppLog.MaskId(device.Id)}");
        if (!_closing) _timer.Start();
        _pendingBridgeDeviceId = device.Id;
        AppLog.Write("bridge-auto-start",
            $"deferred device={AppLog.MaskId(device.Id)} reason=waiting-streaming-or-first-frame");
        TouchStatus.Text = "Chạm: sẽ tự kết nối khi hình chiếu lên. " +
                           "Muốn kết nối ngay thì bấm \"Kết nối chạm\".";
    }

    private void CancelPendingBridge(string reason)
    {
        if (_pendingBridgeDeviceId is null) return;
        AppLog.Write("bridge-auto-start",
            $"deferred-cancelled device={AppLog.MaskId(_pendingBridgeDeviceId)} reason={reason}");
        _pendingBridgeDeviceId = null;
    }

    private static ulong CreateSession(string id, nint preview)
    {
        var options = NativeCore.CreateUsbCaptureOptions();
        var result = NativeCore.im_usb_viewer_session_create(id, ref options, out var session);
        if (result != 0)
            // Đọc im_last_error NGAY trong Error(), trước mọi native call khác.
            throw NativeCore.Error(
                "Không mở được phiên USB. Kiểm tra cáp, mở khóa iPhone và bấm nút bánh răng để kiểm tra driver",
                result);
        if (session == 0)
            throw new InvalidOperationException("Không mở được phiên USB (core không trả về phiên).");

        try
        {
            result = NativeCore.im_session_attach_preview(session, preview);
            if (result != 0)
                throw NativeCore.Error("Không gắn được vùng xem D3D11", result);
            result = NativeCore.im_session_set_preview_max_fps(session, preview, 0);
            if (result != 0)
                throw NativeCore.Error("Không đặt được chế độ hiển thị D3D11", result);
            return session;
        }
        catch
        {
            NativeCore.im_session_destroy(session);
            throw;
        }
    }

    private void PollCapture(object? sender, EventArgs e)
    {
        if (_session == 0 || _busy || _closing) return;
        try
        {
            var capture = NativeCore.ReadStatus(_session);
            if (capture.FailureKind == CaptureFailureKind.DeviceDisconnected)
            {
                Run(() => RecoverAsync("Đã ngắt kết nối",
                    "Cắm lại iPhone, bấm Làm mới rồi Bắt đầu.", disconnected: true));
                return;
            }

            if (capture.State is CaptureState.Error or CaptureState.Stopped)
            {
                var instructions = capture.FailureKind switch
                {
                    CaptureFailureKind.Driver or CaptureFailureKind.UsbConnection =>
                        "Kiểm tra cáp và bấm nút bánh răng để kiểm tra trạng thái USB.",
                    CaptureFailureKind.NoVideoFrames or CaptureFailureKind.Timeout =>
                        "Mở khóa iPhone rồi bấm Bắt đầu để thử lại.",
                    _ => "Bấm Bắt đầu để thử lại."
                };
                var detail = $"kind={capture.FailureKind} stage={capture.FailureStage} " +
                             $"code={capture.ErrorCode} message={capture.Message}";
                AppLog.Write("capture-ended", detail);
                if (!string.IsNullOrWhiteSpace(capture.Message))
                    instructions += $"\nChi tiết: {capture.Message.Trim()}";
                instructions += $"\nMã chẩn đoán: {capture.ErrorCode} ({capture.FailureKind}/{capture.FailureStage}).";
                Run(() => RecoverAsync("Phiên chiếu đã kết thúc", instructions));
                return;
            }

            var presented = NativeCore.im_session_preview_has_presented_video(_session, _previewWindow);
            if (presented < 0)
            {
                var detail = NativeCore.LastError();
                AppLog.Write("preview-lost", $"code={presented} detail={detail}");
                var text = $"Bấm Bắt đầu để mở phiên mới (mã {presented}).";
                if (!string.IsNullOrWhiteSpace(detail)) text += $"\nChi tiết: {detail}";
                Run(() => RecoverAsync("Đã mất vùng hiển thị", text));
                return;
            }

            // Mốc an toàn cho bridge: core đã Streaming (chuyển cấu hình USB
            // xong) hoặc đã có frame hình đầu tiên lên preview.
            if (_pendingBridgeDeviceId is not null &&
                (capture.State == CaptureState.Streaming || presented == 1))
            {
                var bridgeDeviceId = _pendingBridgeDeviceId;
                _pendingBridgeDeviceId = null;
                AppLog.Write("bridge-auto-start",
                    $"started-after-streaming device={AppLog.MaskId(bridgeDeviceId)} " +
                    $"state={capture.State} presented={presented} frames={capture.VideoFrames}");
                _bridge.Start(bridgeDeviceId);
            }

            if (presented == 1 && capture.Width != 0 && capture.Height != 0)
            {
                _frameWidth = capture.Width;
                _frameHeight = capture.Height;
                if (Devices.SelectedItem is Device device) device.SetResolution(capture.Width, capture.Height);
                Metrics.Text = $"FPS {capture.Fps:F0}";
                if (!_loggedFirstFrame)
                {
                    _loggedFirstFrame = true;
                    AppLog.Write("capture-streaming",
                        $"{capture.Width}x{capture.Height} fps={capture.Fps:F1} frames={capture.VideoFrames}");
                }
            }
        }
        catch (Exception error)
        {
            Run(() => RecoverAsync("Lỗi phiên chiếu", error.Message));
        }
    }

    private async Task RecoverAsync(string title, string detail, bool disconnected = false)
    {
        AppLog.Write("capture-recover", $"{title}: {detail}");
        CancelPendingBridge("session-ended-before-streaming");
        SetMouseLocked(false);
        _engine.ReleaseAll();
        _bridge.Stop();
        ShowIdle(title, detail);
        if (disconnected) ResetViewerWindow();
        else if (_fullscreen) ToggleFullscreen();
        await ReleaseSessionAsync();
    }

    private void ResetViewerWindow()
    {
        if (_fullscreen) ToggleFullscreen();
        if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
        Devices.ItemsSource = null;
    }

    private async Task<int> ReleaseSessionAsync()
    {
        _timer.Stop();
        var session = _session;
        var preview = _previewWindow;
        _session = 0;
        _previewWindow = 0;
        UpdateButtons();
        if (session == 0) return 0;
        return await Task.Run(() =>
        {
            try
            {
                NativeCore.im_session_detach_preview(session, preview);
                var stopResult = NativeCore.im_session_stop(session);
                if (stopResult != 0)
                    // Đọc chi tiết trước im_session_destroy ở finally.
                    AppLog.Write("session-stop-error",
                        $"code={stopResult} detail={NativeCore.LastError()}");
                else
                    AppLog.Write("session-stop", $"session={session} ok");
                return stopResult;
            }
            finally
            {
                NativeCore.im_session_destroy(session);
            }
        });
    }

    private void Device_SelectionChanged(object sender, RoutedEventArgs e) => UpdateButtons();

    private void UpdateButtons()
    {
        var ready = !_busy && !_closing;
        var capturing = _session != 0 || _airPlayActive;
        CaptureButton.Content = capturing ? "Ngắt chiếu" : "Bắt đầu chiếu";
        CaptureButton.IsEnabled = ready && _driverWindow is null &&
            (capturing || IsAirPlayMode || Devices.SelectedItem is Device);
        RefreshButton.IsEnabled = Devices.IsEnabled = ready && !capturing;
        ModeCombo.IsEnabled = ready && !capturing;
        SettingsButton.IsEnabled = ready && !capturing;
    }

    private void ShowIdle(string title, string? detail = null)
    {
        Preview.Visibility = Visibility.Hidden;
        EmptyState.Visibility = Visibility.Visible;
        EmptyTitle.Text = title;
        EmptyDetail.Text = detail ?? string.Empty;
        EmptyDetail.Visibility = detail is null ? Visibility.Collapsed : Visibility.Visible;
        if (Devices.SelectedItem is Device device) device.SetResolution(0, 0);
        Metrics.Text = string.Empty;
    }

    private void Fullscreen_Click(object sender, RoutedEventArgs e) => ToggleFullscreen();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.System && e.SystemKey == Key.F4) return;
        // AirPlay: global hook đã xử lý F8/Esc/input chơi ở mọi focus,
        // tránh engine nhận phím hai lần khi cửa sổ này đang focus.
        if (_airPlayActive && e.Key != Key.F11) return;
        var key = e.Key switch
        {
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.System => e.SystemKey,
            _ => e.Key
        };
        if (key == Key.F8)
        {
            if (!e.IsRepeat && _bridge.IsReady) SetMouseLocked(!_mouseLocked);
            e.Handled = true;
            return;
        }
        if (key == Key.Escape && _mouseLocked)
        {
            SetMouseLocked(false);
            e.Handled = true;
            return;
        }
        if (key == Key.F11 || (key == Key.Escape && _fullscreen))
        {
            if (!e.IsRepeat) ToggleFullscreen();
            e.Handled = true;
            return;
        }
        if (_mouseLocked)
        {
            _engine.KeyDown(key, e.IsRepeat);
            e.Handled = true;
        }
    }

    private void Window_KeyUp(object sender, KeyEventArgs e)
    {
        if (!_mouseLocked) return;
        var key = e.Key switch
        {
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.System => e.SystemKey,
            _ => e.Key
        };
        _engine.KeyUp(key);
        e.Handled = true;
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        // AirPlay: focus chuyển sang cửa sổ uxplay-windows là bình thường
        // khi chơi, global hook giữ khóa chuột; không nhả chạm ở đây.
        if (_airPlayActive) return;
        // Mất focus: nhả hết chạm để nhân vật không kẹt phím/chạm.
        if (_mouseLocked) SetMouseLocked(false);
        _engine.ReleaseAll();
    }

    private void ToggleFullscreen()
    {
        if (!_fullscreen) _previousWindowState = WindowState;
        _fullscreen = !_fullscreen;
        Toolbar.Visibility = _fullscreen ? Visibility.Collapsed : Visibility.Visible;
        KeymapBar.Visibility = _fullscreen ? Visibility.Collapsed : Visibility.Visible;
        WindowStyle = _fullscreen ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        ResizeMode = _fullscreen ? ResizeMode.NoResize : ResizeMode.CanResize;
        WindowState = _fullscreen ? WindowState.Maximized : _previousWindowState;
    }

    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_canClose) return;
        e.Cancel = true;
        if (_closing || _driverWindow is { IsBusy: true }) return;
        _closing = true;
        AppLog.Write("app-exit", "window closing");
        CancelPendingBridge("app-closing");
        _airPlayActive = false;
        SetMouseLocked(false);
        _engine.ReleaseAll();
        _globalHook.Uninstall();
        _bridge.Stop();
        _timer.Stop();
        UpdateButtons();
        // WPF applies the canceled Close before it permits a visibility change.
        await Task.Yield();
        Hide();
        try
        {
            await _operation;
            await Task.Run(_airPlay.Stop);
            await ReleaseSessionAsync();
        }
        finally
        {
            try
            {
                if (_initialized) await Task.Run(NativeCore.im_shutdown);
            }
            finally
            {
                if (_ownsViewerGate) _viewerGate.ReleaseMutex();
                _viewerGate.Dispose();
                _canClose = true;
                Close();
            }
        }
    }

    // ================= Keymap FF: khóa chuột, hiệu chỉnh, ủng hộ =================

    private bool _uiReady;
    private Point _lastMousePos;
    private bool _ignoreNextMove;

    private void Touch_Click(object sender, RoutedEventArgs e)
    {
        var udid = (Devices.SelectedItem as Device)?.Id;
        // User bấm tay thì khởi động ngay như cũ, bỏ lượt tự khởi động đang chờ
        // để bridge không bị restart khi frame đầu tiên lên.
        CancelPendingBridge("manual-start");
        AppLog.Write("bridge-start", $"manual device={AppLog.MaskId(udid)}");
        _bridge.Start(udid);
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        AppLog.Write("log-open", AppLog.CurrentLogPath);
        AppLog.OpenLogFolder();
    }

    private void Keymap_Click(object sender, RoutedEventArgs e)
    {
        if (_bridge.IsReady) SetMouseLocked(!_mouseLocked);
    }

    private void SetMouseLocked(bool locked)
    {
        if (_mouseLocked == locked) return;
        _mouseLocked = locked;
        _engine.SetEnabled(locked);
        KeymapButton.Content = locked
            ? "Đang chơi — Esc/F8 để nhả chuột"
            : "Khóa chuột + keymap (F8)";
        if (locked)
        {
            _calibrating = false;
            MarkerCanvas.Visibility = Visibility.Collapsed;
            if (_airPlayActive)
            {
                // Hình ở cửa sổ uxplay-windows: global hook nuốt input và
                // đưa con trỏ về tâm màn hình, không capture overlay.
                _globalHook.IsLocked = true;
                _globalHook.RecenterCursor();
            }
            else
            {
                Overlay.Focus();
                Mouse.Capture(Overlay);
                Overlay.Cursor = Cursors.None;
                RecenterCursor();
            }
            TouchStatus.Text = "Chạm: đang khóa chuột. WASD di chuyển, chuột ngắm, Esc nhả chuột.";
        }
        else
        {
            _globalHook.IsLocked = false;
            _engine.ReleaseAll();
            Mouse.Capture(null);
            Overlay.Cursor = Cursors.Arrow;
        }
    }

    private void RecenterCursor()
    {
        if (Overlay.ActualWidth <= 0 || Overlay.ActualHeight <= 0) return;
        var center = new Point(Overlay.ActualWidth / 2, Overlay.ActualHeight / 2);
        var screen = Overlay.PointToScreen(center);
        SetCursorPos((int)screen.X, (int)screen.Y);
        _lastMousePos = center;
        _ignoreNextMove = true;
    }

    private void Overlay_MouseMove(object sender, MouseEventArgs e)
    {
        var pos = e.GetPosition(Overlay);
        if (_calibrating && _draggingMarker is not null &&
            e.LeftButton == MouseButtonState.Pressed)
        {
            var rect = ContentRect();
            var x = Math.Clamp((pos.X - rect.X) / rect.Width, 0.0, 1.0);
            var y = Math.Clamp((pos.Y - rect.Y) / rect.Height, 0.0, 1.0);
            SetMarkerPosition(_draggingMarker, x, y);
            DrawMarkers();
            return;
        }
        if (!_mouseLocked) return;
        if (_ignoreNextMove)
        {
            _ignoreNextMove = false;
            _lastMousePos = pos;
            return;
        }
        var deltaX = pos.X - _lastMousePos.X;
        var deltaY = pos.Y - _lastMousePos.Y;
        if (deltaX == 0 && deltaY == 0) return;
        _engine.MouseDelta(deltaX, deltaY);
        RecenterCursor();
    }

    private void Overlay_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_calibrating)
        {
            _draggingMarker = NearestMarker(e.GetPosition(Overlay));
            if (_draggingMarker is not null) Mouse.Capture(Overlay);
            e.Handled = true;
            return;
        }
        if (!_mouseLocked) return;
        if (e.ChangedButton == MouseButton.Left) _engine.MouseButtonDown(left: true);
        else if (e.ChangedButton == MouseButton.Right) _engine.MouseButtonDown(left: false);
        e.Handled = true;
    }

    private void Overlay_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_calibrating)
        {
            if (_draggingMarker is not null)
            {
                _draggingMarker = null;
                Mouse.Capture(null);
                _profile.Save();
                TouchStatus.Text = "Đã lưu vị trí nút vào profile của bạn.";
            }
            e.Handled = true;
            return;
        }
        if (!_mouseLocked) return;
        if (e.ChangedButton == MouseButton.Left) _engine.MouseButtonUp(left: true);
        else if (e.ChangedButton == MouseButton.Right) _engine.MouseButtonUp(left: false);
        e.Handled = true;
    }

    private void Calibrate_Click(object sender, RoutedEventArgs e)
    {
        if (_mouseLocked) SetMouseLocked(false);
        _calibrating = !_calibrating;
        MarkerCanvas.Visibility = _calibrating ? Visibility.Visible : Visibility.Collapsed;
        CalibrateButton.Content = _calibrating ? "Xong hiệu chỉnh" : "Hiệu chỉnh nút";
        if (_calibrating)
        {
            DrawMarkers();
            TouchStatus.Text =
                "Hiệu chỉnh: kéo các vòng tròn khớp đúng nút trên HUD Free Fire của bạn. " +
                "Vị trí tự lưu khi thả chuột. Chạm bị xoay 90 độ thì đổi mục Hướng xoay ở trên.";
        }
    }

    private void Overlay_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_calibrating) DrawMarkers();
    }

    /// <summary>Vùng hình thật trong khung preview (renderer giữ tỉ lệ, có viền đen).</summary>
    private Rect ContentRect()
    {
        var width = Math.Max(Overlay.ActualWidth, 1);
        var height = Math.Max(Overlay.ActualHeight, 1);
        var aspect = _frameWidth > 0 && _frameHeight > 0
            ? (double)_frameWidth / _frameHeight
            : 19.5 / 9.0;
        var contentWidth = Math.Min(width, height * aspect);
        var contentHeight = contentWidth / aspect;
        return new Rect((width - contentWidth) / 2, (height - contentHeight) / 2,
            contentWidth, contentHeight);
    }

    private IEnumerable<(string Key, string Label, double X, double Y)> Markers()
    {
        yield return ("joystick", "Joystick WASD", _profile.Joystick.X, _profile.Joystick.Y);
        yield return ("camera", "Tâm vuốt camera", _profile.Camera.X, _profile.Camera.Y);
        foreach (var (key, pos) in _profile.Buttons)
            yield return (key, pos.Label, pos.X, pos.Y);
    }

    private void SetMarkerPosition(string key, double x, double y)
    {
        switch (key)
        {
            case "joystick":
                _profile.Joystick.X = x;
                _profile.Joystick.Y = y;
                break;
            case "camera":
                _profile.Camera.X = x;
                _profile.Camera.Y = y;
                break;
            default:
                if (_profile.Buttons.TryGetValue(key, out var pos))
                {
                    pos.X = x;
                    pos.Y = y;
                }
                break;
        }
    }

    private string? NearestMarker(Point pos)
    {
        var rect = ContentRect();
        string? best = null;
        var bestDistance = 36.0;
        foreach (var (key, _, x, y) in Markers())
        {
            var marker = new Point(rect.X + x * rect.Width, rect.Y + y * rect.Height);
            var distance = (marker - pos).Length;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = key;
            }
        }
        return best;
    }

    private void DrawMarkers()
    {
        MarkerCanvas.Children.Clear();
        var rect = ContentRect();
        foreach (var (key, label, x, y) in Markers())
        {
            var centerX = rect.X + x * rect.Width;
            var centerY = rect.Y + y * rect.Height;
            var radius = key == "joystick"
                ? Math.Max(_profile.Joystick.RadiusX * rect.Width, 14)
                : 18;
            var circle = new Ellipse
            {
                Width = radius * 2,
                Height = key == "joystick"
                    ? Math.Max(_profile.Joystick.RadiusY * rect.Height, 14) * 2
                    : radius * 2,
                Stroke = new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x3D)),
                StrokeThickness = 2,
                Fill = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xC8, 0x3D)),
            };
            Canvas.SetLeft(circle, centerX - circle.Width / 2);
            Canvas.SetTop(circle, centerY - circle.Height / 2);
            MarkerCanvas.Children.Add(circle);
            var text = new TextBlock
            {
                Text = label,
                Foreground = Brushes.White,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Background = new SolidColorBrush(Color.FromArgb(0xAA, 0x10, 0x14, 0x1B)),
                Padding = new Thickness(4, 1, 4, 1),
            };
            Canvas.SetLeft(text, centerX + radius + 4);
            Canvas.SetTop(text, centerY - 9);
            MarkerCanvas.Children.Add(text);
        }
    }

    private void Sensitivity_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_uiReady) return;
        _profile.MouseSensitivity = e.NewValue;
        _profile.Save();
    }

    private void Transform_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_uiReady) return;
        if (TransformCombo.SelectedItem is ComboBoxItem { Tag: string tag })
        {
            _profile.CoordinateTransform = tag;
            _profile.Save();
        }
    }

    // ================= Ủng hộ tác giả =================

    private void Support_Click(object sender, RoutedEventArgs e) =>
        SupportPanel.Visibility = Visibility.Visible;

    private void SupportClose_Click(object sender, RoutedEventArgs e) =>
        SupportPanel.Visibility = Visibility.Collapsed;

    private void Zalo_Click(object sender, RoutedEventArgs e) =>
        OpenUrl("https://zalo.me/0388205003");

    private void ZyPage_Click(object sender, RoutedEventArgs e) =>
        OpenUrl("https://zypage.com/gumballz");

    private void Discord_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(DiscordUrl)) OpenUrl(DiscordUrl);
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // Không mở được trình duyệt thì thôi, link đã hiện trên nút.
        }
    }
}
