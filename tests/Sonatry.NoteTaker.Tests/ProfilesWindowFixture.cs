using Sonatry.Composition;
using Sonatry.Configuration;
using Sonatry.Net.Host;

namespace Sonatry.NoteTaker.Tests;

public sealed class ProfilesWindowFixture : IAsyncDisposable
{
    public string DirectoryPath
    {
        get;
    }
    public ConfigurationService Settings
    {
        get;
    }
    public HostControlService Control
    {
        get;
    }

    public ProfilesWindowFixture()
    {
        var parent = Environment.GetEnvironmentVariable("SONATRY_TEST_STATE_DIRECTORY") ?? Path.GetTempPath();
        DirectoryPath = Path.Combine(parent, "profiles-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(DirectoryPath);
        try
        {
            var path = Path.Combine(DirectoryPath, "config.json");
            var configuration = new HostConfiguration(1, new()
            {
                ["wav"] = new("wav", true, new()),
                ["fixed"] = new("fixed", true, new()),
                ["energy-vad"] = new("energy-vad", true, new()),
                ["whisper"] = new("whisper", true, new()
                {
                    ["modelPath"] = "not-opened.bin"
                }),
                ["second-asr"] = new("whisper", true, new()
                {
                    ["modelPath"] = "not-opened-either.bin"
                }),
                ["llm-fast"] = new("openai-compatible", true, new()),
                ["translation"] = new("segment-llm", true, new()),
                ["context"] = new("segment-llm", true, new()
                {
                    ["operation"] = "context"
                })
            }, new()
            {
                ["local"] = new(),
                ["ru-fast"] = new("ru-fast", "second-asr", "ru", 5, 4, "energy-vad", ["translation"])
            });
            Settings = new(path, BuiltInPlugins.Catalog);
            Settings.Initialize(configuration);
            HostRuntime Create(HostConfiguration draft) => HostRuntime.Create(draft, path, Settings.ReadCatalog());
            Control = new(Create(configuration), Settings, Create);
        }
        catch { Directory.Delete(DirectoryPath, recursive: true); throw; }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await Control.DisposeAsync();
        }
        finally { Directory.Delete(DirectoryPath, recursive: true); }
    }
}
