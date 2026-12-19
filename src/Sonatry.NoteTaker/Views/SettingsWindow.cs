using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Sonatry.Api;
using Sonatry.Configuration;
using Sonatry.Net.Host;
using Sonatry.NoteTaker.Services;

namespace Sonatry.NoteTaker.Views;

public sealed class SettingsWindow : Window
{
    private readonly HostControlService control;
    private readonly ThemeService? themes;
    private readonly ListBox modules = new();
    private readonly ContentControl editorContent = new();
    private readonly TextBlock description = new() { TextWrapping = TextWrapping.Wrap, Classes = { "muted" } };
    private readonly TextBlock moduleTitle = new() { FontSize = 22, FontWeight = FontWeight.SemiBold };
    private readonly TextBlock message = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock appearanceMessage = new() { TextWrapping = TextWrapping.Wrap, Classes = { "muted" } };
    private readonly CheckBox enabled = new() { Content = "Модуль включён" };
    private readonly Button providerKey = new() { Content = "Добавить ключ провайдера", IsVisible = false };
    private readonly ComboBox themeSelector = new()
    {
        ItemsSource = new[] { "Как в системе", "Светлая", "Тёмная" },
        MinWidth = 240,
        HorizontalAlignment = HorizontalAlignment.Left
    };
    private string[] moduleIds = [];
    private ConfigurationSnapshot? snapshot;
    private PluginSettingsEditor? editor;
    private string? selectedId;
    private PluginInstance? selectedInstance;

    public SettingsWindow(HostControlService control, ThemeService? themes = null)
    {
        this.control = control;
        this.themes = themes ?? (Avalonia.Application.Current as App)?.EnsureThemes(control.Settings.Path);
        DialogShortcuts.Attach(this);
        Title = "Настройки";
        Width = 1040;
        Height = 760;
        MinWidth = 780;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var tabs = new TabControl
        {
            ItemsSource = new[]
            {
                new TabItem { Header = "Оформление", Content = CreateAppearance() },
                new TabItem { Header = "Модули", Content = CreateModules() }
            }
        };
        AutomationProperties.SetAutomationId(tabs, "settings-tabs");
        var body = new Grid { Margin = new Thickness(24), RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 18 };
        body.Children.Add(new TextBlock { Text = "Настройки", FontSize = 28, FontWeight = FontWeight.SemiBold });
        Grid.SetRow(tabs, 1);
        body.Children.Add(tabs);
        var close = DialogShortcuts.CloseButton(this);
        close.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetRow(close, 2);
        body.Children.Add(close);
        Content = body;
        Opened += async (_, _) => await LoadAsync();
        if (this.themes is not null)
        {
            this.themes.PreferenceChanged += UpdateThemeSelection;
            Closed += (_, _) => this.themes.PreferenceChanged -= UpdateThemeSelection;
        }
    }

    private Control CreateAppearance()
    {
        var body = new StackPanel { Spacing = 16, Margin = new Thickness(0, 24), MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left };
        body.Children.Add(new TextBlock { Text = "Тема приложения", FontSize = 20, FontWeight = FontWeight.SemiBold });
        body.Children.Add(new TextBlock
        {
            Text = "Выберите светлое или тёмное оформление. В режиме «Как в системе» Sonatry следует настройкам операционной системы.",
            TextWrapping = TextWrapping.Wrap,
            Classes = { "muted" }
        });
        AutomationProperties.SetAutomationId(themeSelector, "settings-theme");
        themeSelector.IsEnabled = themes is not null;
        themeSelector.SelectedIndex = (int)(themes?.Preference ?? ThemePreference.System);
        themeSelector.SelectionChanged += (_, _) => ChangeTheme();
        body.Children.Add(themeSelector);
        appearanceMessage.Text = themes is null
            ? "Оформление недоступно в этом окне."
            : "Изменение применяется сразу. Оно не меняет настройки распознавания и не требует перезапуска.";
        body.Children.Add(appearanceMessage);
        return body;
    }

    private Control CreateModules()
    {
        modules.SelectionChanged += (_, _) => SelectModule();
        AutomationProperties.SetAutomationId(modules, "settings-modules");
        modules.ItemTemplate = new FuncDataTemplate<string>((id, _) =>
        {
            var instance = id is null ? null : snapshot?.Configuration.Plugins.GetValueOrDefault(id);
            return new StackPanel
            {
                Spacing = 3,
                Margin = new Thickness(0, 6),
                Children =
                {
                    new TextBlock { Text = id, FontWeight = FontWeight.Medium, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = instance is null ? "Недоступен" : (instance.Enabled ? "Включён" : "Выключен") + " · " + instance.Type,
                        FontSize = 12, TextWrapping = TextWrapping.Wrap, Classes = { "muted" } }
                }
            };
        });
        var header = new StackPanel { Spacing = 8, Children = { moduleTitle, description, enabled } };
        var right = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto"), RowSpacing = 20, Margin = new Thickness(24, 20, 0, 0) };
        right.Children.Add(header);
        var scroll = new ScrollViewer { Content = editorContent, Margin = new Thickness(0, 0, 12, 0) };
        Grid.SetRow(scroll, 1);
        right.Children.Add(scroll);
        Grid.SetRow(message, 2);
        right.Children.Add(message);
        var save = new Button { Content = "Сохранить модуль", Classes = { "primary" } };
        AutomationProperties.SetAutomationId(save, "settings-save-module");
        save.Click += async (_, _) => await SaveAsync();
        AutomationProperties.SetAutomationId(providerKey, "settings-provider-key");
        providerKey.Click += async (_, _) =>
        {
            var field = editor?.Fields.FirstOrDefault(value => value.IsCredentialReference);
            var name = await new CredentialWindow(control, field?.Value).ShowDialog<string?>(this);
            if (name is not null && field is not null)
            {
                field.Value = name;
                message.Text = "Ключ сохранён. Сохраните настройки модуля, чтобы использовать его.";
            }
        };
        var profiles = new Button { Content = "Профили распознавания…" };
        AutomationProperties.SetAutomationId(profiles, "settings-profiles");
        profiles.Click += async (_, _) => await ShowConfigurationDialogAsync(new ProfilesWindow(control));
        var operations = new Button { Content = "Расширенные команды…" };
        AutomationProperties.SetAutomationId(operations, "settings-operations");
        operations.Click += async (_, _) => await ShowConfigurationDialogAsync(new OperationWindow(control));
        var actions = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 10, LineSpacing = 10, Children = { save, providerKey, profiles, operations } };
        Grid.SetRow(actions, 3);
        right.Children.Add(actions);
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("250,*"), Margin = new Thickness(0, 4, 0, 0) };
        body.Children.Add(modules);
        Grid.SetColumn(right, 1);
        body.Children.Add(right);
        return body;
    }

    private void ChangeTheme()
    {
        if (themes is null || themeSelector.SelectedIndex < 0)
            return;
        var selected = (ThemePreference)themeSelector.SelectedIndex;
        if (themes.Preference == selected)
            return;
        try
        {
            themes.SetPreference(selected);
            appearanceMessage.Text = "Тема сохранена. Настройки распознавания не изменились.";
        }
        catch (Exception error)
        {
            themeSelector.SelectedIndex = (int)themes.Preference;
            appearanceMessage.Text = "Не удалось сохранить оформление: " + error.Message;
        }
    }

    private void UpdateThemeSelection(object? sender, EventArgs args)
    {
        if (themes is not null)
            themeSelector.SelectedIndex = (int)themes.Preference;
    }

    private async Task ShowConfigurationDialogAsync(Window dialog)
    {
        await dialog.ShowDialog(this);
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            snapshot = await Task.Run(() => control.Actions.Configuration(HostIdentity.Local));
            var ids = snapshot.Configuration.Plugins.Keys.Order(StringComparer.Ordinal).ToArray();
            if (!moduleIds.SequenceEqual(ids))
            {
                var index = Array.IndexOf(ids, selectedId);
                moduleIds = ids;
                modules.ItemsSource = moduleIds;
                modules.SelectedIndex = Math.Max(0, index);
            }
            SelectModule();
            message.Text = snapshot.PendingReload ? "Есть сохранённые настройки, которые ещё не применены." : "Настройки модулей применены.";
        }
        catch (Exception error) { message.Text = error.Message; }
    }

    private void SelectModule()
    {
        if (snapshot is null || modules.SelectedIndex < 0 || modules.SelectedIndex >= moduleIds.Length)
            return;
        var id = moduleIds[modules.SelectedIndex];
        var instance = snapshot.Configuration.Plugins[id];
        if (id == selectedId && selectedInstance is { } previous && previous.Type == instance.Type &&
            previous.Enabled == instance.Enabled && previous.Settings.SequenceEqual(instance.Settings))
            return;
        selectedId = id;
        selectedInstance = instance;
        var definition = snapshot.PluginTypes.FirstOrDefault(type => type.Type == instance.Type);
        moduleTitle.Text = selectedId;
        description.Text = definition?.Description ?? $"Модуль {instance.Type} недоступен.";
        enabled.IsChecked = instance.Enabled;
        editor = definition is null ? null : new(definition, instance.Settings);
        editorContent.Content = editor;
        providerKey.IsVisible = editor?.Fields.Any(field => field.IsCredentialReference) == true;
    }

    private async Task SaveAsync()
    {
        try
        {
            if (snapshot is null || selectedId is null || editor is null)
                return;
            var values = editor.ReadValues();
            var configuration = ConfigurationStore.Snapshot(snapshot.Configuration);
            var revision = snapshot.Revision;
            var current = configuration.Plugins[selectedId];
            configuration.Plugins[selectedId] = current with { Enabled = enabled.IsChecked == true, Settings = values };
            var result = await Task.Run(() => control.Actions.PutConfiguration(HostIdentity.Local,
                new(configuration, Reload: !control.Busy()) { ExpectedRevision = revision }));
            await LoadAsync();
            if (result.PendingReload)
                message.Text = "Сохранено. Примените настройки после завершения активной записи или задания.";
        }
        catch (Exception error) { message.Text = error.Message; }
    }
}
