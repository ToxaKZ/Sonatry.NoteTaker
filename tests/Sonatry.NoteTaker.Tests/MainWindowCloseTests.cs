using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Microsoft.Extensions.DependencyInjection;
using Sonatry.NoteTaker.ViewModels;
using Sonatry.NoteTaker.Views;
using Xunit;

namespace Sonatry.NoteTaker.Tests;

public sealed class MainWindowCloseTests
{
    [AvaloniaFact]
    public async Task CancelKeepsTheHostAndDraftThenSaveAllClosesAndPersistsAcrossReopen()
    {
        var fixture = new NoteTakerE2EFixture();
        var model = new MainWindowViewModel(fixture.Options);
        var window = new MainWindow(model);
        var closed = Closed(window);
        window.Show();
        var sessionId = Guid.NewGuid();
        try
        {
            await ReadyAsync(model);
            Seed(model, sessionId);
            await model.NavigateAsync(sessionId, Guid.Empty);
            model.Notes = "Draft retained after cancelling close";

            var prompt = await RequestCloseAsync(window);
            Click(prompt, "Отмена");
            await UntilAsync(() => !prompt.IsVisible);
            await model.RefreshSelectedAsync();

            Assert.True(window.IsVisible);
            Assert.False(closed.Task.IsCompleted);
            Assert.False(model.HasError, model.Error);
            Assert.True(model.HasUnsavedNotes);
            Assert.Equal("Draft retained after cancelling close", model.Notes);
            Assert.Equal(new MeetingNotesSnapshot("", 0), await model.Runtime.NotesAsync(sessionId));

            prompt = await RequestCloseAsync(window);
            Click(prompt, "Сохранить все");
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(20));

            Assert.False(window.IsVisible);
            Assert.False(model.HasUnsavedNotes);
        }
        finally { await CleanupAsync(window, model); }

        var reopenedModel = new MainWindowViewModel(fixture.Options);
        var reopenedWindow = new MainWindow(reopenedModel);
        reopenedWindow.Show();
        try
        {
            await ReadyAsync(reopenedModel);
            await reopenedModel.NavigateAsync(sessionId, Guid.Empty);
            Assert.False(reopenedModel.HasError, reopenedModel.Error);
            Assert.Equal("Draft retained after cancelling close", reopenedModel.Notes);
            Assert.False(reopenedModel.HasUnsavedNotes);
            Assert.Equal(new MeetingNotesSnapshot("Draft retained after cancelling close", 1), await reopenedModel.Runtime.NotesAsync(sessionId));
        }
        finally { await CleanupAsync(reopenedWindow, reopenedModel); }
    }

    [AvaloniaFact]
    public async Task SaveAllConflictKeepsTheMainWindowOpenAndPreservesTheDraft()
    {
        var fixture = new NoteTakerE2EFixture();
        var model = new MainWindowViewModel(fixture.Options);
        var window = new MainWindow(model);
        var closed = Closed(window);
        window.Show();
        try
        {
            await ReadyAsync(model);
            var sessionId = Guid.NewGuid();
            Seed(model, sessionId);
            await model.NavigateAsync(sessionId, Guid.Empty);
            model.Notes = "Unsaved draft with a stale revision";
            await model.Runtime.SaveNotesAsync(sessionId, "Saved by another operation", 0);

            var prompt = await RequestCloseAsync(window);
            Click(prompt, "Сохранить все");
            await UntilAsync(() => !prompt.IsVisible && model.HasError && !model.IsBusy);

            Assert.True(window.IsVisible);
            Assert.False(closed.Task.IsCompleted);
            Assert.True(model.HasUnsavedNotes);
            Assert.Equal("Unsaved draft with a stale revision", model.Notes);
            Assert.Equal(new MeetingNotesSnapshot("Saved by another operation", 1), await model.Runtime.NotesAsync(sessionId));

            model.DiscardDrafts();
            Assert.False(model.HasUnsavedNotes);
            window.Close();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(20));
        }
        finally { await CleanupAsync(window, model); }
    }

    private static void Seed(MainWindowViewModel model, Guid sessionId)
        => model.Runtime.Control.Use(runtime =>
        {
            runtime.Services.GetRequiredService<IMeetingArchive>().SaveSession(new(sessionId, "Synthetic close-dialog meeting",
                SessionState.Completed, new(), [], DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 0, 0, null));
            return true;
        });

    private static async Task ReadyAsync(MainWindowViewModel model)
    {
        await UntilAsync(() => model.IsReady && !model.IsBusy || model.HasError);
        Assert.False(model.HasError, model.Error);
    }

    private static async Task<UnsavedNotesWindow> RequestCloseAsync(MainWindow window)
    {
        window.Close();
        await UntilAsync(() => window.OwnedWindows.OfType<UnsavedNotesWindow>().Any(prompt => prompt.IsVisible));
        return Assert.Single(window.OwnedWindows.OfType<UnsavedNotesWindow>(), prompt => prompt.IsVisible);
    }

    private static void Click(Window window, string label)
        => Assert.Single(window.GetLogicalDescendants().OfType<Button>(), button => Equals(button.Content, label))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static TaskCompletionSource Closed(Window window)
    {
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        return closed;
    }

    private static async Task CleanupAsync(MainWindow window, MainWindowViewModel model)
    {
        if (!window.IsVisible)
            return;
        foreach (var prompt in window.OwnedWindows.OfType<UnsavedNotesWindow>().ToArray())
            prompt.Close();
        model.DiscardDrafts();
        await Task.Yield();
        var closed = Closed(window);
        window.Close();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    private static async Task UntilAsync(Func<bool> ready)
    {
        var watch = Stopwatch.StartNew();
        while (!ready())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(10))
                throw new TimeoutException("The close-dialog flow did not reach the expected state.");
            await Task.Delay(20);
        }
    }
}
