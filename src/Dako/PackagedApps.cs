using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Dako;

internal static class PackagedApps
{
    internal static List<QuickAction> Find()
    {
        var apps = new List<QuickAction>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        object? shell = null;
        object? folder = null;
        object? entries = null;
        try
        {
            if (Type.GetTypeFromProgID("Shell.Application") is not { } shellType)
                return apps;
            shell = Activator.CreateInstance(shellType);
            folder = ((dynamic)shell!).NameSpace("shell:AppsFolder");
            if (folder is null)
                return apps;
            entries = ((dynamic)folder).Items();
            int count = ((dynamic)entries!).Count;
            for (int index = 0; index < count; index++)
            {
                object? entry = ((dynamic)entries!).Item(index);
                if (entry is null)
                    continue;
                try
                {
                    dynamic item = entry;
                    if (item.Path is string id && id.Contains('!') &&
                        item.ExtendedProperty("System.AppUserModel.PackageFamilyName") is string family &&
                        family.Length > 0 && id.StartsWith(family + "!", StringComparison.OrdinalIgnoreCase) &&
                        item.Name is string name && !string.IsNullOrWhiteSpace(name) && seen.Add(id))
                        apps.Add(new("App · " + name, () => UtilityUi.ShellOpen(@"shell:AppsFolder\" + id),
                            id, QuickCategory.Apps));
                }
                finally { Release(entry); }
            }
        }
        catch (COMException error) { SettingsStore.Log(error); }
        finally
        {
            Release(entries);
            Release(folder);
            Release(shell);
        }
        return apps;
    }

    private static void Release(object? value)
    {
        if (value is not null && Marshal.IsComObject(value))
            Marshal.ReleaseComObject(value);
    }
}
