using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using Sonatry.Net.Host;

namespace Sonatry.NoteTaker.Views;

public sealed class SearchWindow : Window
{
    public SearchWindow(HostControlService control, string initialQuery = "")
    {
        DialogShortcuts.Attach(this);
        Title = "Поиск по встречам";
        Width = 840;
        Height = 640;
        MinWidth = 600;
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var query = new TextBox { PlaceholderText = "Слово или фраза", Text = initialQuery, HorizontalAlignment = HorizontalAlignment.Stretch };
        var results = new ListBox
        {
            BorderThickness = new Thickness(0),
            ItemTemplate = new FuncDataTemplate<SearchHit>((hit, _) =>
            {
                var heading = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 16 };
                heading.Children.Add(new TextBlock { Text = hit?.Title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
                var time = new TextBlock { Text = hit?.Start.ToString("hh\\:mm\\:ss"), Classes = { "muted" }, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(time, 1);
                heading.Children.Add(time);
                return new StackPanel
                {
                    Margin = new Thickness(12),
                    Spacing = 8,
                    Children = { heading, new TextBlock { Text = hit?.Text, TextWrapping = TextWrapping.Wrap } }
                };
            })
        };
        results.Styles.Add(new Style(selector => selector.OfType<ListBoxItem>())
        {
            Setters = { new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch) }
        });
        ScrollViewer.SetHorizontalScrollBarVisibility(results, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        results.Bind(BackgroundProperty, new DynamicResourceExtension("ContentBrush"));
        var empty = new TextBlock
        {
            Text = "Введите слово или фразу из встречи.",
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(24),
            Classes = { "muted" },
            IsHitTestVisible = false
        };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Classes = { "muted" } };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Classes = { "validation-error" }, IsVisible = false };
        var search = new Button { Content = "Найти" };
        var open = new Button { Content = "Открыть реплику", Classes = { "primary" }, IsEnabled = false };
        var close = DialogShortcuts.CloseButton(this);
        AutomationProperties.SetAutomationId(query, "search-query");
        AutomationProperties.SetAutomationId(search, "search-run");
        AutomationProperties.SetAutomationId(results, "search-results");
        AutomationProperties.SetAutomationId(open, "search-open");
        AutomationProperties.SetAutomationId(close, "search-close");
        var searching = false;
        async Task Run()
        {
            if (searching)
                return;
            searching = true;
            try
            {
                search.IsEnabled = false;
                open.IsEnabled = false;
                error.Text = "";
                error.IsVisible = false;
                status.Text = "Поиск…";
                var text = query.Text ?? "";
                var page = await Task.Run(() => control.Actions.Search(HostIdentity.Local, text, 0, 100));
                results.ItemsSource = page.Items;
                empty.Text = "Ничего не найдено. Попробуйте другую фразу.";
                empty.IsVisible = page.Items.Count == 0;
                status.Text = $"Найдено реплик: {page.Items.Count}";
            }
            catch (Exception failure)
            {
                error.Text = failure.Message;
                error.IsVisible = true;
                status.Text = "";
            }
            finally
            {
                searching = false;
                search.IsEnabled = true;
                open.IsEnabled = results.SelectedItem is SearchHit;
            }
        }
        search.Click += async (_, _) => await Run();
        query.KeyDown += async (_, args) => { if (args.Key == Key.Enter) { args.Handled = true; await Run(); } };
        results.SelectionChanged += (_, _) => open.IsEnabled = !searching && results.SelectedItem is SearchHit;
        results.DoubleTapped += (_, _) => { if (!searching && results.SelectedItem is SearchHit hit) Close(hit); };
        results.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Enter && !searching && results.SelectedItem is SearchHit hit)
            {
                args.Handled = true;
                Close(hit);
            }
        };
        open.Click += (_, _) => { if (results.SelectedItem is SearchHit hit) Close(hit); };
        var body = new Grid { Margin = new Thickness(24), RowDefinitions = new("Auto,Auto,*,Auto"), RowSpacing = 20 };
        body.Children.Add(new StackPanel
        {
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Поиск по встречам", FontSize = 24, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = "Найдите фразу и откройте её в записи.", TextWrapping = TextWrapping.Wrap, Classes = { "muted" } }
            }
        });
        var searchRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 12 };
        searchRow.Children.Add(query);
        Grid.SetColumn(search, 1);
        searchRow.Children.Add(search);
        Grid.SetRow(searchRow, 1);
        body.Children.Add(searchRow);
        var resultsArea = new Grid { Children = { results, empty } };
        var resultsBorder = new Border { Child = resultsArea, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), ClipToBounds = true };
        resultsBorder.Bind(Border.BorderBrushProperty, new DynamicResourceExtension("BorderBrush"));
        Grid.SetRow(resultsBorder, 2);
        body.Children.Add(resultsBorder);
        var footer = new Grid { ColumnDefinitions = new("*,Auto,Auto"), ColumnSpacing = 12 };
        footer.Children.Add(new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { status, error } });
        Grid.SetColumn(close, 1);
        footer.Children.Add(close);
        Grid.SetColumn(open, 2);
        footer.Children.Add(open);
        Grid.SetRow(footer, 3);
        body.Children.Add(footer);
        Content = body;
        Opened += async (_, _) =>
        {
            query.Focus();
            if (!string.IsNullOrWhiteSpace(initialQuery))
                await Run();
        };
    }
}
