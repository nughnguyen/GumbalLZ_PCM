using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;

namespace IPhoneMirror.DriverInstaller.Services;

internal sealed record OfflineDriverInstallMessage(string Stage, bool Success, string? Detail);

internal static class OfflineDriverInstall
{
    internal static string ExecutablePath => Path.Combine(AppContext.BaseDirectory,
        "drivers", "iPhoneMirror.Driver.exe");

    internal static async Task<OfflineDriverInstallMessage> RunAsync(string serial,
        Action<OfflineDriverInstallMessage> report)
    {
        // Only the single-file helper can enter the protected elevation flow.
        var id = Guid.NewGuid().ToString("N");
        using var pipe = new NamedPipeServerStream("iPhoneMirror.setup." + id,
            PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var start = new ProcessStartInfo(ExecutablePath)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(ExecutablePath)!,
        };
        foreach (var argument in new[] { FirstRunDriverHost.Switch, id,
                     FirstRunDriverHost.PrepareOffline, serial, "--language", DriverLocalization.Language })
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new IOException("Could not start the driver installer.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await pipe.WaitForConnectionAsync(timeout.Token);
        using var reader = new StreamReader(pipe, leaveOpen: true);
        OfflineDriverInstallMessage? result = null;
        while (await reader.ReadLineAsync() is { } line)
        {
            result = JsonSerializer.Deserialize<OfflineDriverInstallMessage>(line)
                ?? throw new InvalidDataException("Invalid driver installer response.");
            report(result);
        }

        await process.WaitForExitAsync();
        if (result is null || (result.Success && process.ExitCode != 0))
            throw new IOException("The driver installer did not return a valid result.");
        return result;
    }
}
