using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Sonatry.Net.Host;
using Sonatry.NoteTaker.ViewModels;

namespace Sonatry.NoteTaker.Views;

public sealed class ProfilesWindow : Window
{
    private readonly ProfilesWindowViewModel viewModel;
    private bool allowClose;
    private bool closing;

    public ProfilesWindow(HostControlService control, string? selectedProfile = null)
    {
        viewModel = new(control, selectedProfile);
        DataContext = viewModel;
        Title = "Профили обработки · Sonatry";
        Width = 1080;
        Height = 800;
        MinWidth = 800;
        MinHeight = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var layout = new Grid { Margin = new Thickness(24), ColumnDefinitions = new ColumnDefinitions("220,*"), ColumnSpacing = 24 };
        layout.Children.Add(CreateProfiles());
        var editor = CreateEditor();
        Grid.SetColumn(editor, 1);
        layout.Children.Add(editor);
        Content = layout;
        AddHandler(KeyDownEvent, (_, args) =>
        {
            if (args.Key == Key.Escape || args.Key == Key.W && (args.KeyModifiers & (KeyModifiers.Meta | KeyModifiers.Control)) != 0)
            {
                args.Handled = true;
                Close();
            }
        }, RoutingStrategies.Tunnel);
        Opened += async (_, _) => await viewModel.LoadAsync();
        Closing += async (_, args) =>
        {
            if (allowClose)
                return;
            args.Cancel = true;
            if (closing)
                return;
            closing = true;
            await viewModel.DisposeAsync();
            allowClose = true;
            Close();
        };
    }

    private Control CreateProfiles()
    {
        var column = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 12 };
        column.Bind(IsEnabledProperty, new Binding(nameof(ProfilesWindowViewModel.CanEdit)));
        column.Children.Add(new TextBlock { Text = "Профили", FontSize = 24, FontWeight = FontWeight.SemiBold });
        var active = new TextBlock { TextWrapping = TextWrapping.Wrap, Classes = { "muted" } };
        active.Bind(TextBlock.TextProperty, new Binding(nameof(ProfilesWindowViewModel.ActiveProfileDescription)));
        Grid.SetRow(active, 1);
        column.Children.Add(active);
        var profiles = new ListBox { ItemsSource = viewModel.Profiles };
        AutomationProperties.SetAutomationId(profiles, "profiles-list");
        profiles.Bind(ListBox.SelectedItemProperty, new Binding(nameof(ProfilesWindowViewModel.SelectedProfile)) { Mode = BindingMode.TwoWay });
        Grid.SetRow(profiles, 2);
        column.Children.Add(profiles);
        return column;
    }

    private Control CreateEditor()
    {
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto,Auto"), RowSpacing = 14 };
        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 18 };
        summary.Bind(TextBlock.TextProperty, new Binding(nameof(ProfilesWindowViewModel.GraphSummary)));
        layout.Children.Add(summary);
        var tabs = new TabControl
        {
            ItemsSource = new[]
            {
                new TabItem { Header = "Распознавание", Content = CreateRecognition() },
                new TabItem { Header = "Граф (JSON)", Content = CreateGraph() }
            }
        };
        tabs.Bind(IsEnabledProperty, new Binding(nameof(ProfilesWindowViewModel.CanEdit)));
        Grid.SetRow(tabs, 1);
        layout.Children.Add(tabs);
        var pending = new TextBlock { Text = "Сохранённые настройки ещё не применены.", TextWrapping = TextWrapping.Wrap, Classes = { "muted" } };
        pending.Bind(IsVisibleProperty, new Binding(nameof(ProfilesWindowViewModel.HasPendingReload)));
        Grid.SetRow(pending, 2);
        layout.Children.Add(pending);
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(message, "profiles-message");
        message.Bind(TextBlock.TextProperty, new Binding(nameof(ProfilesWindowViewModel.Message)));
        Grid.SetRow(message, 3);
        layout.Children.Add(message);
        var validate = Action("Проверить граф", "profiles-validate", viewModel.ValidateAsync);
        var save = Action("Сохранить и применить", "profiles-save", viewModel.SaveAsync);
        save.Classes.Add("primary");
        var apply = Action("Применить сохранённое", "profiles-apply", viewModel.ApplyAsync, nameof(ProfilesWindowViewModel.CanApply));
        ToolTip.SetTip(apply, "Применение доступно после завершения активных записей и заданий.");
        var close = new Button { Content = "Закрыть" };
        AutomationProperties.SetAutomationId(close, "profiles-close");
        close.Click += (_, _) => Close();
        var actions = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 10, LineSpacing = 10, Children = { validate, save, apply, close } };
        Grid.SetRow(actions, 4);
        layout.Children.Add(actions);
        return layout;
    }

    private Control CreateRecognition()
    {
        var body = new StackPanel { Spacing = 16, Margin = new Thickness(0, 16, 0, 16) };
        body.Children.Add(Field("Модуль распознавания речи", Selector(viewModel.Recognizers, nameof(ProfilesWindowViewModel.RecognizerId), "profiles-recognizer")));
        body.Children.Add(Field("Разделение речи на фрагменты", Selector(viewModel.Segmenters, nameof(ProfilesWindowViewModel.SegmenterId), "profiles-segmenter")));
        body.Children.Add(Field("Язык речи", Text(nameof(ProfilesWindowViewModel.Language), "profiles-language", "auto / ru / en")));
        body.Children.Add(new TextBlock { Text = "Для автоматического выбора языка укажите auto. Модель и её параметры задаются в настройках модуля распознавания.", TextWrapping = TextWrapping.Wrap, Classes = { "muted" } });
        body.Children.Add(new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = 24,
            LineSpacing = 16,
            Children =
            {
                Field("Жёсткий максимум речевого окна, с (1–30)", Text(nameof(ProfilesWindowViewModel.ChunkSeconds), "profiles-chunk")),
                Field("Очередь аудио (1–16)", Text(nameof(ProfilesWindowViewModel.AudioQueueCapacity), "profiles-queue"))
            }
        });
        var windowHelp = new TextBlock
        {
            Text = "Этот предел ограничивает длину аудио для одного распознавания. Интерфейс обновляется независимо от длины речевого окна.",
            TextWrapping = TextWrapping.Wrap,
            Classes = { "muted" }
        };
        AutomationProperties.SetAutomationId(windowHelp, "profiles-window-help");
        body.Children.Add(windowHelp);
        var shortWindow = new TextBlock { TextWrapping = TextWrapping.Wrap, Classes = { "muted" } };
        AutomationProperties.SetAutomationId(shortWindow, "profiles-window-warning");
        shortWindow.Bind(TextBlock.TextProperty, new Binding(nameof(ProfilesWindowViewModel.ShortWindowHint)));
        shortWindow.Bind(IsVisibleProperty, new Binding(nameof(ProfilesWindowViewModel.HasShortWindowHint)));
        body.Children.Add(shortWindow);
        body.Children.Add(new TextBlock { Text = "Постобработка реплик", FontWeight = FontWeight.SemiBold });
        body.Children.Add(new TextBlock { Text = "Выберите включённые модули перевода или быстрого анализа. Они сохраняют результат рядом с исходным текстом.", TextWrapping = TextWrapping.Wrap, Classes = { "muted" } });
        var processors = new ItemsControl
        {
            ItemsSource = viewModel.Postprocessors,
            ItemTemplate = new FuncDataTemplate<ProfilePostprocessorOption>((option, _) =>
            {
                var checkbox = new CheckBox { Content = new TextBlock { Text = option?.Title, TextWrapping = TextWrapping.Wrap }, Margin = new Thickness(0, 4), DataContext = option };
                if (option is not null)
                {
                    AutomationProperties.SetAutomationId(checkbox, "profiles-processor-" + option.Id);
                    checkbox.Bind(CheckBox.IsCheckedProperty, new Binding(nameof(ProfilePostprocessorOption.IsSelected)) { Mode = BindingMode.TwoWay });
                }
                return checkbox;
            })
        };
        body.Children.Add(processors);
        var none = new TextBlock { Text = "Нет включённых модулей постобработки. Их можно включить в настройках модулей.", TextWrapping = TextWrapping.Wrap, Classes = { "muted" } };
        none.Bind(IsVisibleProperty, new Binding(nameof(ProfilesWindowViewModel.NoPostprocessors)));
        body.Children.Add(none);
        return new ScrollViewer { Content = body };
    }

    private Control CreateGraph()
    {
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*"), RowSpacing = 12, Margin = new Thickness(0, 16, 0, 0) };
        layout.Children.Add(new TextBlock
        {
            Text = "Стандартный граф передаёт аудио от источника в модуль разделения речи, затем в модуль распознавания. Собственный граф позволяет добавить промежуточную обработку. Проверка использует включённые модули и не запускает запись.",
            TextWrapping = TextWrapping.Wrap,
            Classes = { "muted" }
        });
        var custom = new CheckBox { Content = "Использовать собственный граф" };
        AutomationProperties.SetAutomationId(custom, "profiles-custom-graph");
        custom.Bind(CheckBox.IsCheckedProperty, new Binding(nameof(ProfilesWindowViewModel.UseCustomPipeline)) { Mode = BindingMode.TwoWay });
        Grid.SetRow(custom, 1);
        layout.Children.Add(custom);
        var insert = new Button { Content = "Вставить стандартный граф" };
        insert.Click += (_, _) => viewModel.InsertStandardGraph();
        Grid.SetRow(insert, 2);
        layout.Children.Add(insert);
        var graph = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, Classes = { "code" }, MinHeight = 220 };
        AutomationProperties.SetAutomationId(graph, "profiles-graph");
        graph.Bind(TextBox.TextProperty, new Binding(nameof(ProfilesWindowViewModel.PipelineJson)) { Mode = BindingMode.TwoWay });
        graph.Bind(IsEnabledProperty, new Binding(nameof(ProfilesWindowViewModel.UseCustomPipeline)));
        Grid.SetRow(graph, 3);
        layout.Children.Add(graph);
        return layout;
    }

    private static Control Field(string label, Control input) => new StackPanel
    {
        Spacing = 6,
        Children = { new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, Classes = { "setting-label" } }, input }
    };
    private static ComboBox Selector(System.Collections.IEnumerable options, string property, string id)
    {
        var selector = new ComboBox { ItemsSource = options, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetAutomationId(selector, id);
        selector.Bind(ComboBox.SelectedItemProperty, new Binding(property) { Mode = BindingMode.TwoWay });
        return selector;
    }
    private static TextBox Text(string property, string id, string? placeholder = null)
    {
        var input = new TextBox { PlaceholderText = placeholder };
        AutomationProperties.SetAutomationId(input, id);
        input.Bind(TextBox.TextProperty, new Binding(property) { Mode = BindingMode.TwoWay });
        return input;
    }
    private static Button Action(string title, string id, Func<Task> run, string enabled = nameof(ProfilesWindowViewModel.CanEdit))
    {
        var button = new Button { Content = title };
        AutomationProperties.SetAutomationId(button, id);
        button.Bind(IsEnabledProperty, new Binding(enabled));
        button.Click += async (_, _) => await run();
        return button;
    }
}
