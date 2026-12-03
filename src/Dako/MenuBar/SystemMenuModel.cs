using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Principal;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Dako.Material;
using Dako.Menus;
using Microsoft.Win32.SafeHandles;

namespace Dako.MenuBar;

internal sealed class SystemMenuModel : IDisposable
{
    private static readonly Guid ShellLink = new("00021401-0000-0000-C000-000000000046");
    private static readonly string RecentFolder = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
    private Window? quitPicker;

    internal IReadOnlyList<MenuEntry> Build(Action? showSettings, DateTimeOffset? clearedAt, Action clearRecentItems)
    {
        var entries = new List<MenuEntry>
        {
            new(ShellStrings.Text("AboutPC"), Invoke: () => Open("ms-settings:about")),
            new(ShellStrings.Text("SystemSettings"), Invoke: () => Open("ms-settings:"))
        };
        if (showSettings is not null)
            entries.Add(new(ShellStrings.Text("DakoSettingsMenu"), Invoke: showSettings));
        entries.Add(new(ShellStrings.Text("SystemMenuStore"), Invoke: () => Open("ms-windows-store:")));
        entries.Add(MenuEntry.Separator);
        entries.Add(new(ShellStrings.Text("RecentItems"), Submenu: RecentItems(clearedAt, clearRecentItems)));
        entries.Add(MenuEntry.Separator);
        entries.Add(new(ShellStrings.Text("SystemMenuForceQuit"), Invoke: OpenQuitPicker));
        entries.Add(MenuEntry.Separator);
        if (GetPwrCapabilities(out var power) &&
            (power.StandbyS1 != 0 || power.StandbyS2 != 0 || power.StandbyS3 != 0 || power.ModernStandby != 0))
            entries.Add(new(ShellStrings.Text("SystemMenuSleep"), Invoke: Sleep));
        var restart = ShellStrings.Text("SystemMenuRestart");
        var shutdown = ShellStrings.Text("SystemMenuShutDown");
        entries.Add(new(restart + "…", Invoke: () => Confirm(restart, ShellStrings.Text("SystemMenuRestartQuestion"), () => Power("/r /t 0"))));
        entries.Add(new(shutdown + "…", Invoke: () => Confirm(shutdown, ShellStrings.Text("SystemMenuShutDownQuestion"), () => Power("/s /t 0"))));
        entries.Add(MenuEntry.Separator);
        entries.Add(new(ShellStrings.Text("LockPC"), Shortcut: "Win+L", Invoke: QuickToggles.Lock));
        entries.Add(new(string.Format(ShellStrings.Text("SystemMenuSignOutUser"), Environment.UserName), Invoke: () =>
            Confirm(ShellStrings.Text("SystemMenuSignOut"),
                string.Format(ShellStrings.Text("SystemMenuSignOutQuestion"), Environment.UserName), () => Power("/l"))));
        return entries;
    }

    private IReadOnlyList<MenuEntry> RecentItems(DateTimeOffset? clearedAt, Action clearRecentItems)
    {
        List<MenuEntry> items = [];
        var shortcuts = ReadRecent(clearedAt);
        AddGroup(ShellStrings.Text("SystemMenuApplications"), RecentKind.App);
        AddGroup(ShellStrings.Text("SystemMenuDocuments"), RecentKind.Document);
        AddGroup(ShellStrings.Text("SystemMenuFolders"), RecentKind.Folder);
        if (items.Count > 0)
            items.Add(MenuEntry.Separator);
        items.Add(new(ShellStrings.Text("OpenRecentFolder"), Enabled: Directory.Exists(RecentFolder), Invoke: () => Open(RecentFolder)));
        items.Add(new(ShellStrings.Text("ClearRecentMenu"), Enabled: shortcuts.Length > 0, Invoke: clearRecentItems));
        return items;

        void AddGroup(string title, RecentKind kind)
        {
            var matching = shortcuts.Where(item => item.Kind == kind).ToArray();
            if (matching.Length == 0)
                return;
            if (items.Count > 0)
                items.Add(MenuEntry.Separator);
            items.Add(new(title, MenuKind.Header));
            foreach (var item in matching)
                items.Add(new(Path.GetFileNameWithoutExtension(item.Path), Invoke: () => Open(item.Path)));
        }
    }

    private (string Path, RecentKind Kind)[] ReadRecent(DateTimeOffset? clearedAt)
    {
        if (string.IsNullOrEmpty(RecentFolder)) return [];
        try
        {
            return new DirectoryInfo(RecentFolder).EnumerateFiles("*.lnk")
                .Where(file => clearedAt is null || file.LastWriteTimeUtc > clearedAt.Value.UtcDateTime)
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .ThenBy(file => file.Name, StringComparer.OrdinalIgnoreCase)
                .Take(12)
                .Select(file => (file.FullName, ReadKind(file.FullName)))
                .ToArray();
        }
        catch (DirectoryNotFoundException) { return []; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            SettingsStore.Log(error);
            return [];
        }
    }

    private enum RecentKind { App, Document, Folder }

    private static RecentKind ReadKind(string path)
    {
        object? link = null;
        try
        {
            link = Activator.CreateInstance(Type.GetTypeFromCLSID(ShellLink, throwOnError: true)!);
            ((IPersistFile)link!).Load(path, 0);
            var target = new StringBuilder(1024);
            if (((IShellLinkPath)link!).GetPath(target, target.Capacity, out var data, 4) < 0)
                return RecentKind.Document;
            if ((data.Attributes & 0x10) != 0)
                return RecentKind.Folder;
            string extension = Path.GetExtension(target.ToString());
            return extension.Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".appref-ms", StringComparison.OrdinalIgnoreCase) ? RecentKind.App : RecentKind.Document;
        }
        catch (COMException) { return RecentKind.Document; }
        finally { if (link is not null) Marshal.FinalReleaseComObject(link); }
    }

    private void OpenQuitPicker()
    {
        var keep = WindowService.Foreground;
        UtilityUi.Show(quitPicker, ShellStrings.Text("QuitAppsTitle"), 620, 415,
            window => QuitAppsFeature.Build(window, keep, () => Open("taskmgr.exe")), value => quitPicker = value);
    }

    private static void Confirm(string operation, string question, Action confirmed)
    {
        var window = OverlayHost.Create(operation, true, 348, 146);
        GlassHost.Apply(window, GlassKind.Acrylic);
        UtilityUi.ApplyTheme(window.Resources);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = UtilityUi.Button(ShellStrings.Text("SystemMenuCancel"), window.Close);
        cancel.IsCancel = true;
        var apply = UtilityUi.Button(operation, () =>
        {
            window.DialogResult = true;
        });
        actions.Children.Add(cancel);
        actions.Children.Add(apply);
        Grid grid = new();
        grid.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var title = new TextBlock { Text = question, FontSize = 17, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Label.Primary");
        grid.Children.Add(title);
        Grid.SetRow(actions, 1);
        grid.Children.Add(actions);
        window.Content = new GlassSurface { Padding = new Thickness(18), Child = grid };
        window.ContentRendered += (_, _) => cancel.Focus();
        if (window.ShowDialog() == true)
            confirmed();
    }

    private static void Sleep()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.AdjustPrivileges | TokenAccessLevels.Query);
            var token = identity.AccessToken;
            if (!LookupPrivilegeValue(null, "SeShutdownPrivilege", out var privilege))
                throw new Win32Exception();
            var enabled = new TokenPrivilege { Count = 1, Id = privilege, Attributes = 2 };
            int size = Marshal.SizeOf<TokenPrivilege>();
            if (!AdjustTokenPrivileges(token, false, in enabled, size, out var previous, out _) || Marshal.GetLastWin32Error() != 0)
                throw new Win32Exception();
            try
            {
                if (!SetSuspendState(false, false, false))
                    throw new Win32Exception();
            }
            finally
            {
                if (previous.Count != 0)
                    AdjustTokenPrivileges(token, false, in previous, size, out _, out _);
            }
        }
        catch (Exception error) when (error is Win32Exception or UnauthorizedAccessException)
        {
            SettingsStore.Log(error);
            DakoDialogs.Show(ShellStrings.Text("SystemMenuSleepFailed"), Program.AppName);
        }
    }

    private static void Power(string arguments) => Open(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), arguments);

    private static void Open(string target, string arguments = "")
    {
        try { Process.Start(new ProcessStartInfo(target, arguments) { UseShellExecute = true })?.Dispose(); }
        catch (Win32Exception error)
        {
            SettingsStore.Log(error);
            DakoDialogs.Show(error.Message, Program.AppName);
        }
    }

    public void Dispose() => quitPicker?.Close();

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkPath
    {
        [PreserveSig]
        int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int count, out LinkFileData data, uint flags);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct LinkFileData
    {
        internal uint Attributes;
        private FILETIME created, accessed, written;
        private uint sizeHigh, sizeLow, reserved0, reserved1;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] private string fileName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] private string alternateFileName;
    }

    // SYSTEM_POWER_CAPABILITIES uses fixed-width fields on all target architectures.
    [StructLayout(LayoutKind.Explicit, Size = 76)]
    private struct PowerCapabilities
    {
        [FieldOffset(3)] internal byte StandbyS1;
        [FieldOffset(4)] internal byte StandbyS2;
        [FieldOffset(5)] internal byte StandbyS3;
        [FieldOffset(20)] internal byte ModernStandby;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid { private uint low; private int high; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenPrivilege { internal uint Count; internal Luid Id; internal uint Attributes; }

    [DllImport("powrprof.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool GetPwrCapabilities(out PowerCapabilities capabilities);

    [DllImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool SetSuspendState(
        [MarshalAs(UnmanagedType.U1)] bool hibernate,
        [MarshalAs(UnmanagedType.U1)] bool force,
        [MarshalAs(UnmanagedType.U1)] bool disableWakeEvents);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool LookupPrivilegeValue(string? system, string name, out Luid privilege);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(SafeAccessTokenHandle token, bool disableAll,
        in TokenPrivilege state, int previousSize, out TokenPrivilege previousState, out int size);
}
