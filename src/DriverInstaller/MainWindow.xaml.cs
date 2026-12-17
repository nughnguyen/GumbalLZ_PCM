using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using IPhoneMirror.DriverInstaller.Models;
using IPhoneMirror.DriverInstaller.Services;
using IPhoneMirror.DriverInstaller.Windows;

namespace IPhoneMirror.DriverInstaller;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    private readonly DeviceCatalog _catalog = new();
    private AppleDeviceRecord? _selectedDevice;
    private AppleSupportStatus _appleSupport = new(false, false, null, false, null,
        L("CheckPending"));
    private LibUsbStackStatus _libUsb = new(false, false, false, null, L("CheckPending"));
    private bool _isBusy;
    private bool _scanCompleted;
    private string _operationStatus = "";
    private readonly ResourceDictionary _scanPalette = new()
    {
        Source = new Uri("/iPhoneMirror.Driver;component/Themes/LightTheme.xaml", UriKind.Relative),
        MergedDictionaries =
        {
            new Wpf.Ui.Markup.ThemesDictionary { Theme = Wpf.Ui.Appearance.ApplicationTheme.Light },
        },
        ["WindowBackgroundBrush"] = Brushes.White,
    };

    public ObservableCollection<AppleDeviceRecord> ConnectedDevices { get; } = [];
    public AppleDeviceRecord? SelectedDevice
    {
        get => _selectedDevice;
        set
        {
            if (ReferenceEquals(_selectedDevice, value)) return;
            _selectedDevice = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ScanResults));
        }
    }

    public string OperationStatus
    {
        get => _operationStatus;
        private set { if (Set(ref _operationStatus, value)) { } }
    }
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!Set(ref _isBusy, value)) return;
            OnPropertyChanged(nameof(CanInteract));
            if (!value && _deviceRefreshPending && !_closed) _deviceRefresh.Start();
        }
    }
    public bool CanInteract => !IsBusy;

    public IReadOnlyList<DriverScanResult> ScanResults
    {
        get
        {
            if (!_scanCompleted) return [];

            var libUsbReady = _libUsb.ServiceInstalled && _libUsb.FilesMatch;
            var results = new List<DriverScanResult>
            {
                new(L("AppleUsbEnvironment"), _appleSupport.Ready,
                    _appleSupport.Ready ? null : _appleSupport.Diagnostic,
                    _appleSupport.Ready ? null : DriverConstants.OfficialItunesDownloadUrl),
                new("libusb-win32 " + DriverConstants.DriverVersion,
                    _libUsb.InspectionFailed ? null : libUsbReady,
                    libUsbReady ? null : _libUsb.Diagnostic,
                    libUsbReady || _libUsb.InspectionFailed ? null : DriverConstants.LibUsbDownloadUrl),
            };
            if (SelectedDevice is { IsPresent: true } device)
            {
                var issue = device switch
                {
                    { IsHealthy: false } or { IsCaptureParent: false } => "ScanCheckUsbBinding",
                    { HasLibUsb0Filter: false } => "CaptureMissing",
                    _ when libUsbReady && !_libUsb.ServiceRunning => "ScanReconnect",
                    _ => null,
                };
                results.Add(new(L("CaptureFilterDriver"), issue is null,
                    issue is null ? null : L(issue),
                    device.HasLibUsb0Filter ? null : DriverConstants.LibUsbDownloadUrl));
            }
            return results;
        }
    }
    public event PropertyChangedEventHandler? PropertyChanged;

    private static string L(string key) => DriverLocalization.Get(key);
    private static string F(string key, params object?[] args) => DriverLocalization.Format(key, args);

    private readonly bool _previewOnly;
    private bool _deviceRefreshPending, _closed;
    private System.Windows.Interop.HwndSource? _deviceSource;
    private readonly System.Windows.Threading.DispatcherTimer _deviceRefresh = new() { Interval = TimeSpan.FromMilliseconds(650) };

    public MainWindow() : this(false) { }
    internal MainWindow(bool previewOnly, bool offerOfflineInstall = false)
    {
        _previewOnly = previewOnly;
        DriverThemeService.UseViewerResources(this);
        InitializeComponent();
        if (offerOfflineInstall && File.Exists(OfflineDriverInstall.ExecutablePath))
            InstallOfflineButton.Visibility = Visibility.Visible;
        UpdateScanPalette();
        DataContext = this;
        StateChanged += OnWindowStateChanged;
        _deviceRefresh.Tick += async (_, _) =>
        {
            _deviceRefresh.Stop();
            if (_closed || IsBusy) return;
            _deviceRefreshPending = false;
            await RefreshAsync();
        };
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        Closing += (_, e) => { if (IsBusy) e.Cancel = true; };
        Closed += (_, _) =>
        {
            _closed = true;
            SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
            _deviceRefresh.Stop();
            _deviceSource?.RemoveHook(DeviceMessage);
        };
    }

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast))
            _ = Dispatcher.InvokeAsync(UpdateScanPalette);
    }

    private void UpdateScanPalette()
    {
        var dictionaries = Resources.MergedDictionaries;
        if (SystemParameters.HighContrast)
            dictionaries.Remove(_scanPalette);
        else if (!dictionaries.Contains(_scanPalette))
            dictionaries.Add(_scanPalette);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        IPhoneMirror.UI.Controls.RoundedWindow.SizeForReadingText(this);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_previewOnly) return;
        _deviceSource = System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(this).Handle);
        _deviceSource?.AddHook(DeviceMessage);
        await RefreshAsync();
    }
    private nint DeviceMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x0219 && !_closed && wParam.ToInt64() is 0x8000 or 0x8004 or 0x0007)
        {
            // Remember hotplug during an operation or scan and refresh once it has settled.
            _deviceRefreshPending = true;
            _deviceRefresh.Stop();
            if (!IsBusy) _deviceRefresh.Start();
        }
        return 0;
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        var flushToDisplayEdge = WindowState == WindowState.Maximized;
        DriverWindowChrome.ResizeBorderThickness = flushToDisplayEdge
            ? new Thickness(0) : new Thickness(7);
        DriverWindowChrome.CornerRadius = flushToDisplayEdge
            ? new CornerRadius(0) : new CornerRadius(20);
    }

    private async void OnScanClick(object sender, RoutedEventArgs e) =>
        await RefreshAsync(scanDrivers: true);

    private async void OnInstallOfflineClick(object sender, RoutedEventArgs e)
    {
        if (IsBusy) return;
        IsBusy = true;
        var serial = SelectedDevice?.Serial ?? string.Empty;
        string outcome;
        try
        {
            OperationStatus = L("ScanChecking");
            var result = await OfflineDriverInstall.RunAsync(serial,
                message => OperationStatus = message.Detail ?? L(message.Stage == "Usb"
                    ? "OfflineInstallingFilter" : "ScanChecking"));
            outcome = result.Detail ?? L(result.Stage switch
            {
                "Result" when result.Success => "OfflineInstallReady",
                "Disconnected" => "ScanNoDevice",
                "Reconnect" => "ScanCheckUsbBinding",
                "Busy" => "OfflineInstallBusy",
                _ => "OfflineInstallFailed",
            });
        }
        catch (Exception error)
        {
            DriverLogger.WriteException("ui", "offline_install_failed", error);
            outcome = L("OfflineInstallFailed");
        }
        finally { IsBusy = false; }

        await RefreshAsync(scanDrivers: true);
        OperationStatus = outcome;
    }

    private void OnDownloadClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: DriverScanResult { DownloadUrl: { } url } })
            return;
        try
        {
            using var browser = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception error)
        {
            DriverLogger.WriteException("ui", "driver_download_browser_failed", error);
            PromptWindow.Inform(this, L("ScanDownload"), F("HelpBrowserFailed", url, error.Message));
        }
    }

    private void OnConnectedDeviceSelectionChanged(object sender,
        SelectionChangedEventArgs e)
    {
        if (e.AddedItems.OfType<AppleDeviceRecord>().FirstOrDefault() is { } device)
            SelectedDevice = device;
    }

    private void OnConnectedDevicePreviewMouseLeftButtonDown(object sender,
        System.Windows.Input.MouseButtonEventArgs e)
    {
        ToggleComboBoxDropDown(sender, e);
    }

    private static void ToggleComboBoxDropDown(object sender,
        System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is not ComboBox combo || !combo.IsEnabled) return;
        // Popup input also routes through the ComboBox, but belongs to a separate
        // visual tree. Let its items and scrollbars handle their own mouse input.
        if (e.OriginalSource is not System.Windows.Media.Visual source ||
            !combo.IsAncestorOf(source)) return;
        combo.Focus();
        combo.IsDropDownOpen = !combo.IsDropDownOpen;
        e.Handled = true;
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    private void OnCloseWindowClick(object sender, RoutedEventArgs e) => Close();

    private async Task RefreshAsync(bool scanDrivers = false)
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            if (scanDrivers)
            {
                _scanCompleted = false;
                OnPropertyChanged(nameof(ScanResults));
                OperationStatus = L("ScanChecking");
            }

            var previous = SelectedDevice?.InstanceId;
            var result = await Task.Run(() =>
                (Devices: _catalog.GetAppleDevices().Where(device => device.IsPresent).ToArray(),
                    Apple: scanDrivers ? _catalog.InspectAppleSupport() : null,
                    LibUsb: scanDrivers ? _catalog.InspectLibUsbStack() : null));

            ConnectedDevices.Clear();
            foreach (var device in result.Devices)
                ConnectedDevices.Add(device);
            SelectedDevice = result.Devices.FirstOrDefault(device =>
                string.Equals(device.InstanceId, previous, StringComparison.OrdinalIgnoreCase))
                ?? result.Devices.FirstOrDefault();

            if (result is { Apple: { } apple, LibUsb: { } libUsb })
            {
                _appleSupport = apple;
                _libUsb = libUsb;
                _scanCompleted = true;
                OnPropertyChanged(nameof(ScanResults));
            }
            OperationStatus = "";
        }
        catch (Exception error)
        {
            DriverLogger.WriteException("ui", "status_refresh_failed", error);
            OperationStatus = L(scanDrivers ? "ScanFailed" : "ScanDeviceCheckFailed");
        }
        finally { IsBusy = false; }
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
