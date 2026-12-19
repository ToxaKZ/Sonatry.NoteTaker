using Sonatry.Configuration;
using Sonatry.Net.Host;

namespace Sonatry.NoteTaker.Tests;

public sealed class OperationWindowFixture : IAsyncDisposable
{
    private readonly string directory;
    public HostControlService Control
    {
        get;
    }
    public string CredentialsDirectory => Path.Combine(directory, ".credentials");

    public OperationWindowFixture()
    {
        var parent = Environment.GetEnvironmentVariable("SONATRY_TEST_STATE_DIRECTORY") ?? Path.GetTempPath();
        directory = Path.Combine(parent, "operations-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "config.json");
            var configuration = new HostConfiguration(1,
                new()
                {
                    ["test"] = new("operation-window-test", true, new())
                }, new()
                {
                    ["local"] = new()
                });
            var catalog = new PluginCatalog([new OperationWindowTestPlugin()]);
            var settings = new ConfigurationService(path, catalog);
            settings.Initialize(configuration);
            Control = new(HostRuntime.Create(configuration, path, catalog), settings,
                draft => HostRuntime.Create(draft, path, catalog));
        }
        catch { Directory.Delete(directory, recursive: true); throw; }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await Control.DisposeAsync();
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
