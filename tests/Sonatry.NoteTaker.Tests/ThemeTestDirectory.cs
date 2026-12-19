namespace Sonatry.NoteTaker.Tests;

public sealed class ThemeTestDirectory : IDisposable
{
    public string DirectoryPath { get; }
    public string ConfigurationPath => Path.Combine(DirectoryPath, "sonatry.json");
    public string PreferencesPath => Path.Combine(DirectoryPath, "notetaker.ui.json");

    public ThemeTestDirectory()
    {
        var parent = Environment.GetEnvironmentVariable("SONATRY_TEST_STATE_DIRECTORY") ?? Path.GetTempPath();
        DirectoryPath = Path.Combine(parent, "themes-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(DirectoryPath);
    }

    public void Dispose() => Directory.Delete(DirectoryPath, recursive: true);
}
