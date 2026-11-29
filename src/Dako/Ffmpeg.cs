using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Dako;

internal static class Ffmpeg
{
    private static string? configuredPath;
    internal static string ManagedPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Dako", "Tools", "ffmpeg.exe");
    internal static void Configure(string? path) => configuredPath = path;
    internal static string? ExecutablePath => Resolve(Environment.GetEnvironmentVariable("DAKO_FFMPEG"), configuredPath,
        Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe"), ManagedPath, Environment.GetEnvironmentVariable("PATH"));
    internal static bool Available => ExecutablePath is not null;

    internal static string? Resolve(string? environment, string? configured, string bundled, string managed, string? searchPath)
    {
        string? Existing(string path) => File.Exists(path) ? Path.GetFullPath(path) : null;
        // An invalid explicit override must not silently run another executable.
        if (!string.IsNullOrWhiteSpace(environment)) return Existing(environment);
        if (!string.IsNullOrWhiteSpace(configured)) return Existing(configured);
        return Existing(bundled) ?? Existing(managed) ?? FindOnPath(searchPath);
    }

    internal static ProcessStartInfo StartInfo(IEnumerable<string> arguments, bool input = false)
    {
        var path = ExecutablePath ?? throw new FileNotFoundException(ShellStrings.Text("RecordingSupportMissing"));

        var start = new ProcessStartInfo(Path.GetFullPath(path))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardInput = input
        };
        foreach (var arg in arguments)
            start.ArgumentList.Add(arg);
        return start;
    }

    private static string? FindOnPath(string? searchPath)
    {
        foreach (var folder in (searchPath ?? string.Empty).Split(Path.PathSeparator))
        {
            var directory = folder.Trim().Trim('"');
            if (string.IsNullOrEmpty(directory) || !Path.IsPathFullyQualified(directory))
                continue;
            var path = Path.Combine(directory, "ffmpeg.exe");
            if (File.Exists(path))
                return path;
        }
        return null;
    }

    internal static async Task<string> ValidateAsync(string path)
    {
        var start = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("-version");
        using var process = Process.Start(start) ?? throw new InvalidOperationException(ShellStrings.Text("RecordingSupportInvalid"));
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(true);
            await process.WaitForExitAsync();
            throw new InvalidOperationException(ShellStrings.Text("RecordingSupportInvalid"));
        }
        var text = await output;
        await errors;
        if (process.ExitCode != 0 || !text.StartsWith("ffmpeg version ", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(ShellStrings.Text("RecordingSupportInvalid"));
        return text.Split('\n')[0].Trim();
    }

    internal static async Task Run(IEnumerable<string> arguments, CancellationToken cancellation)
    {
        using var process = Process.Start(StartInfo(arguments)) ?? throw new InvalidOperationException("Unable to start FFmpeg.");
        var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(cancellation); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
                process.Kill(true);
            await process.WaitForExitAsync();
            await stderr;
            throw;
        }
        var details = (await stderr).Trim();
        if (process.ExitCode != 0)
            throw new InvalidOperationException(details.Length > 600 ? details[^600..] : details);
    }
}
