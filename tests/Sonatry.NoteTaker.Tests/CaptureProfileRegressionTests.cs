using System.Diagnostics;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Sonatry.Configuration;
using Sonatry.NoteTaker.Services;
using Sonatry.NoteTaker.ViewModels;
using Sonatry.NoteTaker.Views;
using Xunit;

namespace Sonatry.NoteTaker.Tests;

public sealed class CaptureProfileRegressionTests
{
    [AvaloniaFact]
    public async Task RefreshDoesNotEnableAReplacementMicrophoneWithoutReselection()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOSVersionAtLeast(14, 2), "The synthetic capture helper uses the macOS source adapter.");
        var fixture = await SyntheticCaptureFixture.CreateAsync();
        await using var runtime = await NoteTakerRuntime.OpenAsync(fixture.Workspace.Options);
        var window = new CaptureWindow(runtime.Control, [SyntheticCaptureFixture.ProfileId], SyntheticCaptureFixture.ProfileId);
        window.Show();
        try
        {
            await UntilAsync(() => window.GetLogicalDescendants().OfType<CheckBox>().Count() == 2);
            var device = Input<ComboBox>(window, "capture-device:macos-microphone");
            device.ItemsSource = new[] { new AudioCaptureDevice("disconnected", "Previous microphone", true) };
            device.SelectedIndex = 0;
            Input<CheckBox>(window, "capture-source:macos-microphone").IsChecked = true;
            Assert.True(Input<Button>(window, "start-recording").IsEnabled);

            var refresh = Input<Button>(window, "capture-refresh");
            refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => refresh.IsEnabled);

            Assert.False(Input<CheckBox>(window, "capture-source:macos-microphone").IsChecked);
            Assert.False(Input<Button>(window, "start-recording").IsEnabled);
            Assert.False(File.Exists(fixture.ArgumentsPath));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task SavedDraftStaysOutOfCaptureUntilTheProfilesDialogAppliesIt()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOSVersionAtLeast(14, 2), "This discovery test uses a synthetic helper and never opens audio hardware.");
        var fixture = await SyntheticCaptureFixture.CreateAsync();
        await using var runtime = await NoteTakerRuntime.OpenAsync(fixture.Workspace.Options);
        var snapshot = await runtime.ConfigurationAsync();
        var draft = ConfigurationStore.Snapshot(snapshot.Configuration) with
        {
            ActiveProfile = "draft-only"
        };
        draft.Profiles["local"] = draft.Profiles["local"] with
        {
            Language = "ru",
            ChunkSeconds = 25
        };
        draft.Profiles["draft-only"] = new("draft-only", Language: "ru", ChunkSeconds: 25, Postprocessors: []);
        var saved = await runtime.Actions.PutConfiguration(runtime.Actor, new(draft, Reload: false)
        {
            ExpectedRevision = snapshot.Revision
        });
        Assert.True(saved.PendingReload);
        var savedBytes = await File.ReadAllTextAsync(fixture.Workspace.Options.ConfigurationPath);
        var window = new CaptureWindow(runtime.Control, saved.Configuration.Profiles.Keys.ToArray(), "draft-only");
        window.Show();
        try
        {
            await UntilAsync(() => window.GetLogicalDescendants().OfType<CheckBox>().Count() == 2);
            Input<Expander>(window, "capture-recognition-settings").IsExpanded = true;
            var summary = Input<TextBlock>(window, "capture-profile-summary");
            var pending = Input<TextBlock>(window, "capture-profiles-pending");
            var profile = Input<ComboBox>(window, "capture-profile");
            Assert.Equal("local", profile.SelectedItem);
            Assert.DoesNotContain("draft-only", profile.Items.OfType<string>());
            Assert.Contains("Язык: английский", summary.Text);
            Assert.Contains("Максимальное окно: 5 с", summary.Text);
            Assert.True(pending.IsVisible);
            Assert.StartsWith("Сохранённые изменения ещё не применены", pending.Text);
            var source = Input<CheckBox>(window, "capture-source:" + SyntheticCaptureFixture.SourceIds[0]);
            source.IsChecked = true;
            Assert.True(Input<Button>(window, "start-recording").IsEnabled);
            Assert.Equal(savedBytes, await File.ReadAllTextAsync(fixture.Workspace.Options.ConfigurationPath));

            Input<Button>(window, "capture-configure-profiles").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => window.OwnedWindows.OfType<ProfilesWindow>().Any(dialog => dialog.IsVisible));
            var profiles = Assert.Single(window.OwnedWindows.OfType<ProfilesWindow>());
            var editor = Assert.IsType<ProfilesWindowViewModel>(profiles.DataContext);
            await UntilAsync(() => editor.CanEdit);
            Assert.Equal("local", editor.SelectedProfile);
            Assert.True(editor.HasPendingReload);
            Assert.Equal("25", editor.ChunkSeconds);
            await editor.ApplyAsync();
            Assert.False(editor.HasPendingReload);
            Assert.Equal("Сохранённые настройки применены.", editor.Message);
            profiles.Close();
            await UntilAsync(() => !profiles.IsVisible && Input<Button>(window, "capture-configure-profiles").IsEnabled && summary.Text?.Contains("Максимальное окно: 25 с", StringComparison.Ordinal) == true);

            Assert.Contains("Язык: русский", summary.Text);
            Assert.False(pending.IsVisible);
            Assert.Contains("draft-only", profile.Items.OfType<string>());
            Assert.Equal("local", profile.SelectedItem);
            Assert.Same(source, Input<CheckBox>(window, "capture-source:" + SyntheticCaptureFixture.SourceIds[0]));
            Assert.True(source.IsChecked);
            Assert.True(Input<Button>(window, "start-recording").IsEnabled);
            Assert.Equal(savedBytes, await File.ReadAllTextAsync(fixture.Workspace.Options.ConfigurationPath));
            Assert.Empty(runtime.Control.Use(host => host.Host.ListSessions()));
            Assert.False(File.Exists(fixture.ArgumentsPath));
            Assert.False(File.Exists(fixture.ProcessPath));
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray())
                dialog.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task EditingTheSelectedProfileRefreshesItsSummaryAndPreservesCaptureChoices()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOSVersionAtLeast(14, 2), "This discovery test uses the macOS source adapter with a synthetic helper; no audio hardware is opened.");
        var fixture = await SyntheticCaptureFixture.CreateAsync();
        await using var runtime = await NoteTakerRuntime.OpenAsync(fixture.Workspace.Options);
        var configuration = await runtime.ConfigurationAsync();
        var window = new CaptureWindow(runtime.Control, configuration.Configuration.Profiles.Keys.ToArray(), SyntheticCaptureFixture.ProfileId);
        window.Show();
        try
        {
            await UntilAsync(() => window.GetLogicalDescendants().OfType<CheckBox>().Count() == 2);
            Input<Expander>(window, "capture-recognition-settings").IsExpanded = true;
            var summary = Input<TextBlock>(window, "capture-profile-summary");
            Assert.Contains("Язык: английский", summary.Text);
            Assert.Contains("ASR: whisper", summary.Text);
            Assert.Contains("Максимальное окно: 20 с", summary.Text);
            Assert.Contains("Сегментатор: fixed", summary.Text);

            var sources = SyntheticCaptureFixture.SourceIds.Select(id => Input<CheckBox>(window, "capture-source:" + id)).ToArray();
            var devices = SyntheticCaptureFixture.SourceIds.Select(id => Input<ComboBox>(window, "capture-device:" + id)).ToArray();
            sources[0].IsChecked = true;
            sources[1].IsChecked = false;
            foreach (var device in devices)
                device.SelectedItem = Assert.Single(device.Items.OfType<AudioCaptureDevice>(), item => item.Id == SyntheticCaptureFixture.DeviceId);
            Input<TextBox>(window, "capture-title").Text = "Keep these capture choices";
            Assert.True(Input<Button>(window, "start-recording").IsEnabled);

            Input<Button>(window, "capture-configure-profiles").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => window.OwnedWindows.OfType<ProfilesWindow>().Any(dialog => dialog.IsVisible));
            var profiles = Assert.Single(window.OwnedWindows.OfType<ProfilesWindow>());
            var editor = Assert.IsType<ProfilesWindowViewModel>(profiles.DataContext);
            await UntilAsync(() => editor.CanEdit);
            Assert.Equal(SyntheticCaptureFixture.ProfileId, editor.SelectedProfile);
            Assert.False(Input<Button>(window, "start-recording").IsEnabled);
            Input<TextBox>(profiles, "profiles-language").Text = "ru";
            Input<TextBox>(profiles, "profiles-chunk").Text = "5";
            Dispatcher.UIThread.RunJobs();
            await editor.SaveAsync();
            Assert.False(editor.HasPendingReload);
            Assert.Equal("Профиль сохранён и применён.", editor.Message);
            profiles.Close();
            await UntilAsync(() => !profiles.IsVisible && Input<Button>(window, "capture-configure-profiles").IsEnabled && summary.Text?.Contains("Язык: русский", StringComparison.Ordinal) == true);

            Assert.Contains("Максимальное окно: 5 с", summary.Text);
            Assert.Contains("ASR: whisper", summary.Text);
            Assert.Contains("Сегментатор: fixed", summary.Text);
            Assert.Equal(SyntheticCaptureFixture.ProfileId, Input<ComboBox>(window, "capture-profile").SelectedItem);
            Assert.Equal("Keep these capture choices", Input<TextBox>(window, "capture-title").Text);
            Assert.True(sources[0].IsChecked);
            Assert.False(sources[1].IsChecked);
            foreach (var (id, index) in SyntheticCaptureFixture.SourceIds.Select((id, index) => (id, index)))
            {
                Assert.Same(sources[index], Input<CheckBox>(window, "capture-source:" + id));
                Assert.Same(devices[index], Input<ComboBox>(window, "capture-device:" + id));
                Assert.Equal(SyntheticCaptureFixture.DeviceId, Assert.IsType<AudioCaptureDevice>(devices[index].SelectedItem).Id);
            }
            Assert.True(Input<Button>(window, "start-recording").IsEnabled);
            Assert.Empty(runtime.Control.Use(host => host.Host.ListSessions()));
            Assert.False(File.Exists(fixture.ArgumentsPath));
            Assert.False(File.Exists(fixture.ProcessPath));
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray())
                dialog.Close();
            window.Close();
        }
    }

    private static T Input<T>(Control root, string id) where T : Control
        => Assert.Single(root.GetLogicalDescendants().OfType<T>().Distinct(), control => AutomationProperties.GetAutomationId(control) == id);

    private static async Task UntilAsync(Func<bool> ready)
    {
        var elapsed = Stopwatch.StartNew();
        while (!ready())
        {
            if (elapsed.Elapsed > TimeSpan.FromSeconds(30))
                throw new TimeoutException("The capture profile dialog did not reach the expected state.");
            await Task.Delay(20);
        }
    }
}
