using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Sonatry.NoteTaker.Services;
using Sonatry.NoteTaker.Views;
using Xunit;

namespace Sonatry.NoteTaker.Tests;

public sealed class ThemeServiceTests
{
    [AvaloniaFact]
    public void LightDarkAndSystemUpdateTheSameWindowAndSemanticResources()
    {
        using var directory = new ThemeTestDirectory();
        var app = Assert.IsType<App>(Avalonia.Application.Current);
        var previous = app.RequestedThemeVariant;
        var service = new ThemeService(app, directory.ConfigurationPath);
        var text = new TextBlock { Text = "Обычный текст" };
        var primary = new Button { Content = "Начать запись", Classes = { "primary" } };
        var input = new TextBox { Text = "Заметки встречи" };
        var window = new Window { Width = 500, Height = 320, Content = new StackPanel { Children = { text, primary, input } } };
        window.Show();
        try
        {
            foreach (var (preference, variant, canvas, foreground) in new[]
            {
                (ThemePreference.Light, ThemeVariant.Light, "#F8F9FB", "#242831"),
                (ThemePreference.Dark, ThemeVariant.Dark, "#16181D", "#E6E8EC")
            })
            {
                service.SetPreference(preference);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(variant, window.ActualThemeVariant);
                Assert.Equal(variant, input.ActualThemeVariant);
                Assert.Equal(Color.Parse(canvas), ColorOf(window.Background));
                Assert.Equal(Color.Parse(foreground), ColorOf(text.Foreground));
                var accentText = Resource(app, "AccentForegroundBrush", variant);
                Assert.Equal(accentText, ColorOf(primary.Foreground));
                var label = Assert.Single(primary.GetVisualDescendants().OfType<TextBlock>(), block => block.Text == "Начать запись");
                Assert.Equal(accentText, ColorOf(label.Foreground));
                Assert.True(Contrast(ColorOf(window.Background), ColorOf(text.Foreground)) > 7);
                Assert.True(Contrast(Resource(app, "AccentBrush", variant), accentText) > 4.5);
                foreach (var key in new[] { "CanvasBrush", "SurfaceBrush", "ContentBrush", "AccentBrush", "MutedBrush", "BorderBrush", "HoverBrush", "SelectedBrush", "TextBrush", "SecondaryTextBrush", "ErrorBrush", "ErrorBackgroundBrush" })
                    _ = Resource(app, key, variant);
            }
            service.SetPreference(ThemePreference.System);
            Assert.Equal(ThemeVariant.Default, app.RequestedThemeVariant);
            Assert.Equal(ThemePreference.System, service.Preference);
        }
        finally { window.Close(); app.RequestedThemeVariant = previous; }
    }

    [AvaloniaFact]
    public void PreferencePersistsAtomicallyBesideConfigurationAndReopensWithoutHostChanges()
    {
        using var directory = new ThemeTestDirectory();
        const string host = "Host configuration must remain byte-for-byte unchanged.";
        File.WriteAllText(directory.ConfigurationPath, host);
        var app = Assert.IsType<App>(Avalonia.Application.Current);
        var previous = app.RequestedThemeVariant;
        try
        {
            var service = new ThemeService(app, directory.ConfigurationPath);
            Assert.Equal(ThemePreference.System, service.Preference);
            Assert.False(File.Exists(directory.PreferencesPath));
            service.SetPreference(ThemePreference.Dark);
            using (var stored = JsonDocument.Parse(File.ReadAllText(directory.PreferencesPath)))
            {
                Assert.Equal(1, stored.RootElement.GetProperty("schemaVersion").GetInt32());
                Assert.Equal("dark", stored.RootElement.GetProperty("theme").GetString());
            }
            var reopened = new ThemeService(app, directory.ConfigurationPath);
            Assert.Equal(ThemePreference.Dark, reopened.Preference);
            Assert.Equal(ThemeVariant.Dark, app.RequestedThemeVariant);
            reopened.SetPreference(ThemePreference.Light);
            Assert.Equal(ThemePreference.Light, new ThemeService(app, directory.ConfigurationPath).Preference);
            Assert.Equal(host, File.ReadAllText(directory.ConfigurationPath));
            Assert.Empty(Directory.EnumerateFiles(directory.DirectoryPath, "*.tmp"));
        }
        finally { app.RequestedThemeVariant = previous; }
    }

    [AvaloniaFact]
    public void CorruptUnknownAndFuturePreferencesFallBackToSystemWithoutRewritingTheirFiles()
    {
        using var directory = new ThemeTestDirectory();
        var app = Assert.IsType<App>(Avalonia.Application.Current);
        var previous = app.RequestedThemeVariant;
        try
        {
            foreach (var contents in new[] { "{", "null", "{\"schemaVersion\":1,\"theme\":\"unknown\"}", "{\"schemaVersion\":2,\"theme\":\"dark\"}", "{\"schemaVersion\":1,\"theme\":2}", new string('x', 16385) })
            {
                File.WriteAllText(directory.PreferencesPath, contents);
                var service = new ThemeService(app, directory.ConfigurationPath);
                Assert.Equal(ThemePreference.System, service.Preference);
                Assert.Equal(ThemeVariant.Default, app.RequestedThemeVariant);
                Assert.Equal(contents, File.ReadAllText(directory.PreferencesPath));
            }
        }
        finally { app.RequestedThemeVariant = previous; }
    }

    [AvaloniaFact]
    public async Task SettingsAppearanceChangesThemeImmediatelyAndPreservesCommonModuleFormsAndHostRevision()
    {
        await using var fixture = new OperationWindowFixture();
        var app = Assert.IsType<App>(Avalonia.Application.Current);
        var previous = app.RequestedThemeVariant;
        var themes = new ThemeService(app, fixture.Control.Settings.Path);
        var before = File.ReadAllText(fixture.Control.Settings.Path);
        var revision = fixture.Control.Configuration().Revision;
        var window = new SettingsWindow(fixture.Control, themes);
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var selector = Input<ComboBox>(window, "settings-theme");
            Assert.Equal(3, selector.ItemCount);
            selector.SelectedIndex = (int)ThemePreference.Dark;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(ThemePreference.Dark, themes.Preference);
            Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
            Assert.Equal(before, File.ReadAllText(fixture.Control.Settings.Path));
            Assert.Equal(revision, fixture.Control.Configuration().Revision);
            Assert.True(File.Exists(themes.PreferencesPath));
            var tabs = Input<TabControl>(window, "settings-tabs");
            tabs.SelectedIndex = 1;
            for (var attempt = 0; attempt < 100 && Input<ListBox>(window, "settings-modules").ItemCount == 0; attempt++)
                await Task.Delay(10);
            Dispatcher.UIThread.RunJobs();
            Assert.NotEqual(0, Input<ListBox>(window, "settings-modules").ItemCount);
            Assert.Single(window.GetLogicalDescendants().OfType<PluginSettingsEditor>().Distinct());
        }
        finally { window.Close(); app.RequestedThemeVariant = previous; }
    }

    private static T Input<T>(Control root, string id) where T : Control
        => Assert.Single(root.GetLogicalDescendants().OfType<T>().Distinct(), control => AutomationProperties.GetAutomationId(control) == id);

    private static Color Resource(App app, string key, ThemeVariant variant)
    {
        Assert.True(app.Resources.TryGetResource(key, variant, out var value));
        return Assert.IsAssignableFrom<ISolidColorBrush>(value).Color;
    }
    private static Color ColorOf(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;
    private static double Contrast(Color first, Color second)
    {
        static double Linear(byte channel)
        {
            var value = channel / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
        static double Luminance(Color color) => 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
        var firstValue = Luminance(first); var secondValue = Luminance(second);
        return (Math.Max(firstValue, secondValue) + 0.05) / (Math.Min(firstValue, secondValue) + 0.05);
    }
}
