#nullable enable

using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.LiveTv;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SignalMonitor;
using Xunit;

public class FirmwareTests
{
    [Fact]
    public void FirmwareChecksAtStartupAndEveryTwoHours()
    {
        var monitor = new FirmwareMonitor(Mock.Of<IConfigurationManager>());
        var task = new FirmwareCheckTask(monitor, NullLogger<FirmwareCheckTask>.Instance);

        Assert.Collection(task.GetDefaultTriggers(),
            trigger => Assert.Equal(TaskTriggerInfoType.StartupTrigger, trigger.Type),
            trigger =>
            {
                Assert.Equal(TaskTriggerInfoType.IntervalTrigger, trigger.Type);
                Assert.Equal(TimeSpan.FromHours(2).Ticks, trigger.IntervalTicks);
            });
        Assert.Contains("SignalMonitor.firmware-menu.js", typeof(FirmwareCheckTask).Assembly.GetManifestResourceNames());
    }

    [Fact]
    public async Task ScheduledCheckUpdatesTheSnapshotWithoutAClientRequest()
    {
        var configuration = new Mock<IConfigurationManager>();
        configuration.Setup(value => value.GetConfiguration("livetv")).Returns(new LiveTvOptions());
        var monitor = new FirmwareMonitor(configuration.Object);
        var task = new FirmwareCheckTask(monitor, NullLogger<FirmwareCheckTask>.Instance);

        Assert.Null(monitor.Latest.CheckedAt);
        await task.ExecuteAsync(new Progress<double>(), default);

        Assert.NotNull(monitor.Latest.CheckedAt);
        Assert.Equal(0, monitor.Latest.AvailableCount);
        configuration.Verify(value => value.GetConfiguration("livetv"), Times.Once);
    }

    [Theory]
    [InlineData("20261204", "20270105", "20270105")]
    [InlineData("20261204beta1", "20261204", "20261204")]
    [InlineData("20261204", "20261204", null)]
    [InlineData("20261204", "20261107", null)]
    [InlineData("20261204", "invalid", null)]
    [InlineData("20261204", null, null)]
    public async Task OffersOnlyAValidVersionReportedForTheDevice(string installed, string? offered, string? expected)
    {
        var json = JsonSerializer.Serialize(new
        {
            FriendlyName = "HDHomeRun FLEX 4K",
            ModelNumber = "HDFX-4K",
            FirmwareVersion = installed,
            UpgradeAvailable = offered,
            BaseURL = "http://wrong-device.example/",
            DeviceAuth = "private-device-auth"
        });
        using var client = new HttpClient(new DiscoverHandler(_ => json));

        var device = await FirmwareStatus.ReadDeviceAsync("tuner.example", client, default);

        Assert.Null(device.Error);
        Assert.Equal("HDFX-4K", device.Model);
        Assert.Equal(installed, device.InstalledVersion);
        Assert.Equal(expected, device.AvailableVersion);
        Assert.Equal(expected is null ? null : "http://tuner.example/", device.UpdatePageUrl);
        Assert.DoesNotContain("private-device-auth", JsonSerializer.Serialize(device));
    }

    [Fact]
    public async Task EachPhysicalDeviceGetsItsOwnUpdateLink()
    {
        const string connect = """{"FriendlyName":"CONNECT","DeviceID":"11111111","FirmwareVersion":"20261204","UpgradeAvailable":"20261208"}""";
        const string flex = """{"FriendlyName":"FLEX","DeviceID":"22222222","FirmwareVersion":"20261107","UpgradeAvailable":"20261204"}""";
        using var client = new HttpClient(new DiscoverHandler(uri => uri.Host switch
        {
            "connect.example" or "connect-alias.example" => connect,
            "flex.example" => flex,
            _ => null
        }));

        var devices = await FirmwareStatus.ReadDevicesAsync(
            ["connect.example", "https://flex.example:8443/", "connect-alias.example", "offline.example"], client, default);

        Assert.Collection(devices,
            device =>
            {
                Assert.Equal("http://connect.example/", device.UpdatePageUrl);
                Assert.Equal("20261208", device.AvailableVersion);
            },
            device =>
            {
                Assert.Equal("https://flex.example:8443/", device.UpdatePageUrl);
                Assert.Equal("20261204", device.AvailableVersion);
            },
            device =>
            {
                Assert.NotNull(device.Error);
                Assert.Null(device.UpdatePageUrl);
            });
        Assert.DoesNotContain("11111111", JsonSerializer.Serialize(devices));
        Assert.DoesNotContain("22222222", JsonSerializer.Serialize(devices));
    }

    [Fact]
    public async Task UnreachableDeviceIsNotReportedAsCurrent()
    {
        using var client = new HttpClient(new DiscoverHandler(_ => null));
        var device = await FirmwareStatus.ReadDeviceAsync("tuner.example", client, default);
        Assert.Null(device.InstalledVersion);
        Assert.Null(device.AvailableVersion);
        Assert.NotNull(device.Error);
    }

    [Fact]
    public void ReleaseNotesStayWithTheirExactVersionAndIgnoreMarkup()
    {
        const string html = """
            <article>
                <h4>Release 20261208:</h4>
                <ul><li>HDHR4 models:<ul><li>Recovery &amp; playback</li></ul></li></ul>
                <h4>Release 20261204:</h4>
                <ul><li><strong>ATSC 3.0:</strong><ul><li>Tuning improvements</li></ul></li></ul>
            </article>
            <footer><ul><li>Do not include footer links</li></ul></footer>
            """;

        var notes = FirmwareStatus.ParseReleaseNotes(html);

        Assert.Equal(new[] { new FirmwareNote("HDHR4 models:", true), new FirmwareNote("Recovery & playback", false) }, notes["20261208"]);
        Assert.Equal(new[] { new FirmwareNote("ATSC 3.0:", true), new FirmwareNote("Tuning improvements", false) }, notes["20261204"]);
        Assert.False(notes.ContainsKey("20261204beta1"));
    }

    private sealed class DiscoverHandler(Func<Uri, string?> resolve) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("/discover.json", request.RequestUri?.AbsolutePath);
            var json = resolve(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(json is null ? HttpStatusCode.NotFound : HttpStatusCode.OK)
            {
                Content = new StringContent(json ?? "", Encoding.UTF8, "application/json")
            });
        }
    }
}
