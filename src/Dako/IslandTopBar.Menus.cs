using System;
using Dako.Motion;
using Dako.Controls;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Dako.ControlCenter;
using Dako.Material;
using Dako.MenuBar;
using Dako.NotificationCenter;
using Dako.Menus;
using Windows.Networking.Connectivity;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;
using Rectangle = System.Drawing.Rectangle;
using Forms = System.Windows.Forms;
using static Dako.ShellStrings;

namespace Dako;

internal sealed partial class IslandTopBar
{
    private void ShowOverflow()
    {
        var target = WindowService.Foreground;
        RefreshForeground(target);
        var entries = new List<MenuEntry>();
        if (WindowService.IsApplicationWindow(target))
        {
            entries.Add(new MenuEntry(application.Text, Submenu: BuildAppMenu(target, NativeRoots(target))));
            if (standardMenus)
            {
                entries.Add(new MenuEntry(Text("TopBarEdit"), Submenu: AppMenuModel.StandardEdit(target)));
                entries.Add(new MenuEntry(Text("TopBarView"), Submenu: AppMenuModel.StandardView(target)));
            }
            else
                entries.AddRange(NativeRoots(target));
            entries.Add(new MenuEntry(Text("TopBarWindow"), Submenu: WindowMenu.Build(target, windowTiling)));
        }
        entries.Add(new MenuEntry(ShellStrings.Text("TopBarOpenFiles"), Invoke: () => Open("explorer.exe")));
        ShowBarMenu(overflowButton, entries);
    }

    private void OpenAppMenu()
    {
        notificationCenter.Close();
        var target = WindowService.Foreground;
        if (!WindowService.IsApplicationWindow(target))
            return;
        RefreshForeground(target);
        ShowBarMenu(appMenuButton, BuildAppMenu(target, NativeRoots(target)));
    }

    private IReadOnlyList<MenuEntry> BuildAppMenu(IntPtr target, IReadOnlyList<MenuEntry> native) =>
        appMenu.Build(target, application.Text, native, configured ?? new AppSettings());

    private IReadOnlyList<MenuEntry> NativeRoots(IntPtr target)
    {
        if (target != nativeMenuOwner) return [];
        if (nativeMenuGroups.Length == 0)
            return uiaMenuOwner == target ? uiaMenuRoots : [];
        return nativeMenuGroups.Select(group => new MenuEntry(group.Caption, Enabled: group.Enabled,
            Submenu: BarMenuEntries.Native(target, group))).ToArray();
    }

    private void OpenWindowMenu() =>
        ShowBarMenu(windowMenuButton, WindowMenu.Build(WindowService.Foreground, windowTiling));

    private void OpenHelpMenu() => ShowBarMenu(helpMenuButton, [new(Text("TopBarSearchMenus"), Invoke: OpenHelpSearch)]);

    private void OpenHelpSearch()
    {
        notificationCenter.Close();
        var target = WindowService.Foreground;
        if (!WindowService.IsApplicationWindow(target))
            return;
        menuHost.Close();
        var native = NativeRoots(target);
        var appRoots = standardMenus
            ? new MenuEntry[]
            {
                new(Text("TopBarEdit"), Submenu: AppMenuModel.StandardEdit(target)),
                new(Text("TopBarView"), Submenu: AppMenuModel.StandardView(target))
            }
            : native;
        helpSearch.Toggle(helpMenuButton, target, [
            new(application.Text, Submenu: BuildAppMenu(target, native)),
            .. appRoots,
            new(Text("TopBarWindow"), Submenu: WindowMenu.Build(target, windowTiling))
        ]);
    }

    private void RefreshNativeMenus(IntPtr foreground)
    {
        IntPtr root = foreground != IntPtr.Zero ? NativeAppMenu.ForWindow(foreground) : IntPtr.Zero;
        if (nativeMenuOwner != foreground || root != IntPtr.Zero && uiaMenuOwner != IntPtr.Zero)
            InvalidateUiaMenus();
        nativeMenuOwner = foreground;
        if (foreground != IntPtr.Zero && root == IntPtr.Zero && uiaMenuOwner == IntPtr.Zero && window.IsVisible)
        {
            uiaMenuOwner = foreground;
            _ = ReadUiaMenus(foreground, ++uiaRequest);
        }
        NativeAppMenuItem[] groups = root == IntPtr.Zero ? [] : NativeAppMenu.Items(root)
            .Where(item => item.Submenu != IntPtr.Zero && !string.IsNullOrWhiteSpace(item.Caption)).Take(40).ToArray();
        bool hasApp = foreground != IntPtr.Zero;
        windowMenuButton.IsEnabled = helpMenuButton.IsEnabled = hasApp;
        bool useStandardMenus = hasApp && root == IntPtr.Zero && uiaMenuRoots.Count == 0;
        if (!uiaLayoutDirty && nativeMenuGroups.SequenceEqual(groups) && standardMenus == useStandardMenus)
            return;

        uiaLayoutDirty = false;
        nativeMenuGroups = groups;
        standardMenus = useStandardMenus;
        if (menuTitles.Count > 2) menuTitles.RemoveRange(2, menuTitles.Count - 2);
        var controls = new List<UIElement> { systemButton, appMenuButton };
        foreach (var group in groups)
        {
            var caption = group.Caption;
            var button = Button(caption, caption, null);
            button.IsEnabled = group.Enabled;
            button.Click += (_, _) => OpenNativeMenu(button, group);
            RegisterMenuTitle(button, () => OpenNativeMenu(button, group));
            controls.Add(button);
        }
        foreach (var group in uiaMenuRoots)
        {
            if (group.Title is not { Length: > 0 } caption || group.Submenu is not { Count: > 0 } children)
                continue;
            AddStandardTitle(caption, owner =>
                owner == uiaMenuOwner && group.StillValid?.Invoke() != false ? children : []);
        }
        if (standardMenus)
        {
            AddStandardTitle(Text("TopBarEdit"), AppMenuModel.StandardEdit);
            AddStandardTitle(Text("TopBarView"), AppMenuModel.StandardView);
        }
        controls.Add(windowMenuButton);
        controls.Add(helpMenuButton);
        menuTitles.Add((windowMenuButton, OpenWindowMenu));
        menuTitles.Add((helpMenuButton, OpenHelpMenu));
        if (groups.Length == 0 && uiaMenuRoots.Count == 0)
            controls.Add(explorerButton);
        controls.Add(overflowButton);
        UIElement[] first = [systemButton, overflowButton, appMenuButton, windowMenuButton, helpMenuButton];
        appSlot.SetItems(controls.ToArray(), [.. first, .. controls.Except(first)]);

        void AddStandardTitle(string title, Func<IntPtr, IReadOnlyList<MenuEntry>> entries)
        {
            var button = Button(title, title, null);
            void OpenMenu() => ShowBarMenu(button, entries(WindowService.Foreground));
            button.Click += (_, _) => OpenMenu();
            RegisterMenuTitle(button, OpenMenu);
            controls.Add(button);
        }
    }

    private async System.Threading.Tasks.Task ReadUiaMenus(IntPtr owner, int request)
    {
        var groups = await uiaMenuProvider.ReadAsync(owner);
        if (request != uiaRequest || !window.IsVisible || WindowService.Foreground != owner ||
            NativeAppMenu.ForWindow(owner) != IntPtr.Zero || groups.Count == 0)
            return;

        uiaMenuRoots = groups;
        uiaLayoutDirty = true;
        if (!menuHost.IsOpen && !helpSearch.IsOpen && !notificationCenter.IsOpen)
            RefreshNativeMenus(owner);
    }

    private void InvalidateUiaMenus()
    {
        if (uiaMenuRoots.Count != 0) uiaLayoutDirty = true;
        uiaMenuRoots = [];
        uiaMenuOwner = IntPtr.Zero;
        uiaRequest++;
        uiaMenuProvider.Invalidate();
    }

    private void OpenNativeMenu(Button placement, NativeAppMenuItem group) =>
        ShowBarMenu(placement, BarMenuEntries.Native(nativeMenuOwner, group, initialize: true));

    private void ShowBarMenu(Button placement, IReadOnlyList<MenuEntry> entries)
    {
        if (menuHost.Anchor == placement)
            menuHost.Close();
        else
            menuHost.Show(placement, entries, menuInput);
    }

    internal void SetMenuInput(InputHookService? input)
    {
        if (menuInput == input) return;
        menuTap = null;
        menuSubscription?.Dispose();
        menuSubscription = null;
        menuInput = input;
        if (input is null)
        {
            menuHost.Close();
            return;
        }
        var tap = menuTap = new WindowsMenuTap();
        try
        {
            menuSubscription = input.Subscribe(key =>
            {
                if (menuTap != tap || !tap.Released(key, InputInjection.Held, Environment.TickCount64) ||
                    !InputInjection.FinishMenuTap((ushort)key.Code))
                    return false;
                window.Dispatcher.BeginInvoke(() =>
                {
                    if (menuTap == tap && window.IsVisible) ToggleSystemMenu(true);
                }, DispatcherPriority.Input);
                return true;
            }, tap.Mouse);
        }
        catch (Win32Exception error) { SettingsStore.Log(error); }
    }

    private void ToggleSystemMenu(bool keyboard)
    {
        notificationCenter.Close();
        if (!systemButton.IsVisible)
            return;
        if (menuHost.IsOpen && menuHost.Anchor == systemButton)
        {
            menuHost.Close();
            return;
        }

        menuHost.Show(systemButton, systemMenu.Build(showSettings, configured?.RecentItemsClearedAt, ClearRecentItems), menuInput, keyboard);
    }

    private static string NotificationCenterTitle =>
        ShellStrings.Text("IslandNotifications") + " · " + ShellStrings.Text("IslandCalendar");
}
