using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Sonatry.NoteTaker.ViewModels;
using Sonatry.NoteTaker.Views;
using Xunit;

namespace Sonatry.NoteTaker.Tests;

[Trait("Category", "NativeE2E")]
public sealed class MainWindowE2ETests
{
    [AvaloniaFact]
    public async Task PublicWavTranscriptNotesCasAudioExcerptAndReopenUseActualMainWindow()
    {
        var fixture = new NoteTakerE2EFixture();
        var model = new MainWindowViewModel(fixture.Options);
        var errors = ObserveErrors(model);
        var window = new MainWindow(model);
        Guid sessionId;
        Guid segmentId;
        string[] recognized;
        string clipPath;
        const string notes = "Public JFK fixture: verify the quoted source before acting.";
        window.Show();
        try
        {
            await UntilAsync(() => model.IsReady && !model.IsBusy, model);
            Assert.Empty(model.Sessions);
            await model.ImportAsync(fixture.WavPath);
            await UntilAsync(() => model.SelectedSession?.Snapshot.State == SessionState.Completed &&
                model.Transcript.Count == 3 && !model.IsBusy, model);
            sessionId = model.SelectedSession!.Id;
            recognized = model.Transcript.Select(line => line.Text).ToArray();
            Assert.Contains("Americans", string.Join(" ", recognized), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("country", string.Join(" ", recognized), StringComparison.OrdinalIgnoreCase);
            var transcript = BoundList(window, model.Transcript);
            Assert.Equal(3, transcript.Items.Count);
            transcript.SelectedItem = model.Transcript[1];
            Dispatcher.UIThread.RunJobs();
            segmentId = model.Transcript[1].Id;
            Assert.Equal(segmentId, model.SelectedLine?.Id);
            await Task.Delay(1200);
            Assert.Equal(sessionId, model.SelectedSession?.Id);
            Assert.Equal(segmentId, model.SelectedLine?.Id);
            Assert.Equal(3, transcript.Items.Count);

            model.Notes = notes;
            await model.SaveNotesAsync();
            var saved = await model.Runtime.NotesAsync(sessionId);
            Assert.Equal(notes, saved.Text);
            Assert.Equal(1, saved.Revision);
            var conflict = await Assert.ThrowsAsync<SonatryException>(() => model.Runtime.SaveNotesAsync(sessionId, "Stale update", 0));
            Assert.Equal("revision_conflict", conflict.Code);
            Assert.Equal(saved, await model.Runtime.NotesAsync(sessionId));

            clipPath = await model.AudioExcerptAsync();
            Assert.StartsWith(fixture.DirectoryPath + Path.DirectorySeparatorChar, Path.GetFullPath(clipPath), StringComparison.Ordinal);
            var clip = await File.ReadAllBytesAsync(clipPath);
            Assert.True(clip.Length > 44);
            Assert.Equal("RIFF", Encoding.ASCII.GetString(clip, 0, 4));
            Assert.Equal("WAVE", Encoding.ASCII.GetString(clip, 8, 4));
            var meter = await model.Runtime.Actions.Panel(model.Runtime.Actor, "metered-wav.meter", "session", sessionId, CancellationToken.None);
            Assert.Null(meter.Error);
            Assert.Contains(meter.Content!.Blocks, block => block.Kind == "line" && block.Series?.Any(series => series.Points.Count > 0) == true);
            Assert.Contains(meter.Content.Blocks, block => block.Kind == "histogram" && block.Series?.Any(series => series.Points.Count > 0) == true);
            var panel = new ModulePanelView(meter);
            var panelWindow = new Window { Content = panel, Width = 720, Height = 720 };
            panelWindow.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                panel.Measure(new Size(720, 720));
                panel.Arrange(new Rect(0, 0, 720, 720));
                using var image = new RenderTargetBitmap(new PixelSize(720, 720), new Vector(96, 96));
                image.Render(panel);
                image.Save(Path.Combine(fixture.DirectoryPath, "actual-audio-meter.png"), PngBitmapEncoderOptions.Default);
                fixture.WriteEvidence("actual-audio-meter", meter);
            }
            finally { panelWindow.Close(); }
            Assert.Empty(errors);
        }
        finally { await CloseAsync(window); }

        var reopened = new MainWindowViewModel(fixture.Options);
        var reopenErrors = ObserveErrors(reopened);
        var reopenedWindow = new MainWindow(reopened);
        reopenedWindow.Show();
        try
        {
            await UntilAsync(() => reopened.IsReady && !reopened.IsBusy && reopened.Transcript.Count == 3, reopened);
            Assert.Single(reopened.Sessions);
            Assert.Equal(sessionId, reopened.SelectedSession?.Id);
            Assert.Equal(SessionState.Completed, reopened.SelectedSession?.Snapshot.State);
            Assert.Equal(recognized, reopened.Transcript.Select(line => line.Text));
            Assert.Equal(notes, reopened.Notes);
            Assert.Equal(1, (await reopened.Runtime.NotesAsync(sessionId)).Revision);
            Assert.Empty(reopenErrors);
            fixture.WriteEvidence("reopen", new
            {
                sessionId,
                segmentId,
                recognized,
                notes,
                clipPath,
                notesRevision = 1,
                restored = true,
                errors,
                reopenErrors,
                hostId = reopened.Runtime.Control.Id
            });
        }
        finally { await CloseAsync(reopenedWindow); }
    }

    [AvaloniaFact]
    public async Task TwoPublicImportsKeepSelectedMeetingAndSeparateNoteDraftsAcrossPolling()
    {
        var fixture = new NoteTakerE2EFixture();
        var model = new MainWindowViewModel(fixture.Options);
        var errors = ObserveErrors(model);
        var window = new MainWindow(model);
        window.Show();
        try
        {
            await UntilAsync(() => model.IsReady && !model.IsBusy, model);
            await model.ImportAsync(fixture.WavPath);
            var first = model.SelectedSession!.Id;
            await model.ImportAsync(fixture.CopySecondWav());
            var second = model.SelectedSession!.Id;
            Assert.NotEqual(first, second);
            await UntilAsync(() => model.Sessions.Count == 2 && !model.IsBusy &&
                model.Sessions.All(session => session.Snapshot.State == SessionState.Completed) && model.Transcript.Count == 3, model);
            var sessions = BoundList(window, model.Sessions);
            sessions.SelectedItem = model.Sessions.Single(session => session.Id == first);
            await UntilAsync(() => model.SelectedSession?.Id == first && !model.IsBusy &&
                model.Transcript.Count == 3 && model.Transcript.All(line => line.Segment.SessionId == first), model);
            model.Notes = "First meeting draft";

            sessions.SelectedItem = model.Sessions.Single(session => session.Id == second);
            await UntilAsync(() => model.SelectedSession?.Id == second && !model.IsBusy &&
                model.Transcript.Count == 3 && model.Transcript.All(line => line.Segment.SessionId == second), model);
            Assert.Equal("", model.Notes);
            model.Notes = "Second meeting draft";

            sessions.SelectedItem = model.Sessions.Single(session => session.Id == first);
            await UntilAsync(() => model.SelectedSession?.Id == first && !model.IsBusy && model.Notes == "First meeting draft", model);
            await model.SaveNotesAsync();
            Assert.Equal("First meeting draft", (await model.Runtime.NotesAsync(first)).Text);
            Assert.Equal("", (await model.Runtime.NotesAsync(second)).Text);

            sessions.SelectedItem = model.Sessions.Single(session => session.Id == second);
            await UntilAsync(() => model.SelectedSession?.Id == second && !model.IsBusy && model.Notes == "Second meeting draft", model);
            await model.SaveNotesAsync();
            await Task.Delay(1200);
            Assert.Equal(second, model.SelectedSession?.Id);
            Assert.Equal(3, model.Transcript.Count);
            Assert.All(model.Transcript, line => Assert.Equal(second, line.Segment.SessionId));
            Assert.Equal("Second meeting draft", (await model.Runtime.NotesAsync(second)).Text);
            Assert.Equal("First meeting draft", (await model.Runtime.NotesAsync(first)).Text);
            Assert.Empty(errors);
            fixture.WriteEvidence("selection", new
            {
                first,
                second,
                selected = model.SelectedSession?.Id,
                errors,
                firstNotes = (await model.Runtime.NotesAsync(first)).Text,
                secondNotes = (await model.Runtime.NotesAsync(second)).Text
            });
        }
        finally { await CloseAsync(window); }
    }

    private static List<string> ObserveErrors(MainWindowViewModel model)
    {
        var errors = new List<string>();
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainWindowViewModel.Error) && model.HasError)
                errors.Add(model.Error);
        };
        return errors;
    }

    private static ListBox BoundList(Window window, object source)
        => Assert.Single(window.GetLogicalDescendants().OfType<ListBox>().Distinct(), list => ReferenceEquals(list.ItemsSource, source));

    private static async Task UntilAsync(Func<bool> ready, MainWindowViewModel model)
    {
        var elapsed = Stopwatch.StartNew();
        while (!ready())
        {
            if (model.HasError)
                throw new InvalidOperationException(model.Error);
            if (elapsed.Elapsed > TimeSpan.FromSeconds(90))
                throw new TimeoutException("NoteTaker did not reach the expected state. " + model.Status + " " + model.Error);
            await Task.Delay(50);
        }
    }

    private static async Task CloseAsync(Window window)
    {
        if (!window.IsVisible)
            return;
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        window.Close();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }
}
