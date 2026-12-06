using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Dako;

internal enum DiskImageAction { Inspect, Mount, Eject }

internal sealed record MountedImage(bool Attached, string[] Drives);

internal static class DiskImages
{
    internal static async Task<MountedImage> RunAsync(string file, DiskImageAction action, CancellationToken cancellation = default)
    {
        if (!Path.IsPathFullyQualified(file) || Path.GetExtension(file).ToLowerInvariant() is not (".iso" or ".vhd" or ".vhdx"))
            throw new ArgumentException("Choose an ISO, VHD or VHDX file.");

        cancellation.ThrowIfCancellationRequested();
        var operation = action switch
        {
            DiskImageAction.Inspect => "",
            DiskImageAction.Mount => "if (!$image.Attached) { $image = Mount-DiskImage -ImagePath $file -Access ReadOnly -PassThru }; ",
            DiskImageAction.Eject => "if ($image.Attached) { Dismount-DiskImage -ImagePath $file | Out-Null; $image = Get-DiskImage -ImagePath $file }; ",
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        const string scriptStart = "$ErrorActionPreference='Stop'; [Console]::OutputEncoding=[Text.Encoding]::UTF8; " +
            "$file=$env:DAKO_DISK_IMAGE_PATH; $image=Get-DiskImage -ImagePath $file; ";
        const string scriptEnd = """
            $drives = @()
            if ($image.Attached) {
                $volumes = if ([IO.Path]::GetExtension($file) -ieq '.iso') {
                    $image | Get-Volume -ErrorAction SilentlyContinue
                } else {
                    $image | Get-Disk -ErrorAction SilentlyContinue | Get-Partition -ErrorAction SilentlyContinue | Get-Volume -ErrorAction SilentlyContinue
                }
                $drives = @($volumes | Where-Object { $_.DriveLetter -match '^[A-Z]$' } |
                    ForEach-Object { [string]$_.DriveLetter + ':\' } | Sort-Object -Unique)
            }
            ConvertTo-Json -Compress -InputObject @{ Attached = [bool]$image.Attached; Drives = $drives }
            """;
        var shell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var info = new ProcessStartInfo(shell)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-Command", scriptStart + operation + scriptEnd })
            info.ArgumentList.Add(argument);
        info.Environment["DAKO_DISK_IMAGE_PATH"] = file;
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Windows Storage did not start.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) when (process.HasExited) { }
            await process.WaitForExitAsync();
            await Task.WhenAll(stdout, stderr);
            cancellation.ThrowIfCancellationRequested();
            throw new TimeoutException("Windows Storage took too long. Refresh the image status before retrying.");
        }

        if (process.ExitCode != 0)
        {
            var message = (await stderr).Trim();
            throw new InvalidOperationException(message.Length == 0 ? "Windows Storage could not access this image." : message);
        }
        return JsonSerializer.Deserialize<MountedImage>(await stdout) ?? throw new InvalidOperationException("Windows returned no image status.");
    }
}
