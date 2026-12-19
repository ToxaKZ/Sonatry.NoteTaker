using System.Diagnostics;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Microsoft.Extensions.DependencyInjection;
using Sonatry.Audio.Wav;
using Sonatry.NoteTaker.ViewModels;
using Sonatry.NoteTaker.Views;
using Xunit;

namespace Sonatry.NoteTaker.Tests;

public sealed class CaptureWindowTests
{
    [AvaloniaFact]
    public async Task SelectedSourcesDevicesAndProfileReachNativeCaptureAndStopDrainsThePublicWavTail()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOSVersionAtLeast(14, 2), "The native macOS source adapter requires macOS 14.2 or later; this test only uses a synthetic helper.");
        var fixture = await SyntheticCaptureFixture.CreateAsync();
        var model = new MainWindowViewModel(fixture.Workspace.Options);
        var window = new MainWindow(model);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        window.Show();
        try
        {
            await UntilAsync(() => model.IsReady && !model.IsBusy, model);
            Click(window, "new-meeting");
            await UntilAsync(() => window.OwnedWindows.OfType<CaptureWindow>().Any(dialog => dialog.IsVisible), model);
            var dialog = Assert.Single(window.OwnedWindows.OfType<CaptureWindow>());
            await UntilAsync(() => dialog.GetLogicalDescendants().OfType<CheckBox>().Count() == 2, model);
            Assert.False(Input<Button>(dialog, "start-recording").IsEnabled);
            var sources = SyntheticCaptureFixture.SourceIds.Select(id => Input<CheckBox>(dialog, "capture-source:" + id)).ToArray();
            foreach (var source in sources)
            {
                Assert.True(source.IsEnabled);
                source.IsChecked = true;
            }
            var deviceSelectors = SyntheticCaptureFixture.SourceIds.Select(id => Input<ComboBox>(dialog, "capture-device:" + id)).ToArray();
            Assert.Equal(2, deviceSelectors.Length);
            foreach (var selector in deviceSelectors)
                selector.SelectedItem = Assert.Single(selector.Items.OfType<AudioCaptureDevice>(), device => device.Id == SyntheticCaptureFixture.DeviceId);
            var profile = Input<ComboBox>(dialog, "capture-profile");
            profile.SelectedItem = SyntheticCaptureFixture.ProfileId;
            Input<TextBox>(dialog, "capture-title").Text = "Public WAV synthetic UI capture";
            Assert.True(Input<Button>(dialog, "start-recording").IsEnabled);
            Click(dialog, "start-recording");

            await UntilAsync(() => model.SelectedSession?.Snapshot.State == SessionState.Running && !model.IsBusy && File.Exists(fixture.BeforeStopPath), model);
            var sessionId = model.SelectedSession!.Id;
            var beforeStop = await model.Runtime.TranscriptAsync(sessionId);
            Assert.Equal("Public WAV synthetic UI capture", beforeStop.Session.Title);
            Assert.Equal(SyntheticCaptureFixture.ProfileId, beforeStop.Session.Profile.Id);
            Assert.Equal(SyntheticCaptureFixture.SourceIds.Order(), beforeStop.Session.Tracks.Select(track => track.Id).Order());
            Assert.All(beforeStop.Session.Tracks, track =>
            {
                Assert.Equal(track.Id, track.SourceId);
                Assert.Equal(SyntheticCaptureFixture.DeviceId, track.Location);
            });
            Assert.Empty(beforeStop.Segments);
            var arguments = await File.ReadAllLinesAsync(fixture.ArgumentsPath);
            Assert.Equal("capture", arguments[0]);
            AssertPair(arguments, "--microphone-device", SyntheticCaptureFixture.DeviceId);
            AssertPair(arguments, "--system-device", SyntheticCaptureFixture.DeviceId);
            AssertPair(arguments, "--microphone-track", "macos-microphone");
            AssertPair(arguments, "--system-track", "macos-system");

            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var pending = model.RunAsync(() => release.Task);
            Click(window, "stop-session");
            model.SelectedSession = null;
            release.SetResult();
            await pending;
            await UntilAsync(() => model.SelectedSession?.Snapshot.State == SessionState.Completed && !model.IsBusy, model);
            var completed = await model.Runtime.TranscriptAsync(sessionId);
            Assert.Null(completed.Session.Failure);
            Assert.True(File.Exists(fixture.DrainedPath));
            var pid = int.Parse(await File.ReadAllTextAsync(fixture.ProcessPath));
            Assert.True(HasExited(pid), "The synthetic capture process must be reaped after Stop.");
            foreach (var trackId in SyntheticCaptureFixture.SourceIds)
            {
                var text = string.Join(" ", completed.Segments.Where(segment => segment.TrackId == trackId).Select(segment => segment.Text));
                Assert.Contains("country", text, StringComparison.OrdinalIgnoreCase);
            }

            var audio = model.Runtime.Control.Use(runtime => runtime.Services.GetRequiredService<IMeetingArchive>().GetAudio(sessionId));
            Assert.Equal(2, audio.Count);
            foreach (var retained in audio)
            {
                var actual = new List<float>();
                await foreach (var frame in new WavAudioSource().ReadAsync(sessionId, new(retained.TrackId, "wav", retained.Path), CancellationToken.None))
                    actual.AddRange(frame.Samples.ToArray());
                Assert.Equal(fixture.Samples, actual);
            }
            fixture.Workspace.WriteEvidence("synthetic-capture-ui", new
            {
                synthetic = true,
                hardwareAccessed = false,
                sessionId,
                profileId = completed.Session.Profile.Id,
                deviceId = SyntheticCaptureFixture.DeviceId,
                beforeStopSamples = 80000,
                totalSamplesPerTrack = fixture.Samples.Length,
                tracks = completed.Session.Tracks.Select(track => track.Id),
                completed.Session.State,
                stopTailRetainedExactly = true,
                helperReaped = true,
                segments = completed.Segments.Count
            });
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray())
                dialog.Close();
            model.DiscardDrafts();
            if (window.IsVisible)
            {
                await Task.Yield();
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(30));
            }
        }
    }

    private static void Click(Window window, string id)
        => Input<Button>(window, id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static T Input<T>(Control root, string id) where T : Control
        => Assert.Single(root.GetLogicalDescendants().OfType<T>(), control => AutomationProperties.GetAutomationId(control) == id);

    private static void AssertPair(string[] arguments, string name, string value)
    {
        var index = Array.IndexOf(arguments, name);
        Assert.InRange(index, 0, arguments.Length - 2);
        Assert.Equal(value, arguments[index + 1]);
    }

    private static bool HasExited(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.HasExited;
        }
        catch (ArgumentException) { return true; }
    }

    private static async Task UntilAsync(Func<bool> ready, MainWindowViewModel model)
    {
        var elapsed = Stopwatch.StartNew();
        while (!ready())
        {
            Assert.False(model.HasError, model.Error);
            if (elapsed.Elapsed > TimeSpan.FromSeconds(60))
                throw new TimeoutException("The synthetic public-WAV capture did not reach the expected state.");
            await Task.Delay(20);
        }
        Assert.False(model.HasError, model.Error);
    }
}
