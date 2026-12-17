using System.IO.Pipes;
using System.Text.Json;
using IPhoneMirror.DriverInstaller.Models;

namespace IPhoneMirror.DriverInstaller.Services;

// Presentation-free entry point. All system changes still go through the
// existing signed-package, elevation, snapshot and rollback boundaries.
internal static class FirstRunDriverHost
{
    internal const string Switch = "--first-run-pipe";
    internal const string PrepareOffline = "prepare-offline";
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args.Length < 4 || !Guid.TryParseExact(args[1], "N", out _) ||
            args[2] is not ("inspect" or "prepare" or "scan" or "diagnose" or PrepareOffline)) return 2;
        var offline = args[2] == PrepareOffline;
        using var pipe = new NamedPipeClientStream(".", "iPhoneMirror.setup." + args[1],
            PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(15000);
        using var writer = new StreamWriter(pipe, System.Text.Encoding.UTF8, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(pipe, System.Text.Encoding.UTF8, leaveOpen: true);
        using var cancel = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try { await reader.ReadLineAsync(); cancel.Cancel(); }
            catch (IOException) { cancel.Cancel(); }
            catch (ObjectDisposedException) { }
        });
        var outputGate = new object();
        void Report(string stage, bool success = false, string? detail = null, object? devices = null, object? environment = null)
        {
            lock (outputGate)
                try { writer.WriteLine(JsonSerializer.Serialize(new { Stage = stage, Success = success, Detail = detail, Devices = devices, Environment = environment })); }
                catch (IOException) { cancel.Cancel(); }
        }
        // Chẩn đoán đường cài bộ lọc: ghi trạng thái thiết bị/stack ở mỗi
        // stage vào driver-ui.log (serial đã che thành fingerprint).
        void LogState(string stage, AppleDeviceRecord? dev,
            AppleSupportStatus? support = null, LibUsbStackStatus? stack = null) =>
            DriverLogger.WriteEvent("first-run", "offline_state",
                ("stage", stage),
                ("device", dev is null ? "none" : DriverLogger.DeviceFingerprint(dev.Serial)),
                ("present", dev?.IsPresent), ("service", dev?.Service),
                ("capture_parent", dev?.IsCaptureParent), ("healthy", dev?.IsHealthy),
                ("problem", dev?.ProblemCode), ("filter", dev?.HasLibUsb0Filter),
                ("upper_filters", dev is null ? null : string.Join(",", dev.UpperFilters)),
                ("driver_inf", dev?.DriverInf),
                ("support_ready", support?.Ready), ("usb_driver_inf", support?.UsbDriverInf),
                ("stack_installed", stack?.ServiceInstalled),
                ("stack_files_match", stack?.FilesMatch),
                ("stack_running", stack?.ServiceRunning));
        try
        {
            using var operationGate = new Semaphore(1, 1, @"Local\iPhoneMirror.FirstRunDriver");
            // Read-only discovery must not own the installation semaphore:
            // cancelling its process could otherwise strand the semaphore while
            // another client still has it open. Only mutations need this gate.
            var ownsGate = args[2] is "prepare" or PrepareOffline;
            if (ownsGate && !operationGate.WaitOne(0)) { Report("Busy"); return 1; }
            try
            {
            var catalog = new DeviceCatalog();
            if (args[2] == "diagnose")
            {
                var inventory = await Task.Run(() => catalog.GetAppleDevices(false).Where(d => d.IsPresent)
                    .Select(d => new { d.Serial, Name = string.IsNullOrWhiteSpace(d.DeviceName) ? d.DisplayName : d.DeviceName,
                        Healthy = d.IsHealthy, FilterInstalled = d.HasLibUsb0Filter }).ToArray());
                var apple = await Task.Run(() => catalog.InspectAppleSupport());
                var usb = await Task.Run(catalog.InspectLibUsbStack);
                cancel.Token.ThrowIfCancellationRequested();
                Report("Result", true, devices: inventory, environment: new {
                    AppleReady = apple.Ready, UsbInstalled = usb.ServiceInstalled, UsbFilesMatch = usb.FilesMatch,
                    UsbRunning = usb.ServiceRunning, AppleDetail = apple.Diagnostic, UsbDetail = usb.Diagnostic });
                return 0;
            }
            if (args[2] == "scan")
            {
                var devices = await Task.Run(() => catalog.GetAppleDevices().Where(d => d.IsPresent)
                    .Select(d => new { d.Serial, Name = string.IsNullOrWhiteSpace(d.DeviceName) ? d.DisplayName : d.DeviceName }).ToArray());
                cancel.Token.ThrowIfCancellationRequested();
                Report("Result", true, devices: devices); return 0;
            }
            var serial = DriverConstants.NormalizeSerial(args[3]);
            AppleDeviceRecord? Find() => catalog.GetAppleDevices(false).FirstOrDefault(d =>
                d.IsPresent && string.Equals(d.Serial, serial, StringComparison.OrdinalIgnoreCase));
            Report("Checking");
            var device = await Task.Run(Find);
            if (device is null && (!offline || serial.Length != 0))
            { Report("Disconnected"); return 1; }
            var support = await Task.Run(() => catalog.InspectAppleSupport());
            var stack = await Task.Run(catalog.InspectLibUsbStack);
            if (offline) LogState("start", device, support, stack);
            cancel.Token.ThrowIfCancellationRequested();
            if (args[2] == "inspect")
            {
                Report("Result", support.Ready && device is { IsHealthy: true, HasLibUsb0Filter: true } &&
                    stack.FilesMatch && stack.ServiceRunning);
                return 0;
            }
            var progress = new InlineProgress(message => Report("Apple", detail: message));
            // Only swap the Apple USB parent driver when the device is not
            // already a healthy usbccgp capture parent. Machines where the
            // iPhone already mirrors fine (e.g. TikTok Studio over the legacy
            // usbaapl64.inf) must go straight to the libusb0 filter install
            // instead of demanding an appleusb.inf package swap first; the
            // filter operation keeps its own snapshot/rollback checks.
            if (offline && (device is { IsCaptureParent: false } ||
                (device is null &&
                 !string.Equals(support.UsbDriverInf, "appleusb.inf", StringComparison.OrdinalIgnoreCase))))
            {
                var usb = await new AppleSupportInstaller(catalog).InstallOfflineUsbDriverAsync(progress);
                DriverLogger.WriteEvent("first-run", "offline_apple_usb_result",
                    ("success", usb.Success), ("driver_not_bound", usb.DriverNotBound),
                    ("user_cancelled", usb.UserCancelled),
                    ("requires_restart", usb.RequiresRestart), ("message", usb.Message));
                if (usb.RequiresRestart) { Report("Restart", detail: usb.Message); return 1; }
                if (usb.UserCancelled) { Report("AppleFailed", detail: usb.Message); return 1; }
                // With a present device, a pnputil no-bind (259) or a missing
                // appleusb.inf package is not terminal: ParentRepair below
                // binds the Windows composite parent (usbccgp) directly.
                // Without a device there is nothing to repair, so keep the
                // hard failure there.
                if (!usb.Success && device is null)
                { Report("AppleFailed", detail: usb.Message); return 1; }
                if (usb.DriverNotBound || !usb.Success)
                    Report("Apple", detail: usb.Message);
                cancel.Token.ThrowIfCancellationRequested();
                support = await Task.Run(() => catalog.InspectAppleSupport());
            }
            if (!support.Ready)
            {
                Report("Apple");
                // Apple MSI cannot safely be killed. Cancellation is observed
                // at its transaction boundary, before starting the USB phase.
                var apple = await new AppleSupportInstaller(catalog).InstallAsync(progress, offlineOnly: offline);
                if (!apple.Success || apple.RequiresRestart)
                { Report(apple.RequiresRestart ? "Restart" : "AppleFailed", detail: apple.Message); return 1; }
            }
            cancel.Token.ThrowIfCancellationRequested();
            Report("ReDetection");
            device = await Task.Run(Find);
            if (offline) LogState("after_apple_phase", device, support, stack);
            if (device is null) { Report("Disconnected"); return 1; }
            if (offline && !device.IsCaptureParent)
            {
                if (!device.IsHealthy) { Report("Reconnect"); return 1; }
                // pnputil could not bind appleusb.inf over the current parent
                // (exit 259) or no package was available. Rebind this exact
                // device to the Windows composite parent through the existing
                // ParentRepair boundary (consent fingerprint, elevation,
                // snapshot/rollback). The user already clicked Install
                // drivers offline and approves the UAC prompt for this step.
                Report("Usb", detail: DriverLocalization.Get("OfflineRepairingParent"));
                ParentDriverChoice? composite;
                try
                {
                    composite = await Task.Run(() =>
                        ParentDriverNative.Enumerate(device.InstanceId)
                            .FirstOrDefault(choice => choice.IsComposite));
                }
                catch (Exception error)
                {
                    DriverLogger.WriteException("first-run", "parent_choice_enumeration_failed", error);
                    composite = null;
                }
                DriverLogger.WriteEvent("first-run", "offline_parent_choice",
                    ("found", composite is not null), ("inf", composite?.InfPath),
                    ("section", composite?.Section));
                if (composite is null)
                { Report("DriverFailed", detail: DriverLocalization.Get("OfflineParentCompositeMissing")); return 1; }
                cancel.Token.ThrowIfCancellationRequested();
                var repair = new DriverOperationClient();
                repair.StatusChanged += message => Report("Usb", detail: message);
                var consent = ParentDriverConsent.Create(device, ParentDriverAction.Bind, composite);
                var repaired = await repair.RunAsync(DriverOperationKind.ParentRepair, device,
                    consent, cancel.Token);
                DriverLogger.WriteEvent("first-run", "offline_parent_repair_result",
                    ("success", repaired.Success), ("requires_replug", repaired.RequiresReplug),
                    ("requires_restart", repaired.RequiresRestart),
                    ("message", repaired.Message));
                if (repaired.RequiresRestart)
                { Report("Restart", detail: repaired.Message + " " +
                    DriverLocalization.Get("OfflineClickInstallAgain")); return 1; }
                if (!repaired.Success)
                { Report("DriverFailed", detail: repaired.Message); return 1; }
                if (repaired.RequiresReplug)
                { Report("Replug", detail: DriverLocalization.Get("OfflineParentReplug")); return 0; }
                // ParentRepair bind xong thiết bị thường re-enumerate vài
                // giây; chờ tối đa 20s để cài bộ lọc luôn trong cùng lượt
                // bấm thay vì bắt user rút/cắm + bấm lại (dễ hiểu nhầm là
                // đã cài xong mà bộ lọc vẫn thiếu).
                var waitDeadline = DateTime.UtcNow.AddSeconds(20);
                do
                {
                    cancel.Token.ThrowIfCancellationRequested();
                    device = await Task.Run(Find);
                    if (device is { IsCaptureParent: true, IsHealthy: true }) break;
                    await Task.Delay(500, cancel.Token);
                } while (DateTime.UtcNow < waitDeadline);
                LogState("after_parent_repair_wait", device, support, stack);
                if (device is null)
                { Report("Replug", detail: DriverLocalization.Get("OfflineParentReplug")); return 0; }
                if (!device.IsCaptureParent || !device.IsHealthy)
                { Report("Reconnect", detail: DriverLocalization.Get("OfflineParentNotBoundYet")); return 1; }
            }
            if (offline && !device.IsHealthy)
            { Report("Reconnect"); return 1; }
            stack = await Task.Run(catalog.InspectLibUsbStack);
            if (offline) LogState("before_filter_install", device, support, stack);
            cancel.Token.ThrowIfCancellationRequested();
            if (!device.HasLibUsb0Filter || !device.IsHealthy || !stack.FilesMatch || !stack.ServiceRunning)
            {
                Report("Usb");
                var operation = new DriverOperationClient();
                operation.StatusChanged += message => Report("Usb", detail: message);
                var kind = device.HasLibUsb0Filter ? DriverOperationKind.Repair :
                    DriverOperationKind.Install;
                DriverLogger.WriteEvent("first-run", "offline_filter_install_start",
                    ("kind", kind), ("filter_before", device.HasLibUsb0Filter));
                var result = await operation.RunAsync(kind, device,
                    cancellationToken: cancel.Token);
                DriverLogger.WriteEvent("first-run", "offline_filter_install_result",
                    ("kind", kind), ("success", result.Success),
                    ("requires_replug", result.RequiresReplug),
                    ("requires_restart", result.RequiresRestart),
                    ("message", result.Message));
                if (!result.Success || result.RequiresRestart)
                { Report(result.RequiresRestart ? "Restart" : "DriverFailed", detail: result.Message); return 1; }
                // Verify lại registry sau cài: thành công mà UpperFilters
                // vẫn thiếu libusb0 thì báo rõ, không báo sẵn sàng giả.
                var afterInstall = await Task.Run(Find);
                LogState("after_filter_install", afterInstall, support,
                    await Task.Run(catalog.InspectLibUsbStack));
                if (afterInstall is not null && !afterInstall.HasLibUsb0Filter)
                { Report("DriverFailed", detail: DriverLocalization.Get("OfflineFilterNotVerified")); return 1; }
                if (result.RequiresReplug) { Report("Replug", detail: result.Message); return 0; }
                device = afterInstall ?? device;
            }
            if (offline)
            {
                var final = await Task.Run(Find);
                LogState("final", final, support, await Task.Run(catalog.InspectLibUsbStack));
                if (final is not null && !final.HasLibUsb0Filter)
                { Report("DriverFailed", detail: DriverLocalization.Get("OfflineFilterNotVerified")); return 1; }
            }
            Report("Result", true);
            return 0;
            }
            finally { if (ownsGate) operationGate.Release(); }
        }
        catch (OperationCanceledException) { Report("Cancelled"); return 1; }
        catch (Exception error) { Report("DriverFailed", detail: error.Message); return 1; }
    }
    private sealed class InlineProgress(Action<string> report) : IProgress<string>
    { public void Report(string value) => report(value); }
}
