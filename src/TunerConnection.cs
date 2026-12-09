using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.LiveTv;

namespace SignalMonitor;

internal static class TunerConnection
{
    internal static HttpClient Client { get; } = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(3),
        MaxResponseContentBufferSize = 128 * 1024
    };

    internal static IEnumerable<string> GetAddresses(IConfigurationManager configuration)
    {
        var options = configuration.GetConfiguration<LiveTvOptions>("livetv");
        return options.TunerHosts.Where(t => string.Equals(t.Type, "hdhomerun", StringComparison.OrdinalIgnoreCase))
            .Select(t => t.Url).Concat((Plugin.Instance?.Configuration.TunerUrls ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    internal static bool TryGetUri(string address, out Uri uri)
    {
        if (Uri.TryCreate(address.Contains("://", StringComparison.Ordinal) ? address : "http://" + address, UriKind.Absolute, out var candidate)
            && candidate.Scheme is "http" or "https" && string.IsNullOrEmpty(candidate.UserInfo)
            && candidate.AbsolutePath == "/" && string.IsNullOrEmpty(candidate.Query) && string.IsNullOrEmpty(candidate.Fragment))
        {
            uri = candidate;
            return true;
        }

        uri = null!;
        return false;
    }
}
