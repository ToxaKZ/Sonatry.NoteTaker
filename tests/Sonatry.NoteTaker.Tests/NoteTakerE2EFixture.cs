using System.Text.Json;
using Sonatry.Composition;
using Sonatry.Configuration;
using Sonatry.NoteTaker.Services;

namespace Sonatry.NoteTaker.Tests;

public sealed class NoteTakerE2EFixture
{
    public string DirectoryPath
    {
        get;
    }
    public string WavPath
    {
        get;
    }
    public AppLaunchOptions Options
    {
        get;
    }

    public NoteTakerE2EFixture()
    {
        var parent = RequiredPath("SONATRY_TEST_E2E_DIRECTORY", directory: true);
        var wav = RequiredPath("SONATRY_TEST_WAV");
        var model = RequiredPath("SONATRY_TEST_MODEL");
        DirectoryPath = Path.Combine(parent, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(DirectoryPath);
        WavPath = Path.Combine(DirectoryPath, "public-jfk.wav");
        File.Copy(wav, WavPath);
        Options = new(Path.Combine(DirectoryPath, "sonatry.json"), model);

        var configuration = BuiltInPlugins.Defaults();
        var enabled = new HashSet<string>(["wav", "metered-wav", "fixed", "whisper", "sqlite"], StringComparer.Ordinal);
        foreach (var id in configuration.Plugins.Keys.ToArray())
            configuration.Plugins[id] = configuration.Plugins[id] with
            {
                Enabled = enabled.Contains(id)
            };
        configuration.Plugins["whisper"].Settings["modelPath"] = model;
        configuration.Plugins["whisper"].Settings["threads"] = "2";
        configuration.Plugins["whisper"].Settings["useGpu"] = "false";
        configuration.Plugins["sqlite"].Settings["databasePath"] = "meetings.db";
        configuration = configuration with
        {
            ScopeId = "notetaker-public-e2e",
            Profiles = new()
            {
                ["local"] = new("local", Language: "en", ChunkSeconds: 5, Postprocessors: [])
            },
            Interfaces = new(false, false, false, false, false)
        };
        ConfigurationStore.Save(Options.ConfigurationPath, configuration);
    }

    public string CopySecondWav()
    {
        var path = Path.Combine(DirectoryPath, "public-jfk-second.wav");
        File.Copy(WavPath, path);
        return path;
    }

    public void WriteEvidence(string name, object evidence)
        => File.WriteAllText(Path.Combine(DirectoryPath, name + ".json"), JsonSerializer.Serialize(evidence,
            new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));

    private static string RequiredPath(string name, bool directory = false)
    {
        var path = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(path))
            throw new InvalidOperationException("Set " + name + " for the public native E2E test.");
        path = Path.GetFullPath(path);
        if (directory)
            Directory.CreateDirectory(path);
        else if (!File.Exists(path))
            throw new FileNotFoundException("E2E fixture is unavailable: " + name, path);
        return path;
    }
}
