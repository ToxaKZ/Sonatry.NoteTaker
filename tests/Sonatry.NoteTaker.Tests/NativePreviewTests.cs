using System.Text.Json;
using Avalonia.Headless.XUnit;
using Sonatry.Api;
using Sonatry.Application;
using Sonatry.Configuration;
using Sonatry.NoteTaker.Services;
using Sonatry.NoteTaker.ViewModels;
using Xunit;

namespace Sonatry.NoteTaker.Tests;

public sealed class NativePreviewTests
{
    [AvaloniaFact]
    public async Task OperationCatalogComparesRealAudioWithDraftGraphsAndOnlySavesExplicitly()
    {
        var fixture = new NoteTakerE2EFixture();
        await using var runtime = await NoteTakerRuntime.OpenAsync(fixture.Options);
        var control = runtime.Control;
        var initial = await runtime.ConfigurationAsync();
        var originalFile = await File.ReadAllBytesAsync(fixture.Options.ConfigurationPath);
        var import = control.RegisterInput(fixture.WavPath);
        await using var operation = new OperationWindowViewModel(control);
        operation.SelectedOperation = operation.Operations.Single(value => value.Id == "preview.run");

        async Task<RecognitionPreviewResult> Preview(HostConfiguration configuration)
        {
            operation.Input = JsonSerializer.Serialize(new RecognitionPreviewCommand(import,
                new(configuration, "local", StartSeconds: 1, DurationSeconds: 5, BaseRevision: initial.Revision)), OperationJson.Options);
            await operation.InvokeAsync();
            var result = JsonSerializer.Deserialize<RecognitionPreviewResult>(operation.Output, OperationJson.Options);
            Assert.NotNull(result);
            Assert.Equal(SessionState.Completed, result.Transcript.Session.State);
            Assert.NotEmpty(result.Transcript.Segments);
            Assert.All(result.Transcript.Segments, segment => Assert.True(segment.Start >= TimeSpan.FromSeconds(1)));
            return result;
        }

        var baseline = await Preview(ConfigurationStore.Snapshot(initial.Configuration));
        var candidate = ConfigurationStore.Snapshot(initial.Configuration);
        candidate.Profiles["local"] = candidate.Profiles["local"] with
        {
            ChunkSeconds = 2,
            Pipeline = new([
                new("input", "$source"), new("vad", "$segmenter"), new("asr", "$recognizer")
            ], [
                new("input", "audio.frame", "vad", "audio.frame"),
                new("vad", "speech.segment", "asr", "speech.segment")
            ], [new("asr", "transcript.segment")])
        };
        var changed = await Preview(candidate);
        Assert.Equal(baseline.AudioHash, changed.AudioHash);
        Assert.NotEqual(baseline.ConfigurationRevision, changed.ConfigurationRevision);
        Assert.NotEqual(baseline.Transcript.Segments.Count, changed.Transcript.Segments.Count);
        Assert.Equal(originalFile, await File.ReadAllBytesAsync(fixture.Options.ConfigurationPath));
        Assert.Empty(await runtime.SessionsAsync());

        operation.SelectedOperation = operation.Operations.Single(value => value.Id == "preview.save");
        operation.Input = JsonSerializer.Serialize(changed, OperationJson.Options);
        await operation.InvokeAsync();
        var saved = await runtime.ConfigurationAsync();
        Assert.Equal(2, saved.Configuration.Profiles["local"].ChunkSeconds);
        Assert.NotNull(saved.Configuration.Profiles["local"].Pipeline);
        Assert.True(saved.PendingReload);

        var stale = Assert.Throws<SonatryException>(() => runtime.Actions.SavePreview(runtime.Actor, baseline));
        Assert.Equal("revision_conflict", stale.Code);
        var tampered = changed with
        {
            Options = changed.Options with
            {
                Configuration = ConfigurationStore.Snapshot(changed.Options.Configuration)
            }
        };
        tampered.Options.Configuration.Profiles["local"] = tampered.Options.Configuration.Profiles["local"] with
        {
            ChunkSeconds = 3
        };
        Assert.Equal("preview_changed", Assert.Throws<SonatryException>(() => runtime.Actions.SavePreview(runtime.Actor, tampered)).Code);
        fixture.WriteEvidence("native-preview", new
        {
            baseline,
            changed,
            persistedProfile = saved.Configuration.Profiles["local"],
            saved.PendingReload,
            noArchiveRecords = true,
            originalUntouchedBeforeSave = true
        });
    }
}
