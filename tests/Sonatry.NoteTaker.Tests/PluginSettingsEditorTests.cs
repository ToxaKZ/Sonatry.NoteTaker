using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Sonatry.Configuration;
using Sonatry.NoteTaker.Views;
using Xunit;

namespace Sonatry.NoteTaker.Tests;

public sealed class PluginSettingsEditorTests
{
    [AvaloniaFact]
    public void SchemaBuildsTypedControlsAndKeepsUnknownSettingsInIndependentDraft()
    {
        var definition = Definition(
            new("enabled", "Enabled", "true", "boolean"),
            new("language", "Language", "ru", Choices: ["ru", "en"]),
            new("gain", "Gain", "1", "decimal", "Signal amplitude.", 0, 4),
            new("pipeline", "Pipeline", "{}", "json"),
            new("model", "Model", "model.bin", "file"),
            new("cache", "Cache", "cache", "directory"),
            new("runner", "Runner", "whisper", "executable"));
        var original = new Dictionary<string, string> { ["private-extension"] = "retained" };
        var editor = new PluginSettingsEditor(definition, original);
        var window = Open(editor);
        try
        {
            Assert.True(Input<CheckBox>(editor, "enabled").IsChecked);
            Assert.Equal("ru", Input<ComboBox>(editor, "language").SelectedItem);
            Assert.True(Input<TextBox>(editor, "pipeline").AcceptsReturn);
            Assert.Contains("0 — 4", editor.Fields.Single(field => field.Parameter.Key == "gain").HelpText);
            var buttons = editor.GetLogicalDescendants().OfType<Button>().ToArray();
            Assert.Equal(2, buttons.Count(button => button.Content as string == "Выбрать файл…"));
            Assert.Single(buttons, button => button.Content as string == "Выбрать папку…");

            var text = Input<TextBox>(editor, "gain");
            text.Focus();
            text.SelectAll();
            window.KeyTextInput("1.5");
            Dispatcher.UIThread.RunJobs();
            Input<CheckBox>(editor, "enabled").IsChecked = false;
            Input<ComboBox>(editor, "language").SelectedItem = "en";
            Dispatcher.UIThread.RunJobs();

            var draft = editor.ReadValues();
            Assert.Equal("1.5", draft["gain"]);
            Assert.Equal("false", draft["enabled"]);
            Assert.Equal("en", draft["language"]);
            Assert.Equal("retained", draft["private-extension"]);
            Assert.Single(original);
            draft["gain"] = "2";
            Assert.Equal("1.5", editor.ReadValues()["gain"]);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void InvalidInputUsesSharedValidatorAndPreventsReadingDraft()
    {
        var parameter = new PluginParameter("threads", "Worker count", "4", "integer", Minimum: 1, Maximum: 32);
        var editor = new PluginSettingsEditor(Definition(parameter), new Dictionary<string, string>());
        var window = Open(editor);
        try
        {
            var text = Input<TextBox>(editor, "threads");
            text.Text = "33";
            Dispatcher.UIThread.RunJobs();
            var expected = Assert.Throws<SonatryException>(() => PluginParameterValidator.Validate(parameter, "33"));
            var actual = Assert.Throws<SonatryException>(() => editor.ReadValues());
            Assert.Equal(expected.Code, actual.Code);
            Assert.Equal(expected.Message, actual.Message);
            Assert.True(editor.Fields[0].HasError);
            Assert.Contains(editor.GetLogicalDescendants().OfType<TextBlock>(), label => label.Text == expected.Message);

            text.Text = "8";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("8", editor.ReadValues()["threads"]);
            Assert.False(editor.Fields[0].HasError);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void InvalidChoiceAndJsonRemainVisibleUntilCorrected()
    {
        var editor = new PluginSettingsEditor(Definition(
            new("mode", "Mode", "fast", Choices: ["fast", "accurate"]),
            new("graph", "Graph", "{}", "json")), new Dictionary<string, string> { ["mode"] = "missing", ["graph"] = "{" });
        var window = Open(editor);
        try
        {
            Assert.Equal("missing", editor.Fields[0].Value);
            Assert.True(editor.Fields[1].HasError);
            Assert.Throws<SonatryException>(() => editor.ReadValues());
            Input<ComboBox>(editor, "mode").SelectedItem = "accurate";
            Dispatcher.UIThread.RunJobs();
            Assert.Throws<SonatryException>(() => editor.ReadValues());
            Input<TextBox>(editor, "graph").Text = "{\"nodes\":[]}";
            Dispatcher.UIThread.RunJobs();
            var values = editor.ReadValues();
            Assert.Equal("accurate", values["mode"]);
            Assert.Equal("{\"nodes\":[]}", values["graph"]);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void CredentialControlsOnlySelectReferencesAndNeverOfferRawKeyInput()
    {
        var editor = new PluginSettingsEditor(Definition(
            new("credential", "Saved key", "openai", "credential", Choices: ["openai", "local"]),
            new("other", "Other key", "offline", "secret")), new Dictionary<string, string>());
        var window = Open(editor);
        try
        {
            var reference = Input<ComboBox>(editor, "credential");
            reference.SelectedItem = "local";
            Assert.True(Input<TextBox>(editor, "other").IsReadOnly);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("local", editor.ReadValues()["credential"]);
            Assert.Equal("offline", editor.ReadValues()["other"]);
        }
        finally { window.Close(); }
    }

    private static PluginDefinition Definition(params PluginParameter[] parameters)
        => new("test.external-module", "processing", "External schema-owned module.", parameters);

    private static Window Open(Control editor)
    {
        var window = new Window { Width = 720, Height = 700, Content = editor };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static T Input<T>(PluginSettingsEditor editor, string key) where T : Control
        => Assert.Single(editor.GetLogicalDescendants().OfType<T>(), control => AutomationProperties.GetAutomationId(control) == key);
}
