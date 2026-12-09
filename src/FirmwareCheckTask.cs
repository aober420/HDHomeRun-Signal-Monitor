using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace SignalMonitor;

public sealed class FirmwareCheckTask(FirmwareMonitor monitor, ILogger<FirmwareCheckTask> logger) : IScheduledTask
{
    private bool menuRegistered;
    public string Name => "Check HDHomeRun firmware";
    public string Key => "SignalMonitor.CheckFirmware";
    public string Description => "Checks configured HDHomeRun devices for available firmware updates.";
    public string Category => "HDHomeRun Signal Monitor";

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo { Type = TaskTriggerInfoType.StartupTrigger };
        yield return new TaskTriggerInfo { Type = TaskTriggerInfoType.IntervalTrigger, IntervalTicks = TimeSpan.FromHours(2).Ticks };
    }

    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!menuRegistered && RegisterMenu())
        {
            menuRegistered = true;
            logger.LogInformation("Registered the Tuner Firmware menu with JavaScript Injector.");
        }
        await monitor.CheckAsync(cancellationToken);
        progress?.Report(100);
    }

    private bool RegisterMenu()
    {
        const string injector = "Jellyfin.Plugin.JavaScriptInjector";
        var assembly = AssemblyLoadContext.All.SelectMany(context => context.Assemblies)
            .FirstOrDefault(candidate => candidate.GetName().Name == injector);
        var bridge = assembly?.GetType(injector + ".PluginInterface");
        var register = bridge?.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .FirstOrDefault(method => method.Name == "RegisterScript" && method.ReturnType == typeof(bool)
                && method.GetParameters() is [{ ParameterType.FullName: "Newtonsoft.Json.Linq.JObject" }]);
        if (register is null || Plugin.Instance is not { } plugin) return false;

        try
        {
            using var stream = typeof(FirmwareCheckTask).Assembly.GetManifestResourceStream("SignalMonitor.firmware-menu.js");
            if (stream is null) return false;
            using var reader = new StreamReader(stream);
            var payload = JsonSerializer.Serialize(new
            {
                id = $"{plugin.Id}-firmware-menu",
                name = "HDHomeRun Firmware indicator",
                script = reader.ReadToEnd(),
                enabled = true,
                requiresAuthentication = true,
                pluginId = plugin.Id.ToString(),
                pluginName = plugin.Name,
                pluginVersion = plugin.Version.ToString()
            });
            // Use the injector's own JObject type across plugin load contexts.
            var parse = register.GetParameters()[0].ParameterType.GetMethod("Parse", [typeof(string)]);
            var argument = parse?.Invoke(null, [payload]);
            return argument is not null && register.Invoke(null, [argument]) is true;
        }
        catch (Exception exception) when (exception is TargetInvocationException or InvalidOperationException or IOException)
        {
            logger.LogWarning(exception, "Could not register the HDHomeRun Firmware menu with JavaScript Injector.");
            return false;
        }
    }
}

public sealed class PluginServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<FirmwareMonitor>();
    }
}
