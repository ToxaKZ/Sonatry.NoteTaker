using Sonatry.Api;
using Microsoft.Extensions.DependencyInjection;
using Sonatry.Composition;
using Sonatry.Configuration;
using Sonatry.Presentation;
using Sonatry.Net.Host;

namespace Sonatry.NoteTaker.Services;

/// Owns the application's embedded host. Views delegate behaviour to its common controls.
public sealed class NoteTakerRuntime : IAsyncDisposable
{
    public HostControlService Control
    {
        get;
    }
    public HostOperations Actions => Control.Actions;
    public HostIdentity Actor => HostIdentity.Local;
    private string PlaybackDirectory => Path.Combine(Path.GetDirectoryName(Control.Settings.Path)!, "playback", Control.Id.ToString("N"));
    private NoteTakerRuntime(HostControlService control) => Control = control;

    public static Task<NoteTakerRuntime> OpenAsync(AppLaunchOptions options) => Task.Run(() =>
    {
        Directory.CreateDirectory(Path.GetDirectoryName(options.ConfigurationPath)!);
        var settings = RuntimeComposition.Configuration(options.ConfigurationPath);
        if (!File.Exists(settings.Path))
        {
            var configuration = BuiltInPlugins.Defaults() with
            {
                Interfaces = new(false, false, false, false, false)
            };
            if (options.ModelPath is not null)
                configuration.Plugins["whisper"].Settings["modelPath"] = options.ModelPath;
            if (options.CaptureHelperPath is not null)
            {
                configuration.Plugins["macos-microphone"].Settings["helperPath"] = options.CaptureHelperPath;
                configuration.Plugins["macos-system"].Settings["helperPath"] = options.CaptureHelperPath;
            }
            settings.Initialize(configuration);
        }
        HostRuntime Create(HostConfiguration configuration) => RuntimeComposition.Create(configuration, settings.Path, settings.ReadCatalog());
        return new NoteTakerRuntime(new(Create(settings.Load()), settings, Create));
    });

    public Task<SessionSnapshot[]> SessionsAsync(Guid? selectedId = null) => Task.Run(() =>
    {
        var sessions = Actions.Sessions(Actor).Concat(Actions.Archive(Actor, 0, 100).Items)
            .DistinctBy(session => session.Id).ToList();
        if (selectedId is { } id && sessions.All(session => session.Id != id))
        {
            try
            {
                sessions.Add(Actions.Session(Actor, id));
            }
            catch (SonatryException error) when (error.Code == "not_found") { }
        }
        return sessions.OrderByDescending(session => session.CreatedAt).ToArray();
    });

    public Task<TranscriptDocument> TranscriptAsync(Guid id) => Task.Run(() => Control.Use(runtime => runtime.Sessions.GetTranscript(id)));
    public Task<ConfigurationSnapshot> ConfigurationAsync() => Task.Run(() => Actions.Configuration(Actor));
    public Task<HostCapabilities> CapabilitiesAsync() => Task.Run(() => Actions.Capabilities(Actor));

    public Task<SessionSnapshot> ImportAsync(string path, string? profileId) => Task.Run(() =>
        Actions.CreateSession(Actor, new(Control.RegisterInput(path), Guid.NewGuid().ToString(), profileId,
            Path.GetFileNameWithoutExtension(path), KeepAudio: true)));

    public Task<MeetingNotesSnapshot> NotesAsync(Guid id) => Task.Run(() => Actions.NotesSnapshot(Actor, id));
    public Task<AnalysisResult?> AnalysisAsync(Guid id) => Task.Run(() =>
    {
        try { return Actions.Analysis(Actor, id); }
        catch (SonatryException error) when (error.Code is "not_found" or "feature_unavailable") { return null; }
    });
    public Task<MeetingNotesSnapshot> SaveNotesAsync(Guid id, string text, int expectedRevision)
        => Task.Run(() => Actions.SetNotes(Actor, id, text, expectedRevision));

    public Task<SessionSnapshot> StartCaptureAsync(CreateCaptureCommand command)
        => Task.Run(() => Actions.StartCapture(Actor, command, CancellationToken.None));

    public Task<string> AudioExcerptAsync(Guid id, TranscriptSegment segment) => Task.Run(async () =>
    {
        var path = Actions.AudioPath(Actor, id, segment.TrackId);
        var output = Path.Combine(PlaybackDirectory, Guid.NewGuid() + ".wav");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var document = await TranscriptAsync(id);
        var track = document.Session.Tracks.First(track => track.Id == segment.TrackId);
        var start = Math.Max(0, (segment.Start - track.Offset).TotalSeconds - 0.15);
        var duration = Math.Min(30, (segment.End - segment.Start).TotalSeconds + 0.3);
        try
        {
            await Control.UseAsync(runtime => runtime.Services.GetRequiredKeyedService<IAudioExcerptProvider>(runtime.Configuration.FileSourceId)
                .CreateAsync(path, output, start, duration));
            return output;
        }
        catch
        {
            File.Delete(output);
            throw;
        }
    });

    public Task<IReadOnlyList<PanelSnapshot>> PanelsAsync(Guid id, IReadOnlyList<SourceReference> sources, SourceReference? selected)
        => Task.Run(() => Actions.ReadPanels(Actor, new("session", id) { Sources = sources, SelectedSource = selected }, CancellationToken.None));
    public Task PanelActionAsync(PanelSnapshot panel, PanelAction action, Guid? sessionId, IReadOnlyDictionary<string, string> input, bool confirmed, IReadOnlyList<SourceReference> sources, SourceReference? selected)
        => Task.Run(() => Actions.PanelAction(Actor, panel.Definition.Id, new(panel.Definition.Screen, sessionId, action.Id, input, confirmed) { Sources = sources, SelectedSource = selected }, CancellationToken.None));

    public Task StopAsync(Guid id) => Task.Run(() => Actions.StopSessionAsync(Actor, id));
    public Task CancelAsync(Guid id) => Task.Run(() => Actions.CancelSessionAsync(Actor, id, confirmed: true));
    public async ValueTask DisposeAsync()
    {
        try
        {
            var active = await Task.Run(() => Actions.Sessions(Actor).Where(session => session.State is SessionState.Created or SessionState.Starting or SessionState.Running or SessionState.Stopping).ToArray());
            foreach (var session in active)
                await StopAsync(session.Id);
        }
        finally
        {
            try
            {
                await Control.DisposeAsync();
            }
            finally { if (Directory.Exists(PlaybackDirectory)) Directory.Delete(PlaybackDirectory, recursive: true); }
        }
    }
}
