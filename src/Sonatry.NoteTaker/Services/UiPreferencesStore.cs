using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sonatry.NoteTaker.Services;

public sealed class UiPreferencesStore(string path)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter<ThemePreference>(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };
    public string Path { get; } = System.IO.Path.GetFullPath(path);

    public UiPreferences Read()
    {
        try
        {
            if (!File.Exists(Path) || new FileInfo(Path).Length > 16384)
                return new();
            using var input = File.OpenRead(Path);
            var preferences = JsonSerializer.Deserialize<UiPreferences>(input, Json);
            return preferences is { SchemaVersion: 1 } && Enum.IsDefined(preferences.Theme) ? preferences : new();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    public void Write(UiPreferences preferences)
    {
        if (preferences.SchemaVersion != 1 || !Enum.IsDefined(preferences.Theme))
            throw new ArgumentException("Unsupported UI preferences.", nameof(preferences));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temporary = Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var output = new FileStream(temporary, options))
            {
                JsonSerializer.Serialize(output, preferences, Json);
                output.Flush(flushToDisk: true);
            }
            File.Move(temporary, Path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}
