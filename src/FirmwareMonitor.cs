using MediaBrowser.Common.Configuration;

namespace SignalMonitor;

public sealed class FirmwareMonitor(IConfigurationManager configuration)
{
    private readonly SemaphoreSlim checkLock = new(1);
    private FirmwareSnapshot latest = new(null, []);

    public FirmwareSnapshot Latest => Volatile.Read(ref latest);

    public async Task<FirmwareSnapshot> CheckAsync(CancellationToken cancellationToken)
    {
        await checkLock.WaitAsync(cancellationToken);
        try
        {
            var devices = await FirmwareStatus.ReadDevicesAsync(
                TunerConnection.GetAddresses(configuration), TunerConnection.Client, cancellationToken);
            var snapshot = new FirmwareSnapshot(DateTimeOffset.UtcNow, devices);
            Volatile.Write(ref latest, snapshot);
            return snapshot;
        }
        finally
        {
            checkLock.Release();
        }
    }
}

public sealed record FirmwareSnapshot(DateTimeOffset? CheckedAt, FirmwareDevice[] Devices)
{
    public int AvailableCount => Devices.Count(device => device.AvailableVersion is not null);
}
