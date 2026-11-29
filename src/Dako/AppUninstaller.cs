using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Dako;

internal sealed record InstalledApplication(string Name, string Version, string Publisher, string Command, Guid? Msi)
{
    public string Label => string.Join(" · ", new[] { Name, Version, Publisher }.Where(value => value.Length > 0));
}

internal static class AppUninstaller
{
    internal static IReadOnlyList<InstalledApplication> Read()
    {
        const string path = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        var programs = new List<InstalledApplication>();
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var uninstall = root.OpenSubKey(path);
            if (uninstall is null)
                continue;

            foreach (var id in uninstall.GetSubKeyNames())
            {
                try
                {
                    using var entry = uninstall.OpenSubKey(id);
                    var name = entry?.GetValue("DisplayName") as string;
                    var command = entry?.GetValue("UninstallString") as string;
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(command) ||
                        entry?.GetValue("SystemComponent") is 1)
                        continue;
                    Guid? msi = entry?.GetValue("WindowsInstaller") is 1 && Guid.TryParse(id, out var product) ? product : null;
                    programs.Add(new(name, entry?.GetValue("DisplayVersion") as string ?? "",
                        entry?.GetValue("Publisher") as string ?? "", command, msi));
                }
                catch (Exception error) when (error is System.Security.SecurityException or IOException or UnauthorizedAccessException) { }
            }
        }
        return programs.DistinctBy(item => (item.Name, item.Version, item.Command)).OrderBy(item => item.Name).ToArray();
    }

    internal static void Run(InstalledApplication application)
    {
        using var child = Process.Start(LaunchInfo(application));
        if (child is null)
            throw new InvalidOperationException("Windows did not start the uninstaller.");
    }

    internal static ProcessStartInfo LaunchInfo(InstalledApplication application)
    {
        var target = application.Msi is { } product
            ? new[] { Path.Combine(Environment.SystemDirectory, "msiexec.exe"), "/x", product.ToString("B") }
            : Parse(Environment.ExpandEnvironmentVariables(application.Command));
        if (target.Length == 0 || string.IsNullOrWhiteSpace(target[0]))
            throw new InvalidOperationException("Windows did not supply a valid uninstaller.");
        if (!Path.IsPathFullyQualified(target[0]))
        {
            var name = target[0].ToLowerInvariant();
            if (name is not ("msiexec" or "msiexec.exe" or "rundll32.exe"))
                throw new InvalidOperationException("Open Installed Apps to run this uninstaller.");
            target[0] = Path.Combine(Environment.SystemDirectory, name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : name + ".exe");
        }

        if (!File.Exists(target[0]))
            throw new FileNotFoundException("The registered uninstaller is missing. Refresh the list or open Installed Apps.");
        var info = new ProcessStartInfo(target[0]) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(target[0])! };
        foreach (var argument in target.Skip(1))
            info.ArgumentList.Add(argument);
        return info;
    }

    private static string[] Parse(string command)
    {
        command = command.TrimStart();
        if (!command.StartsWith('"') && Path.IsPathFullyQualified(command))
        {
            for (int from = 0; ; )
            {
                var extension = command.IndexOf(".exe", from, StringComparison.OrdinalIgnoreCase);
                if (extension < 0)
                    break;
                var end = extension + 4;
                if ((end == command.Length || char.IsWhiteSpace(command[end])) && File.Exists(command[..end]))
                {
                    command = "\"" + command[..end] + "\"" + command[end..];
                    break;
                }
                from = end;
            }
        }

        var raw = CommandLineToArgvW(command, out var count);
        if (raw == IntPtr.Zero)
            return [];
        try
        {
            return Enumerable.Range(0, count).Select(index =>
                Marshal.PtrToStringUni(Marshal.ReadIntPtr(raw, index * IntPtr.Size)) ?? "").ToArray();
        }
        finally { LocalFree(raw); }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CommandLineToArgvW(string command, out int count);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
}
