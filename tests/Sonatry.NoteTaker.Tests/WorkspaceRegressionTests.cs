using System.Collections.Specialized;
using Avalonia.Headless.XUnit;
using Microsoft.Extensions.DependencyInjection;
using Sonatry.Configuration;
using Sonatry.NoteTaker.ViewModels;
using Xunit;

namespace Sonatry.NoteTaker.Tests;

public sealed class WorkspaceRegressionTests
{
    [AvaloniaFact]
    public async Task ImportProfilesFollowTheRunningHostOnlyAfterReload()
    {
        await using var model = await OpenAsync();
        var snapshot = await model.Runtime.ConfigurationAsync();
        var draft = ConfigurationStore.Snapshot(snapshot.Configuration) with { ActiveProfile = "new-profile" };
        draft.Profiles["new-profile"] = new("new-profile", Language: "en", ChunkSeconds: 5, Postprocessors: []);
        await model.Runtime.Actions.PutConfiguration(model.Runtime.Actor, new(draft, Reload: false)
        {
            ExpectedRevision = snapshot.Revision
        });

        await model.LoadConfigurationAsync();
        Assert.Equal("local", model.SelectedProfile);
        Assert.DoesNotContain("new-profile", model.Profiles);

        await model.Runtime.Control.ReloadAsync();
        await model.LoadConfigurationAsync();
        Assert.Equal("new-profile", model.SelectedProfile);
        Assert.Contains("local", model.Profiles);
    }

    [AvaloniaFact]
    public async Task QueuedSaveWritesOnlyTheMeetingSelectedAtTheTimeOfTheCommand()
    {
        await using var model = await OpenAsync();
        var first = NewSession("First", DateTimeOffset.UtcNow);
        var second = NewSession("Second", first.CreatedAt.AddMinutes(1));
        Save(model, first);
        Save(model, second);
        await model.NavigateAsync(first.Id, Guid.Empty);
        model.Notes = "First meeting only";

        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = model.RunAsync(() => release.Task);
        var save = model.SaveNotesAsync();
        model.SelectedSession = model.Sessions.Single(item => item.Id == second.Id);
        release.SetResult();
        await Task.WhenAll(pending, save);
        await model.RunAsync(() => Task.CompletedTask);

        Assert.Equal(new MeetingNotesSnapshot("First meeting only", 1), await model.Runtime.NotesAsync(first.Id));
        Assert.Equal(new MeetingNotesSnapshot("", 0), await model.Runtime.NotesAsync(second.Id));
        Assert.Empty(model.Notes);
        Assert.False(model.HasUnsavedNotes);
    }

    [AvaloniaFact]
    public async Task SelectionChangeHidesThePreviousMeetingWhileTheNextReadIsPending()
    {
        await using var model = await OpenAsync();
        var first = NewSession("First", DateTimeOffset.UtcNow);
        var second = NewSession("Second", first.CreatedAt.AddMinutes(1));
        var source = Segment(first.Id, "First meeting transcript");
        Save(model, first with { SegmentCount = 1 }, source);
        Save(model, second);
        await model.NavigateAsync(first.Id, source.SegmentId);
        model.Notes = "First meeting draft";

        model.SelectedSession = model.Sessions.Single(item => item.Id == second.Id);

        Assert.Empty(model.Notes);
        Assert.Empty(model.Transcript);
        Assert.Null(model.SelectedLine);
        Assert.False(model.CanEditNotes);
        await model.NavigateAsync(first.Id, source.SegmentId);
        Assert.Equal("First meeting draft", model.Notes);
        Assert.Equal(source.SegmentId, model.SelectedLine?.Id);
    }

    [AvaloniaFact]
    public async Task LongTranscriptCanReadPanelsWithAnOlderSegmentSelected()
    {
        await using var model = await OpenAsync();
        var session = NewSession("Long transcript", DateTimeOffset.UtcNow);
        var segments = Enumerable.Range(0, 101).Select(index => Segment(session.Id, "Test utterance") with
        {
            Start = TimeSpan.FromSeconds(index),
            End = TimeSpan.FromSeconds(index + 1)
        }).ToArray();
        Save(model, session with { SegmentCount = segments.Length }, segments);

        await model.NavigateAsync(session.Id, segments[0].SegmentId);
        await model.RefreshSelectedAsync();

        Assert.False(model.HasError, model.Error);
        Assert.Equal(101, model.Transcript.Count);
        Assert.Equal(segments[0].SegmentId, model.SelectedLine?.Id);
    }

    [AvaloniaFact]
    public async Task NavigateOpensTheExactSourceOutsideTheFirstArchivePage()
    {
        await using var model = await OpenAsync();
        var oldest = NewSession("Old search result", DateTimeOffset.UtcNow.AddDays(-30));
        var source = Segment(oldest.Id, "The source outside the first page.");
        Save(model, oldest with
        {
            SegmentCount = 1
        }, source);
        for (var index = 0; index < 101; index++)
            Save(model, NewSession("Newer archive " + index, oldest.CreatedAt.AddDays(1).AddMinutes(index)));

        var firstPage = await model.Runtime.SessionsAsync();
        Assert.Equal(100, firstPage.Length);
        Assert.DoesNotContain(firstPage, session => session.Id == oldest.Id);

        await model.NavigateAsync(oldest.Id, source.SegmentId);

        Assert.False(model.HasError, model.Error);
        Assert.Equal(oldest.Id, model.SelectedSession?.Id);
        Assert.Equal(source.SegmentId, model.SelectedLine?.Id);
        Assert.Equal(source, Assert.Single(model.Transcript).Segment);
        await model.RefreshSelectedAsync();
        Assert.Equal(oldest.Id, model.SelectedSession?.Id);
        Assert.Equal(source.SegmentId, model.SelectedLine?.Id);
    }

    [AvaloniaFact]
    public async Task TelemetryRefreshKeepsRowsAndSelectionAndOnlyNotifiesForChangedSegments()
    {
        await using var model = await OpenAsync();
        var session = NewSession("Synthetic live telemetry", DateTimeOffset.UtcNow) with
        {
            State = SessionState.Running,
            FinishedAt = null,
            SegmentCount = 2,
            LastEventSequence = 1
        };
        var first = Segment(session.Id, "First source.");
        var second = Segment(session.Id, "Unchanged source.") with
        {
            Start = TimeSpan.FromSeconds(2),
            End = TimeSpan.FromSeconds(4)
        };
        Save(model, session, first, second);
        await model.NavigateAsync(session.Id, first.SegmentId);
        Assert.False(model.HasError, model.Error);
        var selected = model.Transcript.Single(line => line.Id == first.SegmentId);
        var unchanged = model.Transcript.Single(line => line.Id == second.SegmentId);
        var selectedTextChanges = 0;
        var unchangedChanges = 0;
        var collectionChanges = new List<NotifyCollectionChangedAction>();
        selected.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(TranscriptLineViewModel.Text))
                selectedTextChanges++;
        };
        unchanged.PropertyChanged += (_, _) => unchangedChanges++;
        model.Transcript.CollectionChanged += (_, args) => collectionChanges.Add(args.Action);

        Save(model, session with
        {
            LastEventSequence = 100
        });
        await model.RefreshSelectedAsync();

        Assert.False(model.HasError, model.Error);
        Assert.Same(selected, model.SelectedLine);
        Assert.Same(selected, model.Transcript[0]);
        Assert.Same(unchanged, model.Transcript[1]);
        Assert.Empty(collectionChanges);
        Assert.Equal(0, selectedTextChanges);
        Assert.Equal(0, unchangedChanges);

        var revised = first with
        {
            Text = "Corrected source.",
            Revision = 2
        };
        Save(model, session with
        {
            LastEventSequence = 101
        }, revised);
        await model.RefreshSelectedAsync();

        Assert.False(model.HasError, model.Error);
        Assert.Same(selected, model.SelectedLine);
        Assert.Same(selected, model.Transcript[0]);
        Assert.Equal(revised, selected.Segment);
        Assert.Same(unchanged, model.Transcript[1]);
        Assert.Empty(collectionChanges);
        Assert.Equal(1, selectedTextChanges);
        Assert.Equal(0, unchangedChanges);
    }

    [AvaloniaFact]
    public async Task RefreshLoadsExternalNotesWhenTheEditorHasNoDraft()
    {
        await using var model = await OpenAsync();
        var session = NewSession("External notes", DateTimeOffset.UtcNow);
        Save(model, session);
        await model.NavigateAsync(session.Id, Guid.Empty);
        Assert.False(model.HasUnsavedNotes);
        await model.Runtime.SaveNotesAsync(session.Id, "Updated through the shared notes operation", 0);

        await model.RefreshSelectedAsync();

        Assert.False(model.HasError, model.Error);
        Assert.Equal("Updated through the shared notes operation", model.Notes);
        Assert.False(model.HasUnsavedNotes);
        model.Notes = "Edited after the external update";
        await model.SaveNotesAsync();
        Assert.False(model.HasError, model.Error);
        Assert.Equal(new MeetingNotesSnapshot("Edited after the external update", 2), await model.Runtime.NotesAsync(session.Id));
    }

    [AvaloniaFact]
    public async Task RefreshPreservesAConflictingDraftUntilExplicitReload()
    {
        await using var model = await OpenAsync();
        var session = NewSession("Conflicting notes", DateTimeOffset.UtcNow);
        Save(model, session);
        await model.NavigateAsync(session.Id, Guid.Empty);
        model.Notes = "Local draft that must survive";
        await model.Runtime.SaveNotesAsync(session.Id, "External saved version", 0);

        await model.RefreshSelectedAsync();

        Assert.True(model.HasError);
        Assert.Contains("черновик", model.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Local draft that must survive", model.Notes);
        Assert.True(model.HasUnsavedNotes);
        Assert.Equal(new MeetingNotesSnapshot("External saved version", 1), await model.Runtime.NotesAsync(session.Id));

        await model.ReloadNotesAsync();

        Assert.False(model.HasError, model.Error);
        Assert.Equal("External saved version", model.Notes);
        Assert.False(model.HasUnsavedNotes);
        model.Notes = "Edited after explicit reload";
        await model.SaveNotesAsync();
        Assert.False(model.HasError, model.Error);
        Assert.Equal(new MeetingNotesSnapshot("Edited after explicit reload", 2), await model.Runtime.NotesAsync(session.Id));
    }

    [AvaloniaFact]
    public async Task SaveAllDraftsPersistsDifferentMeetingsWithTheirOwnCasRevisions()
    {
        await using var model = await OpenAsync();
        var first = NewSession("First notes draft", DateTimeOffset.UtcNow);
        var second = NewSession("Second notes draft", DateTimeOffset.UtcNow.AddMinutes(1));
        Save(model, first);
        Save(model, second);
        await model.Runtime.SaveNotesAsync(first.Id, "Existing first notes", 0);
        await model.NavigateAsync(first.Id, Guid.Empty);
        model.Notes = "First edited draft";
        await model.NavigateAsync(second.Id, Guid.Empty);
        model.Notes = "Second edited draft";
        Assert.True(model.HasUnsavedNotes);

        await model.SaveAllDraftsAsync();

        Assert.False(model.HasError, model.Error);
        Assert.False(model.HasUnsavedNotes);
        Assert.Equal(new MeetingNotesSnapshot("First edited draft", 2), await model.Runtime.NotesAsync(first.Id));
        Assert.Equal(new MeetingNotesSnapshot("Second edited draft", 1), await model.Runtime.NotesAsync(second.Id));
        await model.NavigateAsync(first.Id, Guid.Empty);
        Assert.Equal("First edited draft", model.Notes);
        model.Notes = "First edited again";
        await model.SaveNotesAsync();
        Assert.False(model.HasError, model.Error);
        Assert.Equal(new MeetingNotesSnapshot("First edited again", 3), await model.Runtime.NotesAsync(first.Id));
    }

    [AvaloniaFact]
    public async Task SaveAllDraftsConflictKeepsTheUncommittedDraftsAndSavedVersion()
    {
        await using var model = await OpenAsync();
        var first = NewSession("Conflicting first draft", DateTimeOffset.UtcNow);
        var second = NewSession("Uncommitted second draft", DateTimeOffset.UtcNow.AddMinutes(1));
        Save(model, first);
        Save(model, second);
        await model.NavigateAsync(first.Id, Guid.Empty);
        model.Notes = "First local draft";
        await model.NavigateAsync(second.Id, Guid.Empty);
        model.Notes = "Second local draft";
        await model.Runtime.SaveNotesAsync(first.Id, "First external version", 0);

        await model.SaveAllDraftsAsync();

        Assert.True(model.HasError);
        Assert.True(model.HasUnsavedNotes);
        Assert.Equal(new MeetingNotesSnapshot("First external version", 1), await model.Runtime.NotesAsync(first.Id));
        await model.NavigateAsync(first.Id, Guid.Empty);
        Assert.Equal("First local draft", model.Notes);
        await model.NavigateAsync(second.Id, Guid.Empty);
        Assert.Equal("Second local draft", model.Notes);
        model.DiscardDrafts();
        Assert.False(model.HasUnsavedNotes);
    }

    private static async Task<MainWindowViewModel> OpenAsync()
    {
        var fixture = new NoteTakerE2EFixture();
        var model = new MainWindowViewModel(fixture.Options);
        try
        {
            await model.InitializeAsync();
            Assert.False(model.HasError, model.Error);
            Assert.True(model.IsReady);
            return model;
        }
        catch { await model.DisposeAsync(); throw; }
    }

    private static SessionSnapshot NewSession(string title, DateTimeOffset createdAt)
        => new(Guid.NewGuid(), title, SessionState.Completed, new(), [new("audio", "wav", "synthetic.wav")],
            createdAt, createdAt.AddSeconds(5), 0, 0, null);

    private static TranscriptSegment Segment(Guid sessionId, string text)
        => new(Guid.NewGuid(), sessionId, "audio", TimeSpan.Zero, TimeSpan.FromSeconds(2), text, "en");

    private static void Save(MainWindowViewModel model, SessionSnapshot session, params TranscriptSegment[] segments)
        => model.Runtime.Control.Use(runtime =>
        {
            var archive = runtime.Services.GetRequiredService<IMeetingArchive>();
            archive.SaveSession(session);
            foreach (var segment in segments)
                archive.SaveSegment(segment);
            return true;
        });
}
