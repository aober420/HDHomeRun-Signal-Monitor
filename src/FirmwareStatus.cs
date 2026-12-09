using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SignalMonitor;

public static class FirmwareStatus
{
    private const string ChangelogUrl = "https://www.silicondust.com/support/downloads/firmware-changelog.html";
    private static readonly HttpClient NotesClient = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All
    })
    {
        Timeout = TimeSpan.FromSeconds(5),
        MaxResponseContentBufferSize = 512 * 1024
    };
    private static readonly SemaphoreSlim NotesLock = new(1);
    private static readonly Regex VersionFormat = new(@"\A[0-9]{8}[a-z0-9.-]{0,16}\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ReleaseHeading = new(
        @"<h[2-6]\b[^>]*>\s*Release\s+([0-9]{8}[a-z0-9.-]{0,16})\s*:?\s*</h[2-6]>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex NoteItem = new(
        @"<li\b[^>]*>(.*?)(</li\s*>|<ul\b[^>]*>|<ol\b[^>]*>)",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex HtmlTag = new("<[^>]*>", RegexOptions.NonBacktracking);
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.NonBacktracking);
    private static IReadOnlyDictionary<string, FirmwareNote[]> cachedNotes = new Dictionary<string, FirmwareNote[]>();
    private static DateTimeOffset refreshNotesAfter;

    public static async Task<FirmwareDevice[]> ReadDevicesAsync(
        IEnumerable<string> addresses, HttpClient client, CancellationToken cancellationToken)
    {
        var devices = await Task.WhenAll(addresses.Select(address => ReadDeviceAsync(address, client, cancellationToken)));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return devices.Where(device => device.DeviceId is null || seen.Add(device.DeviceId)).ToArray();
    }

    public static async Task<FirmwareDevice> ReadDeviceAsync(string address, HttpClient client, CancellationToken cancellationToken)
    {
        if (!TunerConnection.TryGetUri(address, out var uri))
            return new("Invalid tuner address", null, null, null, null, "Use a tuner address without a path or credentials.");

        try
        {
            using var response = await client.GetAsync(new Uri(uri, "discover.json"), cancellationToken);
            response.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new JsonException();

            var name = ReadText(root, "FriendlyName");
            var model = ReadText(root, "ModelNumber");
            var installed = ReadText(root, "FirmwareVersion");
            var offered = ReadText(root, "UpgradeAvailable");
            if (installed is null)
                return new(uri.Authority, name, model, null, null, "The tuner did not report its firmware version.");

            // An offered version comes from the device. A changelog entry alone doesn't imply model compatibility.
            var hasUpdate = TryReadVersionDate(installed, out var installedDate)
                && TryReadVersionDate(offered, out var offeredDate)
                && offeredDate >= installedDate
                && !installed.Equals(offered, StringComparison.OrdinalIgnoreCase);
            var deviceId = ReadText(root, "DeviceID");
            if (deviceId is not { Length: 8 } || !deviceId.All(Uri.IsHexDigit))
                deviceId = null;

            // Link to the configured device, never to a URL supplied by the discovery response.
            return new(uri.Authority, name, model, installed, hasUpdate ? offered : null, null,
                UpdatePageUrl: hasUpdate ? uri.AbsoluteUri : null, DeviceId: deviceId);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(uri.Authority, null, null, null, null, "The tuner did not respond.");
        }
        catch (HttpRequestException)
        {
            return new(uri.Authority, null, null, null, null, "Could not read firmware information from this tuner.");
        }
        catch (JsonException)
        {
            return new(uri.Authority, null, null, null, null, "The tuner returned unreadable firmware information.");
        }
    }

    public static async Task<IReadOnlyDictionary<string, FirmwareNote[]>> GetReleaseNotesAsync(
        IReadOnlyList<FirmwareDevice> devices, CancellationToken cancellationToken)
    {
        var versions = devices.Select(device => device.AvailableVersion).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var results = new Dictionary<string, FirmwareNote[]>(StringComparer.OrdinalIgnoreCase);
        if (versions.Length == 0) return results;

        await NotesLock.WaitAsync(cancellationToken);
        try
        {
            if (DateTimeOffset.UtcNow >= refreshNotesAfter)
            {
                try
                {
                    var parsed = ParseReleaseNotes(await NotesClient.GetStringAsync(ChangelogUrl, cancellationToken));
                    if (parsed.Count > 0)
                    {
                        cachedNotes = parsed;
                        refreshNotesAfter = DateTimeOffset.UtcNow.AddHours(1);
                    }
                    else
                    {
                        refreshNotesAfter = DateTimeOffset.UtcNow.AddMinutes(5);
                    }
                }
                catch (HttpRequestException)
                {
                    refreshNotesAfter = DateTimeOffset.UtcNow.AddMinutes(5);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    refreshNotesAfter = DateTimeOffset.UtcNow.AddMinutes(5);
                }
            }

            foreach (var version in versions)
            {
                if (cachedNotes.TryGetValue(version, out var notes)) results.Add(version, notes);
            }
            return results;
        }
        finally
        {
            NotesLock.Release();
        }
    }

    public static IReadOnlyDictionary<string, FirmwareNote[]> ParseReleaseNotes(string html)
    {
        var releases = new Dictionary<string, FirmwareNote[]>(StringComparer.OrdinalIgnoreCase);
        var headings = ReleaseHeading.Matches(html);
        for (var i = 0; i < headings.Count; i++)
        {
            var heading = headings[i];
            var start = heading.Index + heading.Length;
            var end = i + 1 < headings.Count ? headings[i + 1].Index : html.Length;
            var section = html[start..end];
            var endOfContent = section.IndexOf("</article>", StringComparison.OrdinalIgnoreCase);
            if (endOfContent >= 0) section = section[..endOfContent];

            var notes = NoteItem.Matches(section).Select(item =>
            {
                var content = WebUtility.HtmlDecode(HtmlTag.Replace(item.Groups[1].Value, ""));
                var text = Whitespace.Replace(content, " ").Trim();
                var category = !item.Groups[2].Value.StartsWith("</li", StringComparison.OrdinalIgnoreCase);
                return new FirmwareNote(text, category);
            }).Where(note => note.Text.Length > 0).ToArray();
            if (notes.Length > 0) releases.TryAdd(heading.Groups[1].Value, notes);
        }
        return releases;
    }

    private static bool TryReadVersionDate(string? value, out DateOnly date)
    {
        date = default;
        return value is not null && VersionFormat.IsMatch(value)
            && DateOnly.TryParseExact(value.AsSpan(0, 8), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    private static string? ReadText(JsonElement item, string key)
    {
        var text = item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim()
            : null;
        return text is { Length: > 0 and <= 120 } ? text : null;
    }
}

public sealed record FirmwareDevice(
    string Address, string? Name, string? Model, string? InstalledVersion, string? AvailableVersion, string? Error,
    string? UpdatePageUrl = null, [property: JsonIgnore] string? DeviceId = null);
public sealed record FirmwareNote(string Text, bool IsCategory);
