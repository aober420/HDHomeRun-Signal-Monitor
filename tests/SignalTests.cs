#nullable enable

using System.Net;
using System.Text;
using SignalMonitor;
using Microsoft.AspNetCore.Authorization;
using Xunit;

public class SignalTests
{
    [Fact] public async Task ReadsActiveAndIdleTunersWithoutExposingOtherDeviceFields()
    {
        using var client = new HttpClient(new Handler("""[{"Resource":"tuner0","VctNumber":"32.1","VctName":"FOX","SignalStrengthPercent":77,"SignalQualityPercent":55,"SymbolQualityPercent":0,"NetworkRate":4076320,"DeviceAuth":"secret"},{"Resource":"tuner1"}]"""));
        var result = await SignalController.ReadTunerAsync("http://tuner.test", client, default);
        Assert.Null(result.Error); Assert.Equal(2, result.Tuners.Length);
        Assert.Equal("32.1", result.Tuners[0].Channel); Assert.Equal(0L, result.Tuners[0].Symbol);
        Assert.Null(result.Tuners[1].Channel); Assert.Null(result.Tuners[1].Symbol);
        Assert.DoesNotContain("secret", System.Text.Json.JsonSerializer.Serialize(result));
    }

    [Theory]
    [InlineData("<tr><td>Streaming Rate</td><td>7.433 Mbps</td></tr>", true)]
    [InlineData("<tr><td>Streaming Rate</td><td>none</td></tr>", false)]
    [InlineData(null, false)]
    public async Task UsesTheActiveTunersStatusPageRate(string? page, bool hasRate)
    {
        const string status = """
            [{"Resource":"tuner0"},{"Resource":"tuner2","VctNumber":"32.1","NetworkRate":256960,"SignalStrengthPercent":80}]
            """;
        var handler = new Handler(status, tunerPage: page);
        using var client = new HttpClient(handler);

        var result = await SignalController.ReadTunerAsync("tuner.test", client, default);

        Assert.Null(result.Error);
        Assert.Equal("?page=tuner2", Assert.Single(handler.TunerPageQueries));
        Assert.Null(result.Tuners[0].StreamingRateMbps);
        Assert.Equal(80L, result.Tuners[1].Strength);
        Assert.Equal(hasRate ? 7.433m : (decimal?)null, result.Tuners[1].StreamingRateMbps);
    }

    [Theory]
    [InlineData("[{\"Resource\":\"tuner2\",\"VctNumber\":\"32.1\",\"Frequency\":533000000}]", 533000000L)]
    [InlineData("[{\"Resource\":\"tuner2\",\"VctNumber\":\"32.1\"}]", 535125000L)]
    public async Task ShowsProgramAndModulationWithTheBestAvailableFrequency(string json, long frequency)
    {
        const string page = """
            <tr><td>Frequency</td><td>535.125 MHz</td></tr>
            <tr><td>Program Number</td><td>3</td></tr>
            <tr><td>Modulation Lock</td><td>8vsb</td></tr>
            <tr><td>Streaming Rate</td><td>4.948 Mbps</td></tr>
            <tr><td>Target IP Address</td><td>192.0.2.4</td></tr>
            """;
        using var client = new HttpClient(new Handler(json, tunerPage: page));
        var reading = Assert.Single((await SignalController.ReadTunerAsync("tuner.test", client, default)).Tuners);

        Assert.Equal(frequency, reading.Frequency);
        Assert.Equal((ushort)3, reading.ProgramNumber);
        Assert.Equal("8VSB", reading.ModulationLock);
        Assert.Equal(4.948m, reading.StreamingRateMbps);
        Assert.DoesNotContain("192.0.2.4", System.Text.Json.JsonSerializer.Serialize(reading));
    }
    [Theory][InlineData("file:///etc/passwd")][InlineData("http://user:secret@tuner.test")][InlineData("http://tuner.test/path")]
    public async Task RejectsInvalidAddresses(string address)
    {
        using var client=new HttpClient(new Handler("[]"));
        Assert.NotNull((await SignalController.ReadTunerAsync(address,client,default)).Error);
    }
    [Fact] public async Task InvalidResponseIsAnErrorRatherThanIdle()
    {
        using var client=new HttpClient(new Handler("<html>Offline</html>"));
        var result=await SignalController.ReadTunerAsync("tuner.test",client,default);
        Assert.NotNull(result.Error);Assert.Empty(result.Tuners);
    }
    [Fact] public async Task CallerCancellationIsNotHidden()
    {
        using var client=new HttpClient(new Handler("[]"));using var cts=new CancellationTokenSource();cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>SignalController.ReadTunerAsync("tuner.test",client,cts.Token));
    }
    [Fact] public void EndpointRequiresAdministrator()
    {
        var authorization=Assert.Single(typeof(SignalController).GetCustomAttributes(typeof(AuthorizeAttribute),true).Cast<AuthorizeAttribute>());
        Assert.Equal("RequiresElevation",authorization.Policy);
    }
    [Fact] public async Task ScanMeasurementsWithoutChannelArePreserved()
    {
        using var client=new HttpClient(new Handler("""[{"Resource":"tuner0","Frequency":533000000,"SignalStrengthPercent":0,"SignalQualityPercent":0,"SymbolQualityPercent":0}]""", """{"ScanInProgress":1,"Progress":42,"Found":12}"""));
        var result=await SignalController.ReadTunerAsync("tuner.test",client,default);
        Assert.Null(result.Error);Assert.True(result.Scan!.InProgress);Assert.Equal(42L,result.Scan.Progress);Assert.Equal(12L,result.Scan.Found);
        var tuner=Assert.Single(result.Tuners);Assert.Null(tuner.Channel);Assert.Equal(533000000L,tuner.Frequency);Assert.Equal(0L,tuner.Strength);
    }
    [Theory][InlineData("not json")][InlineData("{}")]
    public async Task UnavailableScanMetadataDoesNotHideTunerReadings(string scan)
    {
        using var client=new HttpClient(new Handler("""[{"Resource":"tuner0","VctNumber":"32.1","SignalStrengthPercent":80}]""",scan));
        var result=await SignalController.ReadTunerAsync("tuner.test",client,default);
        Assert.Null(result.Error);Assert.Null(result.Scan);Assert.Equal(80L,Assert.Single(result.Tuners).Strength);
    }

    private sealed class Handler(string json, string? scan = null, string? tunerPage = null) : HttpMessageHandler
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> TunerPageQueries { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var uri = request.RequestUri!;
            if (uri.AbsolutePath == "/tuners.html")
                TunerPageQueries.Enqueue(uri.Query);

            var (body, contentType) = uri.AbsolutePath switch
            {
                "/status.json" => (json, "application/json"),
                "/lineup_status.json" => (scan, "application/json"),
                "/tuners.html" => (tunerPage, "text/html"),
                _ => (null, "text/plain")
            };
            return Task.FromResult(new HttpResponseMessage(body is null ? HttpStatusCode.NotFound : HttpStatusCode.OK)
            {
                Content = new StringContent(body ?? "", Encoding.UTF8, contentType)
            });
        }
    }
}
