using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Sonatry.Configuration;
using Sonatry.NoteTaker.ViewModels;

namespace Sonatry.NoteTaker.Views;

public sealed class PluginSettingsEditor : UserControl
{
    private readonly Dictionary<string, string> originalValues;
    private readonly Dictionary<PluginSettingField, Control> inputs = [];

    public PluginSettingsEditor(PluginDefinition definition, IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(values);
        originalValues = new Dictionary<string, string>(values, StringComparer.Ordinal);
        Fields = definition.Parameters.Select(parameter => new PluginSettingField(parameter,
            values.GetValueOrDefault(parameter.Key, parameter.Default))).ToArray();
        var body = new StackPanel { Spacing = 20 };
        foreach (var field in Fields)
            body.Children.Add(CreateField(field));
        if (Fields.Count == 0)
            body.Children.Add(new TextBlock { Text = "У этого модуля нет параметров.", Classes = { "muted" } });
        Content = body;
    }

    public IReadOnlyList<PluginSettingField> Fields
    {
        get;
    }

    public Dictionary<string, string> ReadValues()
    {
        foreach (var field in Fields)
        {
            try
            {
                field.Validate();
            }
            catch (SonatryException)
            {
                inputs[field].Focus();
                throw;
            }
        }
        var values = new Dictionary<string, string>(originalValues, StringComparer.Ordinal);
        foreach (var field in Fields)
            values[field.Parameter.Key] = field.Value;
        return values;
    }

    private Control CreateField(PluginSettingField field)
    {
        var group = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 16) };
        AutomationProperties.SetAutomationId(group, "setting-group-" + field.Parameter.Key);
        group.Children.Add(new TextBlock { Text = field.Label, TextWrapping = TextWrapping.Wrap, Classes = { "setting-label" } });
        var input = CreateInput(field);
        inputs.Add(field, input);
        AutomationProperties.SetName(input, field.Label);
        AutomationProperties.SetAutomationId(input, field.Parameter.Key);
        AutomationProperties.SetHelpText(input, field.HelpText);
        if (field.Parameter.Kind is "file" or "directory" or "executable" && field.Parameter.Choices is null)
            group.Children.Add(CreatePathInput(field, input));
        else
            group.Children.Add(input);
        if (field.HelpText.Length > 0)
            group.Children.Add(new TextBlock { Text = field.HelpText, TextWrapping = TextWrapping.Wrap, Classes = { "muted" } });
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Classes = { "validation-error" } };
        error.Bind(TextBlock.TextProperty, new Binding(nameof(PluginSettingField.Error)) { Source = field });
        error.Bind(IsVisibleProperty, new Binding(nameof(PluginSettingField.HasError)) { Source = field });
        group.Children.Add(error);
        return group;
    }

    private static Control CreateInput(PluginSettingField field)
    {
        if (field.Parameter.Choices is { } choices)
        {
            var select = new ComboBox { ItemsSource = choices, SelectedItem = field.Value, HorizontalAlignment = HorizontalAlignment.Stretch };
            select.SelectionChanged += (_, _) =>
            {
                if (select.SelectedItem is string selected)
                    field.Value = selected;
            };
            field.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(PluginSettingField.Value) && select.SelectedItem as string != field.Value)
                    select.SelectedItem = field.Value;
            };
            return select;
        }
        if (field.Parameter.Kind == "boolean")
        {
            var toggle = new CheckBox { Content = "Включено" };
            toggle.Bind(ToggleButton.IsCheckedProperty,
                new Binding(nameof(PluginSettingField.BooleanValue)) { Source = field, Mode = BindingMode.TwoWay });
            return toggle;
        }
        var text = new TextBox
        {
            AcceptsReturn = field.Parameter.Kind == "json",
            MinHeight = field.Parameter.Kind == "json" ? 120 : 0,
            TextWrapping = field.Parameter.Kind == "json" ? TextWrapping.Wrap : TextWrapping.NoWrap,
            IsReadOnly = field.IsCredentialReference,
            PlaceholderText = field.IsCredentialReference ? "Выберите сохранённый ключ в настройках ключей" : field.Parameter.Default,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        text.Bind(TextBox.TextProperty, new Binding(nameof(PluginSettingField.Value)) { Source = field, Mode = BindingMode.TwoWay });
        return text;
    }

    private Control CreatePathInput(PluginSettingField field, Control input)
    {
        var panel = new StackPanel { Spacing = 6 };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        var browse = new Button { Content = field.Parameter.Kind == "directory" ? "Выбрать папку…" : "Выбрать файл…" };
        Grid.SetColumn(browse, 1);
        row.Children.Add(input);
        row.Children.Add(browse);
        var notice = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false, Classes = { "validation-error" } };
        browse.Click += async (_, _) =>
        {
            browse.IsEnabled = false;
            notice.IsVisible = false;
            try
            {
                var provider = TopLevel.GetTopLevel(this)?.StorageProvider;
                if (provider is null)
                    throw new InvalidOperationException("Выбор пути недоступен в этом окне.");
                var path = await PickPathAsync(provider, field);
                if (path is not null)
                    field.Value = path;
            }
            catch (Exception exception)
            {
                notice.Text = "Не удалось выбрать путь: " + exception.Message;
                notice.IsVisible = true;
            }
            finally { browse.IsEnabled = true; }
        };
        panel.Children.Add(row);
        panel.Children.Add(notice);
        return panel;
    }

    private static async Task<string?> PickPathAsync(IStorageProvider provider, PluginSettingField field)
    {
        IReadOnlyList<IStorageItem> selected;
        if (field.Parameter.Kind == "directory")
        {
            if (!provider.CanPickFolder)
                throw new InvalidOperationException("Выбор папки не поддерживается. Можно ввести путь вручную.");
            selected = await provider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = field.Label, AllowMultiple = false });
        }
        else
        {
            if (!provider.CanOpen)
                throw new InvalidOperationException("Выбор файла не поддерживается. Можно ввести путь вручную.");
            selected = await provider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = field.Label, AllowMultiple = false });
        }
        try
        {
            if (selected.Count == 0)
                return null;
            return selected[0].TryGetLocalPath() ?? throw new InvalidOperationException("Нужен путь к локальному файлу или папке.");
        }
        finally
        {
            foreach (var item in selected)
                item.Dispose();
        }
    }
}
