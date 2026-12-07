using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.LiveTv;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace SignalMonitor;

[ApiController]
[Route("SignalMonitor/Signal")]
[Authorize(Policy = "RequiresElevation")]
public sealed class SignalController(IConfigurationManager configuration) : ControllerBase
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    { Timeout = TimeSpan.FromSeconds(3), MaxResponseContentBufferSize = 128 * 1024 };
    private static readonly Regex TunerResource = new(@"\Atuner[0-9]{1,2}\z", RegexOptions.CultureInvariant);
    private static readonly Regex TunerStatusRow = new(
        @"<tr\b[^>]*>\s*<td\b[^>]*>\s*(Frequency|Program\s+Number|Modulation\s+Lock|Streaming\s+Rate)\s*</td>\s*<td\b[^>]*>\s*([^<]{1,64}?)\s*</td>\s*</tr>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult> Get(CancellationToken cancellationToken)
    {
        var options = configuration.GetConfiguration<LiveTvOptions>("livetv");
        var addresses = options.TunerHosts.Where(t => string.Equals(t.Type, "hdhomerun", StringComparison.OrdinalIgnoreCase))
            .Select(t => t.Url).Concat((Plugin.Instance?.Configuration.TunerUrls ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var readings = await Task.WhenAll(addresses.Select(a => ReadTunerAsync(a, Client, cancellationToken)));
        return Ok(new { UpdatedAt = DateTimeOffset.UtcNow, Devices = readings });
    }

    public static async Task<DeviceReading> ReadTunerAsync(string address, HttpClient client, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(address.Contains("://", StringComparison.Ordinal) ? address : "http://" + address, UriKind.Absolute, out var uri)
            || (uri.Scheme != "http" && uri.Scheme != "https") || !string.IsNullOrEmpty(uri.UserInfo) || uri.AbsolutePath != "/" || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            return new("Invalid tuner address", [], "Use an HTTP or HTTPS tuner address without a path or credentials.");
        var label = uri.Authority;
        try
        {
            using var response = await client.GetAsync(new Uri(uri, "status.json"), cancellationToken);
            response.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            if (document.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException();
            var tuners = document.RootElement.EnumerateArray().ToArray();
            if (tuners.Any(t => t.ValueKind != JsonValueKind.Object)) throw new JsonException();

            var scan = ReadScanAsync(uri, client, cancellationToken);
            var readings = Task.WhenAll(tuners.Select(async tuner =>
            {
                var resource = Text(tuner, "Resource") ?? "Tuner";
                var channel = Text(tuner, "VctNumber");
                var frequency = Number(tuner, "Frequency");
                var isStreaming = !string.IsNullOrEmpty(channel) || Number(tuner, "NetworkRate").HasValue;
                var details = (isStreaming || frequency > 0) && TunerResource.IsMatch(resource)
                    ? await ReadTunerPageAsync(uri, resource, client, cancellationToken)
                    : default;

                return new TunerReading(
                    resource, channel, Text(tuner, "VctName"),
                    Number(tuner, "SignalStrengthPercent"), Number(tuner, "SignalQualityPercent"),
                    Number(tuner, "SymbolQualityPercent"), details.StreamingRateMbps,
                    frequency > 0 ? frequency : details.Frequency, details.ProgramNumber, details.ModulationLock);
            }));
            await Task.WhenAll(readings, scan);
            return new(label, await readings, null, await scan);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return new(label, [], "Tuner did not respond within three seconds."); }
        catch (HttpRequestException) { return new(label, [], "Cannot reach tuner. Check its address, power, and network connection."); }
        catch (JsonException) { return new(label, [], "Tuner returned an unreadable status response."); }
    }

    private static async Task<TunerPageReading> ReadTunerPageAsync(Uri uri, string resource, HttpClient client, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(1));
        try
        {
            using var response = await client.GetAsync(new Uri(uri, $"tuners.html?page={resource}"), timeout.Token);
            if (!response.IsSuccessStatusCode) return default;

            // NetworkRate in status.json can reset mid-sample. Use the value on the device's status page.
            var html = await response.Content.ReadAsStringAsync(timeout.Token);
            long? frequency = null;
            ushort? program = null;
            string? modulation = null;
            decimal? rate = null;
            foreach (Match row in TunerStatusRow.Matches(html))
            {
                var label = Regex.Replace(row.Groups[1].Value, @"\s+", " ").ToUpperInvariant();
                var value = row.Groups[2].Value.Trim();
                switch (label)
                {
                    case "FREQUENCY":
                        var mhz = ReadMeasurement(value, "MHz");
                        if (mhz is > 0 and <= (long.MaxValue / 1_000_000m))
                            frequency = decimal.ToInt64(mhz.Value * 1_000_000m);
                        break;
                    case "PROGRAM NUMBER":
                        if (ushort.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                            program = number;
                        break;
                    case "MODULATION LOCK":
                        if (value.Length is > 0 and <= 32 && !value.Equals("none", StringComparison.OrdinalIgnoreCase)
                            && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '/' or '+' or '.' or ' '))
                            modulation = value.ToUpperInvariant();
                        break;
                    case "STREAMING RATE":
                        rate = ReadMeasurement(value, "Mbps");
                        break;
                }
            }
            return new(frequency, program, modulation, rate);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return default; }
        catch (HttpRequestException) { return default; }
    }

    private static decimal? ReadMeasurement(string value, string unit)
    {
        if (!value.EndsWith(unit, StringComparison.OrdinalIgnoreCase)) return null;
        return decimal.TryParse(value.AsSpan(0, value.Length - unit.Length).Trim(), NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var measurement) ? measurement : null;
    }

    private readonly record struct TunerPageReading(long? Frequency, ushort? ProgramNumber, string? ModulationLock, decimal? StreamingRateMbps);

    private static async Task<ScanReading?> ReadScanAsync(Uri uri, HttpClient client, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(1));
        try
        {
            using var response = await client.GetAsync(new Uri(uri, "lineup_status.json"), timeout.Token);
            response.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("ScanInProgress", out var flag)) return null;
            var inProgress = flag.ValueKind == JsonValueKind.True || (flag.ValueKind == JsonValueKind.Number && flag.TryGetInt64(out var n) && n != 0);
            return new(inProgress, Number(root, "Progress"), Number(root, "Found"));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return null; }
        catch (HttpRequestException) { return null; }
        catch (JsonException) { return null; }
    }
    private static string? Text(JsonElement item, string key) => item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static long? Number(JsonElement item, string key) => item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : null;
}
public sealed record DeviceReading(string Address, TunerReading[] Tuners, string? Error, ScanReading? Scan = null);
public sealed record TunerReading(string Resource, string? Channel, string? Name, long? Strength, long? Quality, long? Symbol,
    decimal? StreamingRateMbps, long? Frequency = null, ushort? ProgramNumber = null, string? ModulationLock = null);
public sealed record ScanReading(bool InProgress, long? Progress, long? Found);
