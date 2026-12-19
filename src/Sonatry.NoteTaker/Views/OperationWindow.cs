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

public sealed class OperationWindow : Window
{
    private readonly OperationWindowViewModel viewModel;
    private bool allowClose;
    private bool closing;

    public OperationWindow(HostControlService control, Guid? sessionId = null, Guid? segmentId = null)
    {
        viewModel = new(control, sessionId, segmentId);
        DataContext = viewModel;
        Title = "Все операции · Sonatry";
        Width = 1120;
        Height = 820;
        MinWidth = 800;
        MinHeight = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var layout = new Grid { Margin = new Thickness(24), ColumnDefinitions = new ColumnDefinitions("280,*"), RowDefinitions = new RowDefinitions("*,Auto"), ColumnSpacing = 24, RowSpacing = 12 };
        layout.Children.Add(CreateCatalog());
        var details = CreateDetails();
        Grid.SetColumn(details, 1);
        layout.Children.Add(details);
        var close = new Button { Content = "Закрыть", HorizontalAlignment = HorizontalAlignment.Right };
        AutomationProperties.SetAutomationId(close, "operation-close");
        close.Click += (_, _) => Close();
        Grid.SetRow(close, 1);
        Grid.SetColumnSpan(close, 2);
        layout.Children.Add(close);
        Content = layout;
        AddHandler(KeyDownEvent, (_, args) =>
        {
            if (args.Key == Key.Escape || args.Key == Key.W && (args.KeyModifiers & (KeyModifiers.Meta | KeyModifiers.Control)) != 0)
            {
                args.Handled = true;
                Close();
            }
        }, RoutingStrategies.Tunnel);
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

    private Control CreateCatalog()
    {
        var panel = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 12 };
        panel.Bind(IsEnabledProperty, new Binding(nameof(OperationWindowViewModel.CanSelectOperation)));
        panel.Children.Add(new TextBlock { Text = "Все возможности", FontSize = 20, FontWeight = FontWeight.SemiBold });
        var search = new TextBox { PlaceholderText = "Поиск операций…" };
        AutomationProperties.SetAutomationId(search, "operation-search");
        search.Bind(TextBox.TextProperty, new Binding(nameof(OperationWindowViewModel.Search)) { Mode = BindingMode.TwoWay });
        Grid.SetRow(search, 1);
        panel.Children.Add(search);
        var list = new ListBox
        {
            ItemsSource = viewModel.Operations,
            ItemTemplate = new FuncDataTemplate<OperationDefinition>((operation, _) => new StackPanel
            {
                Spacing = 3,
                Children =
                {
                    new TextBlock { Text = operation?.Title, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = operation?.Id, FontSize = 11, Classes = { "muted" } }
                }
            })
        };
        AutomationProperties.SetAutomationId(list, "operation-list");
        list.Bind(ListBox.SelectedItemProperty, new Binding(nameof(OperationWindowViewModel.SelectedOperation)) { Mode = BindingMode.TwoWay });
        Grid.SetRow(list, 2);
        panel.Children.Add(list);
        return panel;
    }

    private Control CreateDetails()
    {
        var panel = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto,*"), RowSpacing = 12 };
        var title = new TextBlock { FontSize = 20, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        title.Bind(TextBlock.TextProperty, new Binding(nameof(OperationWindowViewModel.Title)));
        panel.Children.Add(title);
        var description = new TextBlock { TextWrapping = TextWrapping.Wrap, Classes = { "muted" } };
        description.Bind(TextBlock.TextProperty, new Binding(nameof(OperationWindowViewModel.Description)));
        Grid.SetRow(description, 1);
        panel.Children.Add(description);
        var schema = JsonText(readOnly: true);
        schema.MaxHeight = 180;
        schema.Bind(TextBox.TextProperty, new Binding(nameof(OperationWindowViewModel.InputSchema)));
        var expander = new Expander { Header = "Схема входа (JSON)", Content = schema, HorizontalAlignment = HorizontalAlignment.Stretch };
        Grid.SetRow(expander, 2);
        panel.Children.Add(expander);

        var inputPanel = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 6 };
        inputPanel.Children.Add(new TextBlock { Text = "Параметры (JSON)", Classes = { "setting-label" } });
        var sensitive = new TextBlock { TextWrapping = TextWrapping.Wrap, Classes = { "muted" } };
        sensitive.Bind(TextBlock.TextProperty, new Binding(nameof(OperationWindowViewModel.SensitiveNotice)));
        Grid.SetRow(sensitive, 1);
        inputPanel.Children.Add(sensitive);
        var input = JsonText(readOnly: false);
        AutomationProperties.SetAutomationId(input, "operation-input");
        input.Bind(TextBox.TextProperty, new Binding(nameof(OperationWindowViewModel.Input)) { Mode = BindingMode.TwoWay });
        input.Bind(IsEnabledProperty, new Binding(nameof(OperationWindowViewModel.CanEditInput)));
        Grid.SetRow(input, 2);
        inputPanel.Children.Add(input);
        Grid.SetRow(inputPanel, 3);
        panel.Children.Add(inputPanel);

        var actions = new StackPanel { Spacing = 8 };
        var confirmation = new CheckBox();
        AutomationProperties.SetAutomationId(confirmation, "operation-confirmation");
        confirmation.Bind(ContentControl.ContentProperty, new Binding(nameof(OperationWindowViewModel.ConfirmationLabel)));
        confirmation.Bind(IsVisibleProperty, new Binding(nameof(OperationWindowViewModel.RequiresConfirmation)));
        confirmation.Bind(IsEnabledProperty, new Binding(nameof(OperationWindowViewModel.CanSelectOperation)));
        confirmation.Bind(CheckBox.IsCheckedProperty, new Binding(nameof(OperationWindowViewModel.Confirmed)) { Mode = BindingMode.TwoWay });
        actions.Children.Add(confirmation);
        var invoke = new Button { Content = "Выполнить", Classes = { "primary" } };
        AutomationProperties.SetAutomationId(invoke, "operation-invoke");
        invoke.Bind(IsEnabledProperty, new Binding(nameof(OperationWindowViewModel.CanInvoke)));
        invoke.Click += async (_, _) => await viewModel.InvokeAsync();
        actions.Children.Add(invoke);
        Grid.SetRow(actions, 4);
        panel.Children.Add(actions);

        var outputPanel = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 6 };
        outputPanel.Children.Add(new TextBlock { Text = "Результат", Classes = { "setting-label" } });
        var output = JsonText(readOnly: true);
        AutomationProperties.SetAutomationId(output, "operation-output");
        output.Bind(TextBox.TextProperty, new Binding(nameof(OperationWindowViewModel.Output)));
        Grid.SetRow(output, 1);
        outputPanel.Children.Add(output);
        Grid.SetRow(outputPanel, 5);
        panel.Children.Add(outputPanel);
        return panel;
    }

    private static TextBox JsonText(bool readOnly) => new()
    {
        IsReadOnly = readOnly,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch,
        MinHeight = 80,
        Classes = { "code" }
    };
}
