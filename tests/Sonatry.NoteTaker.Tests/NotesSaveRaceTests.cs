using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Microsoft.Extensions.DependencyInjection;
using Sonatry.NoteTaker.ViewModels;
using Xunit;

namespace Sonatry.NoteTaker.Tests;

public sealed class NotesSaveRaceTests
{
    [AvaloniaFact]
    public async Task EditDuringPendingSaveSurvivesSessionSwitchAndUsesTheNewCasRevision()
    {
        var fixture = new NoteTakerE2EFixture();
        var model = new MainWindowViewModel(fixture.Options);
        var window = new MainWindow(model);
        window.Show();
        try
        {
            await UntilAsync(() => model.IsReady && !model.IsBusy, model);
            var first = Guid.NewGuid();
            var second = Guid.NewGuid();
            model.Runtime.Control.Use(runtime =>
            {
                var archive = runtime.Services.GetRequiredService<IMeetingArchive>();
                foreach (var id in new[] { first, second })
                    archive.SaveSession(new(id, "Synthetic notes " + id, SessionState.Completed, new(), [],
                        DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 0, 0, null));
                return true;
            });
            await model.RefreshSelectedAsync();
            model.SelectedSession = model.Sessions.Single(session => session.Id == first);
            await UntilAsync(() => model.CanEditNotes && model.SelectedSession?.Id == first, model);
            model.Notes = "The text captured by the first save";

            using var release = new ManualResetEventSlim();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var holder = Task.Run(() => model.Runtime.Control.Use(_ =>
            {
                entered.TrySetResult();
                if (!release.Wait(TimeSpan.FromSeconds(10)))
                    throw new TimeoutException("The notes save gate was not released.");
                return true;
            }));
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                var save = model.SaveNotesAsync();
                Assert.False(save.IsCompleted);
                Assert.True(model.IsBusy);
                model.Notes = "Newer draft entered while persistence waits";
                release.Set();
                await save;
                await holder;
            }
            finally { release.Set(); await holder; }
            Assert.False(model.HasError, model.Error);
            var persisted = await model.Runtime.NotesAsync(first);
            Assert.Equal("The text captured by the first save", persisted.Text);
            Assert.Equal(1, persisted.Revision);

            model.SelectedSession = model.Sessions.Single(session => session.Id == second);
            await UntilAsync(() => model.CanEditNotes && model.SelectedSession?.Id == second && model.Notes == "", model);
            model.SelectedSession = model.Sessions.Single(session => session.Id == first);
            await UntilAsync(() => model.CanEditNotes && model.SelectedSession?.Id == first && model.Notes == "Newer draft entered while persistence waits", model);
            await model.SaveNotesAsync();
            Assert.False(model.HasError, model.Error);
            persisted = await model.Runtime.NotesAsync(first);
            Assert.Equal("Newer draft entered while persistence waits", persisted.Text);
            Assert.Equal(2, persisted.Revision);
            Assert.Equal("", (await model.Runtime.NotesAsync(second)).Text);
        }
        finally { await CloseAsync(window); }
    }

    private static async Task UntilAsync(Func<bool> ready, MainWindowViewModel model)
    {
        var watch = Stopwatch.StartNew();
        while (!ready())
        {
            Assert.False(model.HasError, model.Error);
            if (watch.Elapsed > TimeSpan.FromSeconds(10))
                throw new TimeoutException("The notes editor did not reach the expected state.");
            await Task.Delay(20);
        }
    }
    private static async Task CloseAsync(Window window)
    {
        if (!window.IsVisible)
            return;
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        window.Close();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }
}
