using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Sonatry.NoteTaker.ViewModels;
using Sonatry.NoteTaker.Views;
using Xunit;

namespace Sonatry.NoteTaker.Tests;

public sealed class ProfilesWindowTests
{
    [AvaloniaFact]
    public async Task SpeechWindowHintTracksShortValuesAndProfileChangesWithoutSaving()
    {
        await using var fixture = new ProfilesWindowFixture();
        var before = await File.ReadAllTextAsync(fixture.Settings.Path);
        var window = new ProfilesWindow(fixture.Control, "ru-fast");
        var model = Assert.IsType<ProfilesWindowViewModel>(window.DataContext);
        window.Show();
        try
        {
            await model.LoadAsync();
            Dispatcher.UIThread.RunJobs();
            var input = Input<TextBox>(window, "profiles-chunk");
            var hint = Input<TextBlock>(window, "profiles-window-warning");
            var help = Input<TextBlock>(window, "profiles-window-help");
            Assert.Contains(window.GetLogicalDescendants().OfType<TextBlock>(), text => text.Text?.StartsWith("Жёсткий максимум речевого окна", StringComparison.Ordinal) == true);
            Assert.Contains("Интерфейс обновляется независимо", help.Text);
            Assert.True(hint.IsVisible);
            Assert.Contains("5 секунд", hint.Text);
            Assert.Contains("разрезать фразу", hint.Text);
            Assert.Contains("потери контекста", hint.Text);

            input.Text = "3";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("3", model.ChunkSeconds);
            Assert.True(model.HasShortWindowHint);
            Assert.Contains("3 секунды", hint.Text);
            foreach (var value in new[] { "6", "30", "", "invalid", "0" })
            {
                input.Text = value;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(value, model.ChunkSeconds);
                Assert.False(hint.IsVisible);
                Assert.Empty(model.ShortWindowHint);
            }
            input.Text = "1";
            Dispatcher.UIThread.RunJobs();
            Assert.True(hint.IsVisible);
            Assert.Contains("1 секунда", hint.Text);
            model.SelectedProfile = "local";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("30", input.Text);
            Assert.False(hint.IsVisible);
            model.SelectedProfile = "ru-fast";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("5", input.Text);
            Assert.True(hint.IsVisible);
            Assert.Contains("5 секунд", hint.Text);
            Assert.Equal(before, await File.ReadAllTextAsync(fixture.Settings.Path));
            Assert.Empty(fixture.Control.Use(runtime => runtime.Host.ListSessions()));
        }
        finally { await model.DisposeAsync(); window.Close(); }
    }

    [AvaloniaFact]
    public async Task NativeSelectorsAndPostprocessorsSaveWithCasAndKeepTheSelectedProfile()
    {
        await using var fixture = new ProfilesWindowFixture();
        var window = new ProfilesWindow(fixture.Control, "ru-fast");
        var model = Assert.IsType<ProfilesWindowViewModel>(window.DataContext);
        window.Show();
        try
        {
            await model.LoadAsync();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("ru-fast", model.SelectedProfile);
            Assert.Equal("second-asr", Input<ComboBox>(window, "profiles-recognizer").SelectedItem);
            Assert.Contains("whisper", model.Recognizers);
            Assert.Contains("energy-vad", model.Segmenters);
            Input<ComboBox>(window, "profiles-recognizer").SelectedItem = "whisper";
            Input<ComboBox>(window, "profiles-segmenter").SelectedItem = "fixed";
            Input<TextBox>(window, "profiles-language").Text = "en";
            Input<TextBox>(window, "profiles-chunk").Text = "8";
            Input<TextBox>(window, "profiles-queue").Text = "3";
            model.Postprocessors.Single(option => option.Id == "translation").IsSelected = false;
            model.Postprocessors.Single(option => option.Id == "context").IsSelected = true;
            Dispatcher.UIThread.RunJobs();
            await model.SaveAsync();
            var profile = fixture.Settings.Load().Profiles["ru-fast"];
            Assert.Equal("whisper", profile.RecognizerId);
            Assert.Equal("fixed", profile.SegmenterId);
            Assert.Equal("en", profile.Language);
            Assert.Equal(8, profile.ChunkSeconds);
            Assert.Equal(3, profile.AudioQueueCapacity);
            Assert.Equal(["context"], profile.Postprocessors);
            Assert.Equal("ru-fast", model.SelectedProfile);
            Assert.False(model.HasPendingReload);
            Assert.Equal("Профиль сохранён и применён.", model.Message);
            Assert.Empty(fixture.Control.Use(runtime => runtime.Host.ListSessions()));
            Assert.Empty(Directory.EnumerateFiles(fixture.DirectoryPath, "*.db"));
        }
        finally { await model.DisposeAsync(); window.Close(); }
    }

    [AvaloniaFact]
    public async Task InvalidJsonAndNativePortsCannotBeSavedAndStandardGraphCanBeRestored()
    {
        await using var fixture = new ProfilesWindowFixture();
        var window = new ProfilesWindow(fixture.Control, "ru-fast");
        var model = Assert.IsType<ProfilesWindowViewModel>(window.DataContext);
        window.Show();
        try
        {
            await model.LoadAsync();
            var original = await File.ReadAllTextAsync(fixture.Settings.Path);
            model.InsertStandardGraph();
            model.PipelineJson = model.PipelineJson.Replace("speech.segment", "missing.port", StringComparison.Ordinal);
            await model.SaveAsync();
            Assert.StartsWith("invalid_pipeline:", model.Message);
            Assert.Equal(original, await File.ReadAllTextAsync(fixture.Settings.Path));
            model.PipelineJson = "{";
            await model.ValidateAsync();
            Assert.DoesNotContain("Граф проверен", model.Message);
            Assert.Equal(original, await File.ReadAllTextAsync(fixture.Settings.Path));
            model.InsertStandardGraph();
            await model.ValidateAsync();
            Assert.StartsWith("Граф проверен", model.Message);
            await model.SaveAsync();
            Assert.Equal(3, fixture.Settings.Load().Profiles["ru-fast"].Pipeline?.Nodes.Count);
            Assert.Equal("ru-fast", model.SelectedProfile);
            Assert.Empty(fixture.Control.Use(runtime => runtime.Host.ListSessions()));
        }
        finally { await model.DisposeAsync(); window.Close(); }
    }

    [AvaloniaFact]
    public async Task BusyHostKeepsSavedDraftAndStaleConfigurationCannotOverwriteAnotherWriter()
    {
        await using var fixture = new ProfilesWindowFixture();
        await using var model = new ProfilesWindowViewModel(fixture.Control, "ru-fast");
        await model.LoadAsync();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var active = fixture.Control.UseAsync(async _ => { await release.Task; return true; });
        try
        {
            model.ChunkSeconds = "7";
            await model.SaveAsync();
            Assert.True(model.HasPendingReload);
            Assert.Equal(7, fixture.Settings.Load().Profiles["ru-fast"].ChunkSeconds);
            await model.ApplyAsync();
            Assert.StartsWith("host_busy:", model.Message);
            Assert.True(model.HasPendingReload);
        }
        finally { release.TrySetResult(); await active; }
        await model.ApplyAsync();
        Assert.False(model.HasPendingReload);
        Assert.Equal("ru-fast", model.SelectedProfile);
        fixture.Settings.SetHost("scopeId", "another-writer");
        model.Language = "en";
        await model.SaveAsync();
        Assert.StartsWith("revision_conflict:", model.Message);
        Assert.Equal("another-writer", fixture.Settings.Load().ScopeId);
        Assert.Equal("ru", fixture.Settings.Load().Profiles["ru-fast"].Language);
    }

    [AvaloniaFact]
    public async Task NewlyConfiguredModuleNeedsReloadBeforeNativeValidation()
    {
        await using var fixture = new ProfilesWindowFixture();
        fixture.Settings.AddPlugin("future", "whisper");
        fixture.Settings.SetPlugin("future", "modelPath", "never-opened.bin");
        fixture.Settings.EnablePlugin("future", true);
        fixture.Settings.SetProfile("ru-fast", "recognizerId", "future");
        await using var model = new ProfilesWindowViewModel(fixture.Control, "ru-fast");
        await model.LoadAsync();
        var runtime = fixture.Control.Use(current => current);
        await model.ValidateAsync();
        Assert.Contains("Включите и примените", model.Message);
        Assert.Same(runtime, fixture.Control.Use(current => current));
        await model.ApplyAsync();
        await model.ValidateAsync();
        Assert.StartsWith("Граф проверен", model.Message);
        Assert.NotSame(runtime, fixture.Control.Use(current => current));
    }

    [Fact]
    public async Task NativeValidationDoesNotOpenAudioOrModelAndAlwaysReleasesTheSession()
    {
        await using var fixture = new ProfilesWindowFixture();
        var before = await File.ReadAllTextAsync(fixture.Settings.Path, TestContext.Current.CancellationToken);
        var request = new SessionRequest("Validation only", [new("validation", "wav", "nonexistent.wav")], fixture.Settings.Load().Profiles["local"]);
        await fixture.Control.UseAsync(async runtime => { await runtime.Host.ValidateSessionAsync(request); return true; });
        var invalid = request with
        {
            Profile = request.Profile with
            {
                Pipeline = new([new("source", "$source"), new("asr", "$recognizer")],
                    [new("source", "audio.frame", "asr", "speech.segment")], [new("asr", "transcript.segment")])
            }
        };
        var error = await Assert.ThrowsAsync<SonatryException>(() => fixture.Control.UseAsync(async runtime =>
        {
            await runtime.Host.ValidateSessionAsync(invalid);
            return true;
        }));
        Assert.Equal("invalid_pipeline", error.Code);
        Assert.Empty(fixture.Control.Use(runtime => runtime.Host.ListSessions()));
        Assert.Empty(Directory.EnumerateFiles(fixture.DirectoryPath, "*.db"));
        Assert.Equal(before, await File.ReadAllTextAsync(fixture.Settings.Path, TestContext.Current.CancellationToken));
    }

    private static T Input<T>(Control root, string id) where T : Control
        => Assert.Single(root.GetLogicalDescendants().OfType<T>().Distinct(), control => AutomationProperties.GetAutomationId(control) == id);
}
