using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Sonatry.Api;
using Sonatry.Configuration;
using Sonatry.Net.Host;

namespace Sonatry.NoteTaker.Views;

public sealed class CaptureWindow : Window
{
    private readonly HostControlService control;
    private readonly TextBox title = new() { Text = "Встреча " + DateTime.Now.ToString("dd MMM, HH:mm"), PlaceholderText = "Название встречи" };
    private readonly ComboBox profile;
    private readonly TextBlock profileSummary = new() { TextWrapping = TextWrapping.Wrap, Classes = { "muted" } };
    private readonly TextBlock pendingProfiles = new()
    {
        Text = "Сохранённые изменения ещё не применены. Запись использует параметры работающего движка. Примените изменения в настройках профилей, когда движок свободен.",
        TextWrapping = TextWrapping.Wrap,
        Classes = { "muted" },
        IsVisible = false
    };
    private readonly Button configureProfiles = new() { Content = "Настроить профили…", HorizontalAlignment = HorizontalAlignment.Left };
    private readonly StackPanel sources = new() { Spacing = 12 };
    private readonly TextBlock message = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button refresh = new() { Content = "Обновить устройства" };
    private readonly Button start = new() { Content = "Начать запись", Classes = { "primary" }, IsEnabled = false };
    private readonly List<(AudioCaptureStatus Source, CheckBox Enabled, ComboBox Device)> choices = [];
    private bool loading;
    private bool loadingProfiles;
    private bool configuringProfiles;
    private HostConfiguration? recognitionConfiguration;

    public CaptureWindow(HostControlService control, IReadOnlyList<string> profiles, string? selectedProfile)
    {
        this.control = control;
        DialogShortcuts.Attach(this);
        Title = "Новая встреча";
        Width = 620;
        Height = 720;
        MinWidth = 520;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        profile = new()
        {
            ItemsSource = profiles,
            SelectedItem = selectedProfile,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        AutomationProperties.SetAutomationId(title, "capture-title");
        AutomationProperties.SetAutomationId(profile, "capture-profile");
        AutomationProperties.SetAutomationId(profileSummary, "capture-profile-summary");
        AutomationProperties.SetAutomationId(pendingProfiles, "capture-profiles-pending");
        AutomationProperties.SetAutomationId(configureProfiles, "capture-configure-profiles");
        AutomationProperties.SetAutomationId(refresh, "capture-refresh");
        AutomationProperties.SetAutomationId(start, "start-recording");
        AutomationProperties.SetAutomationId(message, "capture-message");
        message.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("SecondaryTextBrush"));
        refresh.Click += async (_, _) => await LoadSourcesAsync();
        profile.SelectionChanged += (_, _) => UpdateProfileSummary();
        configureProfiles.Click += async (_, _) =>
        {
            if (loading || configuringProfiles || loadingProfiles)
                return;
            configuringProfiles = true;
            configureProfiles.IsEnabled = false;
            UpdateStartState();
            try
            {
                await new ProfilesWindow(control, profile.SelectedItem as string).ShowDialog(this);
            }
            catch (Exception error) { message.Text = error.Message; }
            finally
            {
                configuringProfiles = false;
                await LoadProfilesAsync();
            }
        };
        start.Click += (_, _) =>
        {
            if (loading || loadingProfiles || configuringProfiles)
                return;
            var selected = choices.Where(choice => choice.Enabled.IsChecked == true)
                .Select(choice => new AudioCaptureSelection(choice.Source.SourceId,
                    (choice.Device.SelectedItem as AudioCaptureDevice)?.Id ?? "", choice.Source.SourceId)).ToArray();
            if (selected.Length == 0 || selected.Any(selection => selection.DeviceId.Length == 0))
            {
                message.Text = "Выберите источник и аудиоустройство.";
                return;
            }
            Close(new CreateCaptureCommand(selected, Guid.NewGuid().ToString(), profile.SelectedItem as string, title.Text));
        };
        var layout = new Grid { RowDefinitions = new("Auto,*,Auto") };
        layout.Children.Add(new StackPanel
        {
            Margin = new Thickness(24, 24, 24, 16),
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Новая встреча", FontSize = 24, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = "Выберите, что записывать. Можно включить оба источника.", TextWrapping = TextWrapping.Wrap, Classes = { "muted" } }
            }
        });
        var sourceHeader = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 12 };
        sourceHeader.Children.Add(new TextBlock { Text = "Что записывать", FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(refresh, 1);
        sourceHeader.Children.Add(refresh);
        var body = new StackPanel { Margin = new Thickness(24, 0, 24, 24), Spacing = 20 };
        body.Children.Add(new StackPanel { Spacing = 8, Children = { new TextBlock { Text = "Название встречи", Classes = { "setting-label" } }, title } });
        body.Children.Add(sourceHeader);
        body.Children.Add(sources);
        body.Children.Add(new Expander
        {
            Header = "Параметры распознавания",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = new StackPanel
            {
                Spacing = 8,
                Margin = new Thickness(0, 12, 0, 0),
                Children =
                {
                    new TextBlock { Text = "Профиль", Classes = { "setting-label" } }, profile,
                    profileSummary, pendingProfiles, configureProfiles
                }
            }
        });
        AutomationProperties.SetAutomationId(body.Children.OfType<Expander>().Single(), "capture-recognition-settings");
        var scroll = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        Grid.SetRow(scroll, 1);
        layout.Children.Add(scroll);
        var cancel = DialogShortcuts.CloseButton(this, "Отмена");
        AutomationProperties.SetAutomationId(cancel, "capture-cancel");
        var actions = new Grid { ColumnDefinitions = new("*,Auto,Auto"), ColumnSpacing = 12 };
        actions.Children.Add(message);
        Grid.SetColumn(cancel, 1);
        actions.Children.Add(cancel);
        Grid.SetColumn(start, 2);
        actions.Children.Add(start);
        var footer = new Border { Padding = new Thickness(24, 16), BorderThickness = new Thickness(0, 1, 0, 0), Child = actions };
        footer.Bind(Border.BackgroundProperty, new DynamicResourceExtension("SurfaceBrush"));
        footer.Bind(Border.BorderBrushProperty, new DynamicResourceExtension("BorderBrush"));
        Grid.SetRow(footer, 2);
        layout.Children.Add(footer);
        Content = layout;
        Opened += async (_, _) =>
        {
            title.Focus();
            await LoadProfilesAsync();
            await LoadSourcesAsync();
        };
    }

    private async Task LoadProfilesAsync()
    {
        if (loadingProfiles)
            return;
        loadingProfiles = true;
        configureProfiles.IsEnabled = false;
        profile.IsEnabled = false;
        UpdateStartState();
        try
        {
            var selected = profile.SelectedItem as string;
            var state = await Task.Run(() => control.Use(runtime =>
                (Active: runtime.Configuration, Saved: control.Actions.Configuration(HostIdentity.Local))));
            recognitionConfiguration = state.Active;
            pendingProfiles.IsVisible = state.Saved.PendingReload;
            profile.ItemsSource = recognitionConfiguration.Profiles.Keys.Order(StringComparer.Ordinal).ToArray();
            profile.SelectedItem = selected is not null && recognitionConfiguration.Profiles.ContainsKey(selected)
                ? selected : recognitionConfiguration.ActiveProfile;
            UpdateProfileSummary();
        }
        catch (Exception error) { profileSummary.Text = "Не удалось загрузить параметры профиля: " + error.Message; }
        finally
        {
            loadingProfiles = false;
            configureProfiles.IsEnabled = !loading;
            profile.IsEnabled = true;
            UpdateStartState();
        }
    }

    private void UpdateProfileSummary()
    {
        if (profile.SelectedItem is not string id || recognitionConfiguration is null || !recognitionConfiguration.Profiles.TryGetValue(id, out var selected))
        {
            profileSummary.Text = "Выберите профиль распознавания.";
            return;
        }
        var language = selected.Language switch
        {
            "auto" => "автоматически",
            "ru" => "русский",
            "en" => "английский",
            _ => selected.Language
        };
        profileSummary.Text = $"Язык: {language} · ASR: {ModuleName(selected.RecognizerId)}\nМаксимальное окно: {selected.ChunkSeconds} с · Сегментатор: {ModuleName(selected.SegmenterId)}";
    }

    private string ModuleName(string id)
        => recognitionConfiguration?.Plugins.TryGetValue(id, out var instance) == true && instance.Type != id ? $"{id} ({instance.Type})" : id;

    private async Task LoadSourcesAsync()
    {
        if (loading)
            return;
        loading = true;
        refresh.IsEnabled = false;
        configureProfiles.IsEnabled = false;
        start.IsEnabled = false;
        var selected = choices.ToDictionary(choice => choice.Source.SourceId,
            choice => (Enabled: choice.Enabled.IsChecked == true, DeviceId: (choice.Device.SelectedItem as AudioCaptureDevice)?.Id));
        try
        {
            message.Text = "Поиск устройств…";
            var statuses = await Task.Run(() => control.Actions.Capture(HostIdentity.Local, CancellationToken.None));
            choices.Clear();
            sources.Children.Clear();
            foreach (var source in statuses)
            {
                selected.TryGetValue(source.SourceId, out var previous);
                var previousDevice = source.Devices.FirstOrDefault(device => device.Id == previous.DeviceId);
                var enabled = new CheckBox
                {
                    Content = source.DisplayName == "Системный звук" ? "Звук компьютера" : source.DisplayName,
                    IsEnabled = source.Available,
                    IsChecked = source.Available && previous.Enabled && previousDevice is not null,
                    FontSize = 16,
                    FontWeight = FontWeight.SemiBold
                };
                var devices = new ComboBox
                {
                    ItemsSource = source.Devices,
                    SelectedItem = previousDevice ?? source.Devices.FirstOrDefault(device => device.IsDefault) ?? source.Devices.FirstOrDefault(),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    IsEnabled = source.Available && source.Devices.Count > 0,
                    PlaceholderText = "Устройства не найдены",
                    ItemTemplate = new FuncDataTemplate<AudioCaptureDevice>((device, _) => new TextBlock { Text = device?.Name, TextTrimming = TextTrimming.CharacterEllipsis })
                };
                AutomationProperties.SetAutomationId(enabled, "capture-source:" + source.SourceId);
                AutomationProperties.SetAutomationId(devices, "capture-device:" + source.SourceId);
                enabled.IsCheckedChanged += (_, _) => UpdateStartState(updateHint: true);
                devices.SelectionChanged += (_, _) => UpdateStartState(updateHint: true);
                var state = new TextBlock { Text = PermissionSummary(source), Classes = { "muted" }, TextWrapping = TextWrapping.Wrap };
                ToolTip.SetTip(state, source.UnavailableReason ?? source.Permission.Message);
                var row = new StackPanel { Spacing = 10 };
                row.Children.Add(enabled);
                row.Children.Add(devices);
                row.Children.Add(state);
                if (source.Permission.CanRequest)
                {
                    var permission = new Button { Content = "Разрешить доступ" };
                    permission.Click += async (_, _) =>
                    {
                        try
                        {
                            permission.IsEnabled = false;
                            await Task.Run(() => control.Actions.RequestCapturePermission(HostIdentity.Local, source.SourceId, CancellationToken.None));
                            await LoadSourcesAsync();
                        }
                        catch (Exception error) { message.Text = error.Message; }
                        finally { permission.IsEnabled = true; }
                    };
                    AutomationProperties.SetAutomationId(permission, "capture-permission:" + source.SourceId);
                    row.Children.Add(permission);
                }
                choices.Add((source, enabled, devices));
                var card = new Border { Child = row, Padding = new Thickness(16), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10) };
                card.Bind(Border.BackgroundProperty, new DynamicResourceExtension("SurfaceBrush"));
                card.Bind(Border.BorderBrushProperty, new DynamicResourceExtension("BorderBrush"));
                sources.Children.Add(card);
            }
            message.Text = statuses.Count == 0 ? "Источники не найдены. Проверьте настройки модулей."
                : choices.Any(choice => choice.Enabled.IsChecked == true) ? "" : "Выберите источник записи.";
        }
        catch (Exception error) { message.Text = error.Message; }
        finally
        {
            loading = false;
            refresh.IsEnabled = true;
            configureProfiles.IsEnabled = !loadingProfiles && !configuringProfiles;
            UpdateStartState();
        }
    }

    private void UpdateStartState(bool updateHint = false)
    {
        var selected = choices.Where(choice => choice.Enabled.IsChecked == true).ToArray();
        var profileAvailable = profile.SelectedItem is string id && recognitionConfiguration?.Profiles.ContainsKey(id) == true;
        start.IsEnabled = !loading && !loadingProfiles && !configuringProfiles && profileAvailable && selected.Length > 0 && selected.All(choice => choice.Device.SelectedItem is AudioCaptureDevice);
        if (updateHint)
            message.Text = start.IsEnabled ? "" : "Выберите источник записи.";
    }

    private static string PermissionSummary(AudioCaptureStatus source) => source.UnavailableReason ?? (source.Permission.State switch
    {
        "granted" => "Доступ разрешён.",
        "notDetermined" => "Разрешите доступ, чтобы записывать звук.",
        "denied" => "Доступ запрещён. Разрешите его в настройках системы.",
        "restricted" => "Доступ ограничен настройками системы.",
        "unknown" => "Состояние доступа пока неизвестно.",
        _ => source.Permission.Message
    });
}
