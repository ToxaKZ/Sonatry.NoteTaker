using System.Diagnostics;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Sonatry.Data.Net;
using Sonatry.NoteTaker.ViewModels;
using Xunit;

namespace Sonatry.NoteTaker.Tests;

public sealed class SessionListBindingTests
{
    [AvaloniaFact]
    public async Task PrependingANewMeetingPreservesTheOlderRowsCreatedAtAndBoundSubtitle()
    {
        var fixture = new NoteTakerE2EFixture();
        var model = new MainWindowViewModel(fixture.Options);
        var window = new MainWindow(model);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        window.Show();
        try
        {
            await UntilAsync(() => model.IsReady && !model.IsBusy, model);
            var created = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            var older = Session("Older synthetic meeting", created.AddHours(-1));
            var newer = Session("Newer synthetic meeting", created);
            Save(model, older);
            await model.RefreshSelectedAsync();
            var list = Assert.Single(window.GetLogicalDescendants().OfType<ListBox>(), item => ReferenceEquals(item.ItemsSource, model.Sessions));
            window.UpdateLayout();
            await UntilAsync(() => list.ContainerFromIndex(0) is ListBoxItem, model);
            var originalModel = Assert.Single(model.Sessions);
            var originalContainer = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0));
            var originalText = Subtitle(originalContainer);
            Assert.Same(originalModel, originalContainer.DataContext);
            Assert.Equal(ExpectedSubtitle(older), originalText.Text);

            Save(model, newer);
            await model.RefreshSelectedAsync();
            var polled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            originalModel.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(SessionItemViewModel.Snapshot))
                    polled.TrySetResult();
            };
            await polled.Task.WaitAsync(TimeSpan.FromSeconds(5));
            window.UpdateLayout();
            await UntilAsync(() => list.ItemCount == 2 && list.ContainerFromIndex(1) is ListBoxItem, model);
            await Task.Delay(20);
            window.UpdateLayout();
            var newContainer = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0));
            var oldContainer = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(1));
            var newModel = Assert.IsType<SessionItemViewModel>(newContainer.DataContext);
            var oldModel = Assert.IsType<SessionItemViewModel>(oldContainer.DataContext);
            var newText = Subtitle(newContainer);
            var oldText = Subtitle(oldContainer);
            var runtimeSnapshots = await model.Runtime.SessionsAsync();
            var oldArchive = model.Runtime.Control.Use(runtime => runtime.Services.GetRequiredService<IMeetingArchive>().Get(older.Id).Session);
            var newArchive = model.Runtime.Control.Use(runtime => runtime.Services.GetRequiredService<IMeetingArchive>().Get(newer.Id).Session);
            var oldDisplayed = oldText.Text;
            var newDisplayed = newText.Text;
            var oldTextDataContext = oldText.DataContext;
            var newTextDataContext = newText.DataContext;
            window.Close();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(20));
            using var data = DataStore.Open(Path.Combine(fixture.DirectoryPath, "meetings.db"));
            var oldData = data.GetSession(older.Id);
            var newData = data.GetSession(newer.Id);
            fixture.WriteEvidence("session-list-prepend", new
            {
                sameContainer = ReferenceEquals(newContainer, oldContainer),
                itemIds = list.Items.OfType<SessionItemViewModel>().Select(item => item.Id).ToArray(),
                newContainerContentId = (newContainer.Content as SessionItemViewModel)?.Id,
                oldContainerContentId = (oldContainer.Content as SessionItemViewModel)?.Id,
                originalModel = new
                {
                    originalModel.Id,
                    originalModel.Snapshot.CreatedAt,
                    originalModel.Subtitle
                },
                older = new
                {
                    expectedCreatedAt = older.CreatedAt,
                    dataCreatedAt = oldData.GetProperty("createdAt").GetDateTimeOffset(),
                    metadataCreatedAt = oldData.GetProperty("metadata").GetProperty("snapshot").GetProperty("createdAt").GetDateTimeOffset(),
                    archiveCreatedAt = oldArchive.CreatedAt,
                    runtimeCreatedAt = runtimeSnapshots.Single(snapshot => snapshot.Id == older.Id).CreatedAt,
                    oldModel.Id,
                    modelCreatedAt = oldModel.Snapshot.CreatedAt,
                    oldModel.Subtitle,
                    text = oldDisplayed,
                    textDataContextId = (oldTextDataContext as SessionItemViewModel)?.Id
                },
                newer = new
                {
                    expectedCreatedAt = newer.CreatedAt,
                    dataCreatedAt = newData.GetProperty("createdAt").GetDateTimeOffset(),
                    metadataCreatedAt = newData.GetProperty("metadata").GetProperty("snapshot").GetProperty("createdAt").GetDateTimeOffset(),
                    archiveCreatedAt = newArchive.CreatedAt,
                    runtimeCreatedAt = runtimeSnapshots.Single(snapshot => snapshot.Id == newer.Id).CreatedAt,
                    newModel.Id,
                    modelCreatedAt = newModel.Snapshot.CreatedAt,
                    newModel.Subtitle,
                    text = newDisplayed,
                    textDataContextId = (newTextDataContext as SessionItemViewModel)?.Id
                }
            });

            Assert.Equal([newer.Id, older.Id], model.Sessions.Select(item => item.Id));
            Assert.Same(originalModel, oldModel);
            Assert.Same(originalModel, model.SelectedSession);
            Assert.Same(originalModel, list.SelectedItem);
            Assert.Equal(1, list.SelectedIndex);
            Assert.True(oldContainer.IsSelected);
            Assert.False(newContainer.IsSelected);
            foreach (var expected in new[] { older, newer })
            {
                var row = model.Sessions.Single(item => item.Id == expected.Id);
                var stored = data.GetSession(expected.Id);
                Assert.Equal(expected.CreatedAt, stored.GetProperty("createdAt").GetDateTimeOffset());
                Assert.Equal(expected.CreatedAt, stored.GetProperty("metadata").GetProperty("snapshot").GetProperty("createdAt").GetDateTimeOffset());
                Assert.Equal(expected.CreatedAt, runtimeSnapshots.Single(snapshot => snapshot.Id == expected.Id).CreatedAt);
                Assert.Equal(expected.CreatedAt, row.Snapshot.CreatedAt);
                Assert.Equal(ExpectedSubtitle(expected), row.Subtitle);
            }
            Assert.Equal(older.CreatedAt, oldArchive.CreatedAt);
            Assert.Equal(newer.CreatedAt, newArchive.CreatedAt);
            Assert.Equal(older.Id, oldModel.Id);
            Assert.Equal(newer.Id, newModel.Id);
            Assert.Same(oldModel, oldTextDataContext);
            Assert.Same(newModel, newTextDataContext);
            Assert.Equal(ExpectedSubtitle(older), oldDisplayed);
            Assert.Equal(ExpectedSubtitle(newer), newDisplayed);
            Assert.NotEqual(oldDisplayed, newDisplayed);
        }
        finally
        {
            model.DiscardDrafts();
            if (window.IsVisible)
            {
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(20));
            }
        }
    }

    private static TextBlock Subtitle(ListBoxItem container)
        => Assert.Single(container.GetVisualDescendants().OfType<TextBlock>(), block => AutomationProperties.GetAutomationId(block) == "meeting-subtitle");

    private static string ExpectedSubtitle(SessionSnapshot session)
        => $"{session.CreatedAt.ToLocalTime():dd MMM, HH:mm} · {UiText.Count(session.SegmentCount, "реплика", "реплики", "реплик")}";

    private static SessionSnapshot Session(string title, DateTimeOffset createdAt)
        => new(Guid.NewGuid(), title, SessionState.Completed, new(), [], createdAt, createdAt.AddMinutes(1), 0, 0, null);

    private static void Save(MainWindowViewModel model, SessionSnapshot snapshot)
        => model.Runtime.Control.Use(runtime =>
        {
            runtime.Services.GetRequiredService<IMeetingArchive>().SaveSession(snapshot);
            return true;
        });

    private static async Task UntilAsync(Func<bool> ready, MainWindowViewModel model)
    {
        var elapsed = Stopwatch.StartNew();
        while (!ready())
        {
            Assert.False(model.HasError, model.Error);
            if (elapsed.Elapsed > TimeSpan.FromSeconds(10))
                throw new TimeoutException("The meeting ListBox did not realize its bound rows.");
            await Task.Delay(20);
        }
    }
}
