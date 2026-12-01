using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using static Dako.ShellStrings;

namespace Dako;

internal static class LyricsLookup
{
    private const int ResponseLimit = 256 * 1024;
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(12),
        MaxResponseContentBufferSize = ResponseLimit
    };

    internal static FrameworkElement View(Window window, string track, string artist)
    {
        var container = new DockPanel { Margin = (Thickness)window.FindResource("Spacing.16") };
        var heading = UtilityUi.Text(string.IsNullOrWhiteSpace(artist) ? track : $"{track} · {artist}", 20);
        DockPanel.SetDock(heading, Dock.Top);
        container.Children.Add(heading);
        var status = UtilityUi.Text(Text("LyricsLoading"));
        System.Windows.Automation.AutomationProperties.SetLiveSetting(status, System.Windows.Automation.AutomationLiveSetting.Polite);
        DockPanel.SetDock(status, Dock.Top);
        container.Children.Add(status);
        var lyrics = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        System.Windows.Automation.AutomationProperties.SetName(lyrics, Text("LyricsTitle"));
        container.Children.Add(lyrics);
        var lifetime = new CancellationTokenSource();
        window.Closed += (_, _) => { lifetime.Cancel(); lifetime.Dispose(); };
        window.Loaded += async (_, _) =>
        {
            var token = lifetime.Token;
            try
            {
                var result = await Read(track, artist, token);
                if (token.IsCancellationRequested) return;
                lyrics.Text = result ?? string.Empty;
                status.Text = result is null ? Text("LyricsUnavailable") : Text("LyricsProvider");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error) when (error is HttpRequestException or OperationCanceledException or JsonException or IOException)
            {
                if (!token.IsCancellationRequested)
                    status.Text = Text("LyricsUnavailable");
            }
        };
        return container;
    }

    private static async Task<string?> Read(string track, string artist, CancellationToken cancellation)
    {
        if (string.IsNullOrWhiteSpace(track) || string.IsNullOrWhiteSpace(artist))
            return null;
        string query = $"https://lrclib.net/api/search?track_name={Uri.EscapeDataString(track)}&artist_name={Uri.EscapeDataString(artist)}";
        using var request = new HttpRequestMessage(HttpMethod.Get, query);
        request.Headers.UserAgent.ParseAdd("Dako/0.1 (lyrics lookup)");
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellation).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
        using var data = await JsonDocument.ParseAsync(body, cancellationToken: cancellation).ConfigureAwait(false);
        if (data.RootElement.ValueKind == JsonValueKind.Array)
            foreach (var row in data.RootElement.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object ||
                    !row.TryGetProperty("trackName", out var title) || title.ValueKind != JsonValueKind.String ||
                    !row.TryGetProperty("artistName", out var performer) || performer.ValueKind != JsonValueKind.String ||
                    !string.Equals(title.GetString(), track, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(performer.GetString(), artist, StringComparison.OrdinalIgnoreCase) ||
                    !row.TryGetProperty("plainLyrics", out var item) || item.ValueKind != JsonValueKind.String)
                    continue;
                if (item.GetString() is { Length: > 0 } text)
                    return text;
            }
        return null;
    }
}
