using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Sonatry.NoteTaker.Services;
using Sonatry.NoteTaker.ViewModels;
using Sonatry.NoteTaker.Views;
using Xunit;

namespace Sonatry.NoteTaker.Tests;

public sealed class NewUiRegressionTests
{
    [AvaloniaFact]
    public async Task ClosingAdvancedOperationsRefreshesModulesWithoutLosingAnUnrelatedDraft()
    {
        var (_, model, window) = await OpenAsync();
        try
        {
            Input<Button>(window, "open-settings").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => window.OwnedWindows.OfType<SettingsWindow>().Any(dialog => dialog.IsVisible), model);
            var settings = Assert.Single(window.OwnedWindows.OfType<SettingsWindow>());
            Input<TabControl>(settings, "settings-tabs").SelectedIndex = 1;
            var modules = Input<ListBox>(settings, "settings-modules");
            await UntilAsync(() => modules.Items.Contains("energy-vad"), model);
            modules.SelectedItem = "energy-vad";
            Layout(settings);
            var editor = Assert.Single(settings.GetLogicalDescendants().OfType<PluginSettingsEditor>().Distinct());
            editor.Fields[0].Value = "unsaved";

            Input<Button>(settings, "settings-operations").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => settings.OwnedWindows.OfType<OperationWindow>().Any(dialog => dialog.IsVisible), model);
            var operations = Assert.Single(settings.OwnedWindows.OfType<OperationWindow>());
            var commands = Assert.IsType<OperationWindowViewModel>(operations.DataContext);
            commands.Search = "config.mutate";
            commands.Input = """{"operation":"addPlugin","id":"parakeet-ru","type":"parakeet"}""";
            await commands.InvokeAsync();
            Assert.Contains("parakeet-ru", commands.Output);
            operations.Close();
            await UntilAsync(() => modules.Items.Contains("parakeet-ru"), model);

            Assert.Equal("energy-vad", modules.SelectedItem);
            Assert.Same(editor, Assert.Single(settings.GetLogicalDescendants().OfType<PluginSettingsEditor>().Distinct()));
            Assert.Equal("unsaved", editor.Fields[0].Value);
        }
        finally { await CloseAsync(window, model); }
    }

    [AvaloniaFact]
    public async Task WelcomeMeetingAndDeletedMeetingExposeTheRightWorkspaceAndPersistNotes()
    {
        var (_, model, window) = await OpenAsync();
        try
        {
            var hostId = model.Runtime.Control.Id;
            var welcome = Input<Grid>(window, "welcome-view");
            var workspace = Input<Grid>(window, "meeting-workspace");
            Assert.True(welcome.IsEffectivelyVisible);
            Assert.False(workspace.IsEffectivelyVisible);
            Assert.False(model.HasSessions);
            foreach (var id in new[] { "new-meeting", "import-audio", "open-search", "open-settings" })
                Assert.True(Input<Button>(window, id).IsEnabled);

            var source = Seed(model, "Synthetic meeting workflow");
            await model.NavigateAsync(source.SessionId, source.SegmentId);
            Layout(window);
            Assert.False(welcome.IsEffectivelyVisible);
            Assert.True(workspace.IsEffectivelyVisible);
            Assert.True(model.HasSessions);
            Assert.True(model.HasSelectedLine);
            Assert.Contains("1 реплика", model.MeetingSubtitle);
            var tabs = window.FindControl<TabControl>("WorkspaceTabs")!;
            Assert.Equal(new[] { "Расшифровка", "Заметки", "Итоги" }, tabs.Items.OfType<TabItem>().Select(tab => tab.Header));
            tabs.SelectedIndex = 1;
            Layout(window);
            var notes = Input<TextBox>(window, "meeting-notes");
            Assert.True(notes.IsEffectivelyVisible);
            Assert.True(notes.IsEnabled);
            notes.Text = "Notes entered in the actual meeting editor";
            await UntilAsync(() => model.HasCurrentNotesDraft && model.Notes == notes.Text, model);
            Assert.Contains("несохранённые", model.NotesStatus);
            Input<Button>(window, "save-notes").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => !model.HasUnsavedNotes && !model.IsBusy, model);
            Assert.Equal(new MeetingNotesSnapshot(notes.Text!, 1), await model.Runtime.NotesAsync(source.SessionId));

            model.Runtime.Control.Use(runtime => { runtime.Services.GetRequiredService<IMeetingArchive>().Delete(source.SessionId); return true; });
            await model.RefreshSelectedAsync();
            Layout(window);
            Assert.True(welcome.IsEffectivelyVisible);
            Assert.False(workspace.IsEffectivelyVisible);
            Assert.False(model.HasSessions);
            Assert.False(model.HasSession);
            Assert.False(model.HasSelectedLine);
            Assert.False(model.CanEditNotes);
            Assert.Empty(model.Transcript);
            Assert.Equal(hostId, model.Runtime.Control.Id);
        }
        finally { await CloseAsync(window, model); }
    }

    [AvaloniaFact]
    public async Task OverflowAndDetailsPreserveTheSelectedSourceAndUnsavedNotesInTheSameHost()
    {
        var (_, model, window) = await OpenAsync();
        try
        {
            var source = Seed(model, "Synthetic context actions");
            await model.NavigateAsync(source.SessionId, source.SegmentId);
            var hostId = model.Runtime.Control.Id;
            var revision = (await model.Runtime.ConfigurationAsync()).Revision;
            var selectedSession = model.SelectedSession;
            var selectedLine = model.SelectedLine;
            model.Notes = "Draft preserved while opening meeting controls";
            var inspector = window.FindControl<ScrollViewer>("InspectorScroll")!;
            Assert.False(model.IsDetailsOpen);
            Assert.False(inspector.IsEffectivelyVisible);
            Layout(window);
            PointerClick(window, Input<ToggleButton>(window, "toggle-details"));
            await UntilAsync(() => model.IsDetailsOpen, model);
            Layout(window);
            Assert.True(inspector.IsEffectivelyVisible);

            var more = Input<Button>(window, "meeting-more");
            var menu = Assert.IsType<MenuFlyout>(more.Flyout);
            PointerClick(window, more);
            await UntilAsync(() => menu.IsOpen, model);
            var profiles = MenuItem(menu, "open-profiles");
            Assert.True(profiles.IsEnabled);
            Assert.True(MenuItem(menu, "open-tasks").IsEnabled);
            Assert.True(MenuItem(menu, "open-operations").IsEnabled);
            Assert.False(MenuItem(menu, "cancel-session").IsEnabled);
            menu.Hide();
            profiles.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent));
            await UntilAsync(() => window.OwnedWindows.OfType<ProfilesWindow>().Any(dialog => dialog.IsVisible), model);
            Assert.Single(window.OwnedWindows.OfType<ProfilesWindow>()).Close();
            await UntilAsync(() => !window.OwnedWindows.Any(dialog => dialog.IsVisible) && !model.IsBusy, model);
            PointerClick(window, Input<ToggleButton>(window, "toggle-details"));
            await UntilAsync(() => !model.IsDetailsOpen, model);
            model.SelectedWorkspaceTab = 2;
            Layout(window);
            Assert.False(model.HasAnalysis);
            Assert.False(model.HasError, model.Error);
            model.SelectedWorkspaceTab = 1;
            Layout(window);

            Assert.Equal("Draft preserved while opening meeting controls", Input<TextBox>(window, "meeting-notes").Text);
            Assert.True(model.HasCurrentNotesDraft);
            Assert.Same(selectedSession, model.SelectedSession);
            Assert.Same(selectedLine, model.SelectedLine);
            Assert.Equal(new SourceReference(source.SegmentId, source.Revision), new SourceReference(model.SelectedLine!.Id, model.SelectedLine.Segment.Revision));
            Assert.Equal(hostId, model.Runtime.Control.Id);
            Assert.Equal(revision, (await model.Runtime.ConfigurationAsync()).Revision);
        }
        finally { await CloseAsync(window, model); }
    }

    [AvaloniaFact]
    public async Task EmptyArchiveSettingsExposeProfilesOperationsAndKeysOnlyForCredentialModules()
    {
        var (fixture, model, window) = await OpenAsync();
        try
        {
            Assert.Empty(model.Sessions);
            Assert.Null(model.SelectedSession);
            var hostId = model.Runtime.Control.Id;
            var revision = (await model.Runtime.ConfigurationAsync()).Revision;
            var configuration = await File.ReadAllBytesAsync(fixture.Options.ConfigurationPath);
            Input<Button>(window, "open-settings").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => window.OwnedWindows.OfType<SettingsWindow>().Any(dialog => dialog.IsVisible), model);
            var settings = Assert.Single(window.OwnedWindows.OfType<SettingsWindow>());
            Input<TabControl>(settings, "settings-tabs").SelectedIndex = 1;
            var modules = Input<ListBox>(settings, "settings-modules");
            await UntilAsync(() => modules.Items.Contains("energy-vad") && modules.Items.Contains("llm-meeting"), model);
            modules.SelectedItem = "energy-vad";
            Layout(settings);
            var editor = Assert.Single(settings.GetLogicalDescendants().OfType<PluginSettingsEditor>().Distinct());
            Assert.DoesNotContain(editor.Fields, field => field.IsCredentialReference);
            var key = Input<Button>(settings, "settings-provider-key");
            Assert.False(key.IsEffectivelyVisible);
            var groups = editor.Fields.Select(field => Input<Control>(editor, "setting-group-" + field.Parameter.Key)).ToArray();
            Assert.True(groups.Length >= 2);
            var first = Bounds(settings, groups[0]);
            var second = Bounds(settings, groups[1]);
            Assert.True(second.Top - first.Bottom >= 15.9, $"Field groups only have {second.Top - first.Bottom} pixels of separation.");
            foreach (var id in new[] { "settings-profiles", "settings-operations" })
                AssertReachable(settings, Input<Button>(settings, id));

            Input<Button>(settings, "settings-profiles").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => settings.OwnedWindows.OfType<ProfilesWindow>().Any(dialog => dialog.IsVisible), model);
            var profiles = Assert.Single(settings.OwnedWindows.OfType<ProfilesWindow>());
            var profileModel = Assert.IsType<ProfilesWindowViewModel>(profiles.DataContext);
            await UntilAsync(() => profileModel.Profiles.Count > 0 && !profileModel.IsBusy, model);
            Assert.Contains("local", profileModel.Profiles);
            profiles.Close();
            await UntilAsync(() => !profiles.IsVisible, model);

            Input<Button>(settings, "settings-operations").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => settings.OwnedWindows.OfType<OperationWindow>().Any(dialog => dialog.IsVisible), model);
            var operations = Assert.Single(settings.OwnedWindows.OfType<OperationWindow>());
            var operationModel = Assert.IsType<OperationWindowViewModel>(operations.DataContext);
            Assert.Contains(operationModel.Operations, operation => operation.Id == "config.get");
            operations.Close();
            await UntilAsync(() => !operations.IsVisible, model);

            modules.SelectedItem = "llm-meeting";
            Layout(settings);
            editor = Assert.Single(settings.GetLogicalDescendants().OfType<PluginSettingsEditor>().Distinct());
            Assert.Contains(editor.Fields, field => field.IsCredentialReference);
            Assert.True(key.IsEffectivelyVisible);
            Assert.True(key.IsEnabled);
            modules.SelectedItem = "energy-vad";
            Layout(settings);
            Assert.False(key.IsEffectivelyVisible);
            settings.Close();
            await UntilAsync(() => !settings.IsVisible && !model.IsBusy, model);

            Assert.Empty(await model.Runtime.SessionsAsync());
            Assert.Null(model.SelectedSession);
            Assert.Equal(hostId, model.Runtime.Control.Id);
            Assert.Equal(revision, (await model.Runtime.ConfigurationAsync()).Revision);
            Assert.Equal(configuration, await File.ReadAllBytesAsync(fixture.Options.ConfigurationPath));
            var credentials = Path.Combine(fixture.DirectoryPath, ".credentials");
            Assert.False(Directory.Exists(credentials) && Directory.EnumerateFiles(credentials, "*", SearchOption.AllDirectories).Any());
        }
        finally { await CloseAsync(window, model); }
    }

    [AvaloniaTheory]
    [InlineData(ThemePreference.Light)]
    [InlineData(ThemePreference.Dark)]
    public async Task BothThemesKeepMeetingActionsAndNotesUsableAtTheMinimumWindowSize(ThemePreference preference)
    {
        var (fixture, model, window) = await OpenAsync();
        var app = Assert.IsType<App>(Avalonia.Application.Current);
        var previous = app.RequestedThemeVariant;
        try
        {
            var source = Seed(model, string.Concat(Enumerable.Repeat("Длинное название встречи с командой и результатами обсуждения. ", 4)), SessionState.Running);
            await model.NavigateAsync(source.SessionId, source.SegmentId);
            var hostId = model.Runtime.Control.Id;
            var configuration = await File.ReadAllTextAsync(fixture.Options.ConfigurationPath);
            var themes = app.EnsureThemes(fixture.Options.ConfigurationPath);
            themes.SetPreference(preference);
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            Layout(window);
            var variant = preference == ThemePreference.Light ? ThemeVariant.Light : ThemeVariant.Dark;
            Assert.Equal(variant, window.ActualThemeVariant);
            Assert.Equal(Resource(app, "ContentBrush", variant), ColorOf(window.Background));
            Assert.Equal(Resource(app, "TextBrush", variant), ColorOf(window.Foreground));
            foreach (var id in new[] { "new-meeting", "import-audio", "open-search", "open-settings", "stop-session", "export-transcript", "meeting-more", "toggle-details" })
                AssertReachable(window, Input<Control>(window, id));
            var stop = Bounds(window, Input<Button>(window, "stop-session"));
            var export = Bounds(window, Input<Button>(window, "export-transcript"));
            var more = Bounds(window, Input<Button>(window, "meeting-more"));
            Assert.False(stop.Intersects(export));
            Assert.False(stop.Intersects(more));
            Assert.False(export.Intersects(more));
            model.IsDetailsOpen = true;
            Layout(window);
            var tabs = window.FindControl<TabControl>("WorkspaceTabs")!;
            var lastTab = Bounds(window, Assert.IsType<TabItem>(tabs.ContainerFromIndex(2)));
            var details = Bounds(window, Input<ToggleButton>(window, "toggle-details"));
            Assert.False(details.Intersects(lastTab), $"Details {details} overlap the final tab {lastTab} at {window.ClientSize}.");
            model.SelectedWorkspaceTab = 1;
            model.Notes = "Unsaved notes while the narrow details drawer is open";
            Layout(window);
            foreach (var id in new[] { "meeting-notes", "save-notes", "reload-notes" })
                AssertReachable(window, Input<Control>(window, id));
            var notesArea = Input<TextBox>(window, "meeting-notes").GetLogicalAncestors().OfType<Grid>().First();
            var notesStatus = Assert.Single(notesArea.GetLogicalDescendants().OfType<TextBlock>(), text => text.Text == model.NotesStatus);
            AssertReachable(window, notesStatus);
            var statusBounds = Bounds(window, notesStatus);
            var saveBounds = Bounds(window, Input<Button>(window, "save-notes"));
            Assert.False(statusBounds.Intersects(saveBounds));
            foreach (var control in new Control[] { notesStatus, Input<Button>(window, "save-notes"), Input<Button>(window, "reload-notes") })
                Assert.True(Bounds(window, notesArea).Contains(Bounds(window, control)), $"Notes control {control} exceeds its column with the details drawer open.");

            var settings = new SettingsWindow(model.Runtime.Control, themes) { Width = 780, Height = 560 };
            var showing = settings.ShowDialog(window);
            try
            {
                Layout(settings);
                Assert.Equal(variant, settings.ActualThemeVariant);
                Assert.Equal(Resource(app, "CanvasBrush", variant), ColorOf(settings.Background));
                AssertReachable(settings, Input<ComboBox>(settings, "settings-theme"));
            }
            finally { settings.Close(); await showing; }
            Assert.Equal(configuration, await File.ReadAllTextAsync(fixture.Options.ConfigurationPath));
            Assert.Equal(hostId, model.Runtime.Control.Id);
        }
        finally { await CloseAsync(window, model); app.RequestedThemeVariant = previous; }
    }

    private static async Task<(NoteTakerE2EFixture Fixture, MainWindowViewModel Model, MainWindow Window)> OpenAsync()
    {
        var fixture = new NoteTakerE2EFixture();
        var model = new MainWindowViewModel(fixture.Options);
        var window = new MainWindow(model);
        window.Show();
        try
        {
            await UntilAsync(() => model.IsReady && !model.IsBusy, model);
            return (fixture, model, window);
        }
        catch { await CloseAsync(window, model); throw; }
    }

    private static TranscriptSegment Seed(MainWindowViewModel model, string title, SessionState state = SessionState.Completed)
    {
        var id = Guid.NewGuid();
        var source = new TranscriptSegment(Guid.NewGuid(), id, "audio", TimeSpan.Zero, TimeSpan.FromSeconds(2),
            "Synthetic source for the actual meeting workspace.", "en");
        model.Runtime.Control.Use(runtime =>
        {
            var archive = runtime.Services.GetRequiredService<IMeetingArchive>();
            archive.SaveSession(new(id, title, state, new(), [new("audio", "wav", "synthetic.wav")], DateTimeOffset.UtcNow,
                state == SessionState.Completed ? DateTimeOffset.UtcNow : null, 1, 1, null));
            archive.SaveSegment(source);
            return true;
        });
        return source;
    }

    private static T Input<T>(Control root, string id) where T : Control
        => Assert.Single(root.GetLogicalDescendants().OfType<T>().Distinct(), control => AutomationProperties.GetAutomationId(control) == id);

    private static MenuItem MenuItem(MenuFlyout menu, string id)
        => Assert.Single(menu.Items.OfType<MenuItem>(), item => AutomationProperties.GetAutomationId(item) == id);

    private static void Layout(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static Rect Bounds(Window window, Control control)
    {
        var origin = control.TranslatePoint(default, window);
        Assert.NotNull(origin);
        return new(origin.Value, control.Bounds.Size);
    }

    private static void AssertReachable(Window window, Control control)
    {
        Assert.True(control.IsEffectivelyVisible);
        Assert.True(control.IsEnabled);
        var bounds = Bounds(window, control);
        Assert.True(bounds.Width > 0 && bounds.Height > 0);
        Assert.True(bounds.X >= -0.1 && bounds.Y >= -0.1 && bounds.Right <= window.ClientSize.Width + 0.1 && bounds.Bottom <= window.ClientSize.Height + 0.1,
            $"{AutomationProperties.GetAutomationId(control)} bounds {bounds} exceed window {window.ClientSize}.");
    }

    private static void PointerClick(Window window, Control control)
    {
        var bounds = Bounds(window, control);
        var point = bounds.Center;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static Color ColorOf(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

    private static Color Resource(App app, string key, ThemeVariant variant)
    {
        Assert.True(app.Resources.TryGetResource(key, variant, out var value));
        return Assert.IsAssignableFrom<ISolidColorBrush>(value).Color;
    }

    private static async Task CloseAsync(Window window, MainWindowViewModel model)
    {
        foreach (var dialog in window.OwnedWindows.ToArray())
            dialog.Close();
        model.DiscardDrafts();
        if (!window.IsVisible)
            return;
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        window.Close();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    private static async Task UntilAsync(Func<bool> ready, MainWindowViewModel model)
    {
        var elapsed = Stopwatch.StartNew();
        while (!ready())
        {
            Assert.False(model.HasError, model.Error);
            if (elapsed.Elapsed > TimeSpan.FromSeconds(10))
                throw new TimeoutException("The meeting workspace did not reach the expected state.");
            await Task.Delay(20);
        }
        Assert.False(model.HasError, model.Error);
    }
}
