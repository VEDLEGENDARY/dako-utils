using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text;

namespace Dako;

internal sealed record AppSettings
{
    public Motion.MotionLevel MotionLevel { get; init; }
    public string? FfmpegPath { get; init; }
    public int Version { get; init; } = 1;
    public bool FirstRunCompleted { get; init; }
    public FirstRunDraft? SetupDraft { get; init; }
    public string? SetupLanguage { get; init; }
    public string? LastWhatsNewVersion { get; init; }
    public bool Compact { get; init; }
    public string TrayPanelCardOrder { get; init; } = string.Empty;
    public bool RoundedGlass { get; init; }
    public bool UseBlueAccent { get; init; }
    public DateTimeOffset? RecentItemsClearedAt { get; init; }
    public MenuBarPreferences MenuBar { get; init; } = new();
    public int ClipboardRetentionDays { get; init; }
    public List<string> QuickPanelFavorites { get; init; } = [];
    public List<RadialProfile> RadialProfiles { get; init; } = [];
    public Guid? ActiveRadialProfile { get; init; }
    public List<CommandShortcut> CommandShortcuts { get; init; } = [];
    public bool CommandBarCompact { get; init; }
    public int MonitorVolumeStep { get; init; } = 5;
    public int MonitorVolumeMinimum { get; init; }
    public int MonitorVolumeMaximum { get; init; } = 100;
    public int DisplayBrightnessStep { get; init; } = 10;
    public string? PreferredBrightnessDisplay { get; init; }
    public bool BluetoothOffDuringSleep { get; init; }
    public AwakeCondition KeepAwakeCondition { get; init; }
    public string? KeepAwakeAppPath { get; init; }
    public int KeepAwakeCustomMinutes { get; init; } = 45;
    public int KeepAwakeLastMinutes { get; init; }
    public int KeepAwakeBatteryMinimum { get; init; } = 25;
    public bool KeepAwakeDisplayOn { get; init; }
    public List<CleanupLocation> CleanupLocations { get; init; } = [];
    public int ClipboardClearMinutes { get; init; }
    public bool ClipboardClearOnLock { get; init; }
    public bool CleanClipboardHistoryLinks { get; init; }
    public List<ScratchNote> ScratchNotes { get; init; } = [];
    public List<ShelfItem> ShelfItems { get; init; } = [];
    public bool ShelfShowDropZone { get; init; }
    public InputPreferences Input { get; init; } = new();
    public Dictionary<string, HotkeyChord> Shortcuts { get; init; } = new();
    public List<TextSnippet> TextSnippets { get; init; } = [];
    public HashSet<string> SnippetApps { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public bool MonitorTrayCpu { get; init; }
    public TrayMetric? MonitorTrayMetric { get; init; }
    public bool MonitorAlerts { get; init; }
    public NetworkSpeedUnit NetworkSpeedUnit { get; init; }
    public bool MonitorGraphScale { get; init; } = true;
    public List<string> AudioFavorites { get; init; } = [];
    public List<string> AudioDevicePriority { get; init; } = [];
    public bool AccessoryNotices { get; init; }
    public bool LowerVolumeOnHeadphoneDisconnect { get; init; }
    public int HeadphoneDisconnectVolume { get; init; } = 30;
    public int MonitorCpuAlertPercent { get; init; } = 90;
    public int MonitorMemoryAlertPercent { get; init; } = 90;
    public int MonitorDiskAlertGiB { get; init; } = 5;
    public int MonitorBatteryAlertPercent { get; init; } = 15;
    public bool RunAtStartup { get; init; }
    public bool SwitcherTakeover { get; init; } = true;
    public bool SwitcherSimple { get; init; }
    public bool WindowEdgeSnap { get; init; }
    public string? IslandDisplay { get; init; }
    public string? IslandCalendarFile { get; init; }
    public bool IslandCalendarCountdown { get; init; }
    public bool IslandCalendarTimeLeft { get; init; }
    public Dictionary<string, DateTime> IslandCalendarCountdownChoices { get; init; } = new(StringComparer.Ordinal);
    private readonly int islandCalendarLeadMinutes = Dako.IslandCalendarCountdown.DefaultLeadMinutes;
    public int IslandCalendarLeadMinutes
    {
        get => islandCalendarLeadMinutes;
        init => islandCalendarLeadMinutes = Math.Clamp(value, Dako.IslandCalendarCountdown.MinLeadMinutes, Dako.IslandCalendarCountdown.MaxLeadMinutes);
    }
    public string? IslandDownloadsFolder { get; init; }
    public string? IslandCameraDevice { get; init; }
    public int IslandTimerMinutes { get; init; } = 15;
    public int IslandPomodoroFocusMinutes { get; init; } = 25;
    public int IslandPomodoroShortBreakMinutes { get; init; } = 5;
    public int IslandPomodoroLongBreakMinutes { get; init; } = 15;
    public int IslandPomodoroLongBreakInterval { get; init; } = 4;
    public int IslandPomodoroTotalSessions { get; init; } = 4;
    public int IslandHoverMilliseconds { get; init; } = 250;
    public int IslandCloseMilliseconds { get; init; } = 180;
    public bool IslandCompact { get; init; }
    public bool IslandAttachedNotch { get; init; }
    public bool IslandTopBar { get; init; } = true;
    public bool WindowsKeySystemMenu { get; init; } = true;
    public bool IslandBrightnessEnabled { get; init; }
    public string IslandControlOrder { get; init; } = string.Empty;
    public string IslandHiddenControls { get; init; } = IslandControls.DefaultHidden;
    public bool IslandShowCodexActivity { get; init; }
    public bool IslandShowLiveAgents { get; init; } = true;
    public bool IslandShowClaudeActivity { get; init; }
    public bool IslandShowCopilotActivity { get; init; }
    public bool IslandShowOpenCodeActivity { get; init; }
    public bool IslandShowKeepAwakeActivity { get; init; }
    public bool IslandLiveSpectrum { get; init; }
    public bool IslandLyricsEnabled { get; init; }
    public bool IslandShowMascot { get; init; }
    public HashSet<string> ProtectedApps { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> AutoQuitApps { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public bool QuitProtectionHold { get; init; }
    public CloseConfirmationMode? QuitProtectionDefaultMode { get; init; }
    public Dictionary<string, CloseConfirmationMode> QuitProtectionAppModes { get; init; } = new();
    public HashSet<string> InstalledFeatures { get; init; } = new(StringComparer.Ordinal) { DynamicIslandFeature.Id };
}

internal sealed class SettingsStore(string? settingsPath = null, string? sharedSettingsPath = null)
{
    internal static readonly string? TestProfile = ProfileDirectory();
    internal static readonly string DirectoryPath = TestProfile ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Program.AppName);
    internal static readonly string LocalDirectoryPath = TestProfile ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Program.AppName);
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    internal string SettingsPath { get; } = settingsPath ?? Path.Combine(DirectoryPath, "settings.json");
    private readonly string? sharedPath = sharedSettingsPath ?? Environment.GetEnvironmentVariable("DAKO_SHARED_SETTINGS");
    private readonly ContentStore content = new(Path.ChangeExtension(settingsPath ?? Path.Combine(DirectoryPath, "settings.json"), ".content.json"));
    private JsonObject? lastPreferences;
    private JsonObject? loadedPreferences;
    private bool? preferencesLoaded;
    internal Exception? ContentLoadError { get; private set; }
    internal bool CanRestoreContentBackup => preferencesLoaded == true && ContentLoadError is not null && content.CanRestoreBackup;
    private readonly HashSet<string> managed = new(StringComparer.Ordinal);
    private JsonObject? effective;
    private AppSettings local = new();
    internal string? SharedStatus { get; private set; }

    private static string? ProfileDirectory()
    {
        var path = Environment.GetEnvironmentVariable("DAKO_TEST_PROFILE");
        return !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path)
            ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) : null;
    }

    internal AppSettings Load()
    {
        managed.Clear();
        effective = null;
        SharedStatus = null;
        local = new();
        preferencesLoaded = false;
        ContentLoadError = null;
        lastPreferences = null;
        JsonObject preferences;
        try { preferences = ReadObject(SettingsPath); }
        catch (FileNotFoundException) { preferences = new(); }
        catch (DirectoryNotFoundException) { preferences = new(); }
        var withContent = (JsonObject)preferences.DeepClone();
        try
        {
            content.ReadInto(withContent);
            local = Decode(withContent);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException
            or InvalidOperationException or FormatException or ArgumentException)
        {
            ContentLoadError = error;
            Log(error);
            local = Decode((JsonObject)preferences.DeepClone());
        }
        if (!ContentStore.ContentKeys.Any(preferences.ContainsKey) && preferences["Version"]?.GetValue<int>() == 1)
            lastPreferences = preferences;
        loadedPreferences = preferences;
        preferencesLoaded = true;
        if (string.IsNullOrWhiteSpace(sharedPath))
            return local;
        try
        {
            if (!Path.IsPathFullyQualified(sharedPath) || IsSharedPath(SettingsPath))
                throw new InvalidDataException("Choose an absolute path distinct from the local settings file.");
            var overlay = JsonNode.Parse(File.ReadAllText(sharedPath)) as JsonObject
                ?? throw new InvalidDataException("Expected a shared settings object.");
            var version = overlay["Version"]?.GetValue<int>() ?? 1;
            if (version != 1)
                throw new InvalidDataException("Unsupported shared settings version.");

            var combined = AsJson(local);
            foreach (var (key, value) in overlay)
            {
                // Shared files from earlier releases can still contain the retired Dock preferences.
                if (key is "Version" or "DockClick" or "DockAppClicks" or "DockDisplay" or "DockEdge" or "DockAutoHide" or "DockPinnedApps")
                    continue;
                if (!combined.ContainsKey(key) || key == nameof(AppSettings.RunAtStartup))
                    throw new InvalidDataException($"'{key}' is unavailable in shared settings.");
                combined[key] = value?.DeepClone();
                managed.Add(key);
            }

            var settings = Decode(combined);
            effective = AsJson(settings);
            SharedStatus = managed.Count == 0 ? "The shared file contains no settings." :
                $"Read-only shared settings: {string.Join(", ", managed.Order())}";
            return settings;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
            or InvalidOperationException or FormatException or ArgumentException or InvalidDataException)
        {
            managed.Clear();
            effective = null;
            SharedStatus = $"Shared settings could not be loaded. Using local settings. {error.Message}";
            return local;
        }
    }

    internal static AppSettings Read(string path)
    {
        return Decode(ReadObject(path));
    }

    private static JsonObject ReadObject(string path) => JsonNode.Parse(File.ReadAllBytes(path)) as JsonObject
        ?? throw new InvalidDataException("Expected a settings object.");

    private static AppSettings Decode(JsonObject json)
    {
        var version = json["Version"]?.GetValue<int>() ?? 0;
        if (version is < 0 or > 1)
            throw new InvalidDataException("Unsupported settings version.");

        json["Version"] = 1;
        var settings = json.Deserialize<AppSettings>(Options)
            ?? throw new InvalidDataException("Settings could not be read.");
        if (settings.InstalledFeatures is null)
            throw new InvalidDataException("Installed features must be a list.");
        settings.InstalledFeatures.Remove("floating-dock");
        if (settings.AudioFavorites is null || settings.AudioDevicePriority is null || settings.AudioDevicePriority.Count > 64)
            throw new InvalidDataException("Audio favorites must be a list.");
        if (settings.IslandCalendarCountdownChoices is null)
            settings = settings with { IslandCalendarCountdownChoices = new(StringComparer.Ordinal) };
        if (settings.FfmpegPath is { } encoder && (string.IsNullOrWhiteSpace(encoder) || !Path.IsPathFullyQualified(encoder) ||
            !string.Equals(Path.GetExtension(encoder), ".exe", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Choose an absolute FFmpeg executable path.");
        if (settings.ProtectedApps is null || settings.AutoQuitApps is null || settings.QuitProtectionAppModes is null ||
            settings.QuitProtectionDefaultMode is { } mode && !Enum.IsDefined(mode) ||
            settings.QuitProtectionAppModes.Any(entry => string.IsNullOrWhiteSpace(entry.Key) || !Enum.IsDefined(entry.Value)))
            throw new InvalidDataException("Invalid close confirmation preferences.");
        if (settings.MonitorTrayMetric is { } metric && !Enum.IsDefined(metric))
            throw new InvalidDataException("Invalid system tray gauge.");
        if (!Enum.IsDefined(settings.NetworkSpeedUnit))
            throw new InvalidDataException("Invalid network speed unit.");
        if (settings.HeadphoneDisconnectVolume is < 0 or > 100 || settings.MonitorCpuAlertPercent is < 50 or > 100 ||
            settings.MonitorMemoryAlertPercent is < 50 or > 100 || settings.MonitorDiskAlertGiB is < 1 or > 100 ||
            settings.MonitorBatteryAlertPercent is < 5 or > 50)
            throw new InvalidDataException("Invalid audio cap or system alert threshold.");
        if (!Enum.IsDefined(settings.KeepAwakeCondition) || settings.KeepAwakeAppPath is { } awakePath &&
            (!Path.IsPathFullyQualified(awakePath) || !string.Equals(Path.GetExtension(awakePath), ".exe", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Invalid Keep Awake condition.");
        if (settings.KeepAwakeCustomMinutes is < 1 or > 720 || settings.KeepAwakeLastMinutes is < 0 or > 720 ||
            settings.KeepAwakeBatteryMinimum is < 5 or > 95 ||
            settings.DisplayBrightnessStep is < 1 or > 50)
            throw new InvalidDataException("Invalid power or brightness preference.");
        if (settings.CleanupLocations is null || settings.CleanupLocations.Count > 20 ||
            settings.CleanupLocations.Any(location => location is null || !location.Valid) ||
            settings.CleanupLocations.Select(location => location.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() != settings.CleanupLocations.Count)
            throw new InvalidDataException("Invalid Cleaner locations.");
        if (settings.MonitorVolumeStep is < 1 or > 100 || settings.MonitorVolumeMinimum is < 0 or > 100
            || settings.MonitorVolumeMaximum is < 0 or > 100 || settings.MonitorVolumeMinimum > settings.MonitorVolumeMaximum)
            throw new InvalidDataException("Invalid monitor speaker volume limits.");
        if (settings.IslandTimerMinutes is < 1 or > 180 || settings.IslandPomodoroFocusMinutes is < 1 or > 180)
            throw new InvalidDataException("Timer minutes must be between 1 and 180.");
        if (settings.IslandPomodoroShortBreakMinutes is < 1 or > 60 ||
            settings.IslandPomodoroLongBreakMinutes is < 1 or > 60 ||
            settings.IslandPomodoroLongBreakInterval is < 1 or > 24 ||
            settings.IslandPomodoroTotalSessions is < 1 or > 24)
            throw new InvalidDataException("Invalid Pomodoro break or session preference.");
        if (settings.IslandHoverMilliseconds is < 100 or > 1000 || settings.IslandCloseMilliseconds is < 100 or > 2000)
            throw new InvalidDataException("Invalid Dynamic Island hover or close delay.");
        if (settings.IslandControlOrder is null || settings.IslandHiddenControls is null ||
            settings.IslandControlOrder.Length > 1024 || settings.IslandHiddenControls.Length > 1024)
            throw new InvalidDataException("Invalid Dynamic Island control preferences.");
        if (settings.Input is null || settings.Input.ExcludedApps is null || settings.Input.FastScrollMultiplier is < 2 or > 15 ||
            settings.Input.ClickDebounceMilliseconds is < 0 or > 150 || settings.Input.KeyDebounceMilliseconds is < 0 or > 150 ||
            settings.Input.SmoothScrollDelayMilliseconds is < 8 or > 80 ||
            settings.Input.FocusMouseDelayMilliseconds is < 0 or > 2000 ||
            !Enum.IsDefined(settings.Input.FirstSideButton) || !Enum.IsDefined(settings.Input.SecondSideButton))
            throw new InvalidDataException("Invalid input preferences.");
        if (settings.TextSnippets is null || settings.SnippetApps is null ||
            settings.TextSnippets.Any(item => item is null || !TextSnippet.ValidTrigger(item.Trigger)
                || string.IsNullOrWhiteSpace(item.Text) || item.Text.Length > 16384 || item.Text.Contains('\0'))
            || settings.TextSnippets.Select(item => item.Trigger).Distinct(StringComparer.OrdinalIgnoreCase).Count() != settings.TextSnippets.Count)
            throw new InvalidDataException("Invalid snippet library.");
        if (settings.Shortcuts is null || settings.Shortcuts.Values.Any(chord => chord is null || !chord.Valid))
            throw new InvalidDataException("Invalid keyboard shortcut.");
        if (settings.ClipboardRetentionDays is not (0 or 1 or 7 or 30 or 90) || settings.QuickPanelFavorites is null
            || settings.QuickPanelFavorites.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("Invalid clipboard retention or Quick Panel favorites.");
        if (settings.CommandShortcuts is null || settings.CommandShortcuts.Count > 100 ||
            settings.CommandShortcuts.Any(item => item is null || string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 80 ||
                item.Name.Any(char.IsControl) || !CommandShortcut.ValidTarget(item.Target)) ||
            settings.CommandShortcuts.Select(item => item.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != settings.CommandShortcuts.Count)
            throw new InvalidDataException("Invalid Command Bar shortcut list.");
        if (!RadialProfiles.Valid(settings))
            throw new InvalidDataException("Invalid radial menu profiles.");
        if (settings.ClipboardClearMinutes is not (0 or 1 or 5 or 15 or 30 or 60) || settings.ScratchNotes is null
            || settings.ShelfItems is null || settings.ScratchNotes.Any(note => note?.Title is null || note.Body is null)
            || settings.ShelfItems.Any(item => item is null || (item.Files is not { Length: > 0 } && item.Text is null)))
            throw new InvalidDataException("Invalid clipboard, note, or shelf settings.");
        return settings;
    }

    private static JsonObject AsJson(AppSettings settings) => JsonSerializer.SerializeToNode(settings, Options)!.AsObject();

    internal AppSettings LocalSettingsFor(AppSettings settings)
    {
        if (effective is null || managed.Count == 0)
            return settings;
        var candidate = AsJson(settings);
        var original = AsJson(local);
        foreach (var key in managed)
        {
            if (!JsonNode.DeepEquals(candidate[key], effective[key]))
                throw new InvalidOperationException($"'{key}' is controlled by the shared settings file.");
            candidate[key] = original[key]?.DeepClone();
        }
        return Decode(candidate);
    }

    internal AppSettings ApplyShared(AppSettings settings)
    {
        if (effective is null)
            return settings;
        var candidate = AsJson(settings);
        foreach (var key in managed)
            candidate[key] = effective[key]?.DeepClone();
        return Decode(candidate);
    }

    private bool IsSharedPath(string path) => !string.IsNullOrWhiteSpace(sharedPath) &&
        Path.IsPathFullyQualified(sharedPath) && string.Equals(Path.GetFullPath(path), Path.GetFullPath(sharedPath),
            StringComparison.OrdinalIgnoreCase);

    internal void ValidateWritePath()
    {
        if (IsSharedPath(SettingsPath) || IsSharedPath(Path.ChangeExtension(SettingsPath, ".content.json")) ||
            IsSharedPath(content.BackupPath))
            throw new InvalidOperationException("The shared settings file is read-only.");
    }

    internal AppSettings RestoreContentBackup()
    {
        ValidateWritePath();
        if (!CanRestoreContentBackup)
            throw new InvalidOperationException("The content backup can only be restored when the content file is missing.");
        content.RestoreBackup((JsonObject)loadedPreferences!.DeepClone(), combined => Decode(combined));
        return Load();
    }

    internal void Persist(AppSettings next)
    {
        ValidateWritePath();
        if (preferencesLoaded is null)
            Load();
        if (preferencesLoaded != true)
            throw new InvalidOperationException("Settings cannot be saved until the local settings file loads successfully.");
        var preferences = AsJson(next);
        var contentChanged = false;
        if (ContentLoadError is null)
            content.SaveAndRemoveFrom(preferences);
        else
        {
            var fallback = AsJson(local);
            foreach (var key in ContentStore.ContentKeys)
            {
                contentChanged |= !JsonNode.DeepEquals(preferences[key], fallback[key]);
                preferences.Remove(key);
                if (loadedPreferences!.TryGetPropertyValue(key, out var original))
                    preferences[key] = original?.DeepClone();
            }
        }
        if (!JsonNode.DeepEquals(preferences, lastPreferences))
        {
            AtomicFile.Write(SettingsPath, JsonSerializer.SerializeToUtf8Bytes(preferences, Options));
            lastPreferences = preferences;
        }
        if (contentChanged)
            throw new InvalidOperationException("Notes, snippets and shelf items could not be saved because user content failed to load.");
    }

    internal void Export(string path, AppSettings settings)
    {
        if (IsSharedPath(path))
            throw new InvalidOperationException("The shared settings file is read-only.");
        Write(path, LocalSettingsFor(settings));
    }

    internal static void Write(string path, AppSettings settings)
    {
        AtomicFile.Write(path, JsonSerializer.SerializeToUtf8Bytes(settings, Options));
    }

    private static readonly RotatingLog DebugLog = new(Path.Combine(DirectoryPath, "dako.log"), 512 * 1024);

    internal static void Log(Exception error)
    {
        try
        {
            var message = error.Message;
            if (message.Length > 8192)
                message = message[..8192];
            var line = Encoding.UTF8.GetBytes($"{DateTimeOffset.Now:O} {error.GetType().Name}: {message}{Environment.NewLine}");
            DebugLog.Append(line);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
