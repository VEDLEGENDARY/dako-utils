using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Dako;

internal interface IScreenshotShareProvider
{
    string Host { get; }
    Task<Uri> CreateLink(Stream png, TimeSpan lifetime, CancellationToken cancellation);
}

internal sealed class HttpsScreenshotShareProvider(Uri endpoint, HttpClient client) : IScreenshotShareProvider
{
    private static readonly HttpClient SharedClient = new(new HttpClientHandler { AllowAutoRedirect = false });

    internal static IScreenshotShareProvider? FromEnvironment() =>
        TrySecureUrl(Environment.GetEnvironmentVariable("DAKO_SHARE_ENDPOINT"), out var url)
            ? new HttpsScreenshotShareProvider(url, SharedClient) : null;

    public string Host => endpoint.IdnHost;

    public async Task<Uri> CreateLink(Stream png, TimeSpan lifetime, CancellationToken cancellation)
    {
        if (lifetime <= TimeSpan.Zero || lifetime > TimeSpan.FromDays(1))
            throw new ArgumentOutOfRangeException(nameof(lifetime));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new StreamContent(png) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        request.Headers.Add("X-Dako-Expires-In", ((int)lifetime.TotalSeconds).ToString(CultureInfo.InvariantCulture));
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(timeout.Token);
        var bytes = new byte[8193];
        var length = await body.ReadAtLeastAsync(bytes, bytes.Length, false, timeout.Token);
        if (length == bytes.Length)
            throw new InvalidDataException("The share provider returned an oversized response.");
        using var json = JsonDocument.Parse(bytes.AsMemory(0, length));
        if (!json.RootElement.TryGetProperty("url", out var link) || !TrySecureUrl(link.GetString(), out var shareUrl) ||
            !json.RootElement.TryGetProperty("expiresAt", out var expiry) || !expiry.TryGetDateTimeOffset(out var expiresAt) ||
            expiresAt <= DateTimeOffset.UtcNow || expiresAt > DateTimeOffset.UtcNow.Add(lifetime))
            throw new InvalidDataException("The share provider did not return a valid expiring HTTPS link.");
        return shareUrl;
    }

    private static bool TrySecureUrl(string? value, out Uri url)
    {
        if (Uri.TryCreate(value, UriKind.Absolute, out var parsed) && parsed.Scheme == Uri.UriSchemeHttps &&
            parsed.UserInfo.Length == 0 && parsed.Host.Length > 0)
        {
            url = parsed;
            return true;
        }
        url = null!;
        return false;
    }
}
