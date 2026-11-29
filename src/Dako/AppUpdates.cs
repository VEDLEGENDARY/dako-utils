using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Dako;

internal static class AppUpdates
{
    private const int MaximumFeedBytes = 8192;
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(12),
        MaxResponseContentBufferSize = MaximumFeedBytes
    };

    internal static Version CurrentVersion { get; } = typeof(AppUpdates).Assembly.GetName().Version ?? new Version(0, 0, 0);

    internal static async Task<(Version Version, Uri Page)?> Check(string address, CancellationToken cancel)
    {
        if (!TryHttps(address, out var feed))
            throw new InvalidDataException("The release feed must use an HTTPS URL.");
        using var response = await Client.GetAsync(feed, cancel);
        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync(cancel);
        using var json = JsonDocument.Parse(bytes);
        if (json.RootElement.ValueKind != JsonValueKind.Object ||
            !json.RootElement.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.String ||
            !Version.TryParse(version.GetString(), out var candidate) || candidate.Build < 0 || candidate.Revision >= 0 ||
            !json.RootElement.TryGetProperty("releasePage", out var page) || page.ValueKind != JsonValueKind.String ||
            !TryHttps(page.GetString(), out var releasePage))
            throw new InvalidDataException("The release feed has an invalid version or release page.");

        var installed = new Version(CurrentVersion.Major, CurrentVersion.Minor, Math.Max(0, CurrentVersion.Build));
        return candidate > installed ? (candidate, releasePage) : null;
    }

    private static bool TryHttps(string? value, out Uri uri)
    {
        if (Uri.TryCreate(value, UriKind.Absolute, out var parsed) && parsed.Scheme == Uri.UriSchemeHttps &&
            parsed.Host.Length > 0 && parsed.UserInfo.Length == 0)
        {
            uri = parsed;
            return true;
        }
        uri = null!;
        return false;
    }
}
