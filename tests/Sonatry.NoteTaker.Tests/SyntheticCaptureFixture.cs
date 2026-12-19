using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Sonatry.Audio.Wav;
using Sonatry.Configuration;

namespace Sonatry.NoteTaker.Tests;

public sealed class SyntheticCaptureFixture
{
    public const string DeviceId = "public-jfk";
    public const string ProfileId = "capture-ui";
    public static IReadOnlyList<string> SourceIds { get; } = ["macos-microphone", "macos-system"];
    public NoteTakerE2EFixture Workspace { get; } = new();
    public float[] Samples { get; private set; } = [];
    public string ArgumentsPath => Path.Combine(Workspace.DirectoryPath, "capture-arguments.txt");
    public string ProcessPath => Path.Combine(Workspace.DirectoryPath, "capture-pid.txt");
    public string BeforeStopPath => Path.Combine(Workspace.DirectoryPath, "before-stop-ready");
    public string DrainedPath => Path.Combine(Workspace.DirectoryPath, "stop-tail-written");

    public static async Task<SyntheticCaptureFixture> CreateAsync()
    {
        if (!OperatingSystem.IsMacOS())
            throw new PlatformNotSupportedException("This protocol fixture exercises the macOS source adapter.");
        var fixture = new SyntheticCaptureFixture();
        var samples = new List<float>();
        await foreach (var frame in new WavAudioSource().ReadAsync(Guid.NewGuid(), new("public", "wav", fixture.Workspace.WavPath), CancellationToken.None))
            samples.AddRange(frame.Samples.ToArray());
        fixture.Samples = samples.ToArray();
        if (fixture.Samples.Length <= 80000)
            throw new InvalidOperationException("Use the public JFK WAV with more than five seconds of audio.");

        var helper = Path.Combine(fixture.Workspace.DirectoryPath, "synthetic-capture");
        var discovery = JsonSerializer.Serialize(new
        {
            devices = new[]
            {
                new { id = "synthetic-default", name = "Synthetic default device", isDefault = true },
                new { id = DeviceId, name = "Public JFK WAV protocol fixture", isDefault = false }
            },
            permission = new
            {
                state = "granted",
                canRequest = false,
                message = "Synthetic protocol fixture; no audio hardware or OS permission is used."
            }
        });
        var script = new StringBuilder($$"""
            #!/bin/sh
            case "$1" in
              devices|permission) printf '%s\n' '{{discovery}}'; exit 0;;
              capture) ;;
              *) exit 2;;
            esac
            printf '%s\n' "$@" > {{Quote(fixture.ArgumentsPath)}}
            printf '%s\n' "$$" > {{Quote(fixture.ProcessPath)}}
            printf '%s\n' '{"type":"ready","sampleRate":16000,"channels":1}'

            """);
        var frames = fixture.Samples.Chunk(1600).ToArray();
        AppendFrames(script, frames, 0, 50);
        script.AppendLine(": > " + Quote(fixture.BeforeStopPath));
        script.AppendLine("IFS= read -r command");
        script.AppendLine("test \"$command\" = stop || exit 2");
        AppendFrames(script, frames, 50, frames.Length);
        script.AppendLine(": > " + Quote(fixture.DrainedPath));
        await File.WriteAllTextAsync(helper, script.ToString());
        File.SetUnixFileMode(helper, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var configuration = ConfigurationStore.Load(fixture.Workspace.Options.ConfigurationPath);
        foreach (var id in SourceIds)
        {
            configuration.Plugins[id] = configuration.Plugins[id] with
            {
                Enabled = true
            };
            configuration.Plugins[id].Settings["helperPath"] = helper;
            configuration.Plugins[id].Settings["queueCapacity"] = "64";
        }
        configuration.Profiles[ProfileId] = new(ProfileId, Language: "en", ChunkSeconds: 20, Postprocessors: []);
        ConfigurationStore.Save(fixture.Workspace.Options.ConfigurationPath, configuration);
        return fixture;
    }

    private static void AppendFrames(StringBuilder script, float[][] frames, int first, int end)
    {
        for (var index = first; index < end; index++)
        {
            var pcm = new byte[frames[index].Length * sizeof(float)];
            for (var sample = 0; sample < frames[index].Length; sample++)
                BinaryPrimitives.WriteSingleLittleEndian(pcm.AsSpan(sample * sizeof(float)), frames[index][sample]);
            foreach (var track in SourceIds)
            {
                var frame = JsonSerializer.Serialize(new
                {
                    type = "frame",
                    trackId = track,
                    sequence = index,
                    positionSamples = index * 1600,
                    samples = Convert.ToBase64String(pcm)
                });
                script.Append("printf '%s\\n' '").Append(frame).AppendLine("'");
            }
            script.AppendLine("/bin/sleep 0.005");
        }
    }

    private static string Quote(string path) => "'" + path.Replace("'", "'\"'\"'") + "'";
}
