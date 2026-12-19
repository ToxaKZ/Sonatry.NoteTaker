using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Sonatry.Presentation;

namespace Sonatry.NoteTaker.Views;

public sealed class ModulePanelView : UserControl
{
    public ModulePanelView(PanelSnapshot snapshot, Func<PanelAction, Task>? invoke = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(new TextBlock { Text = snapshot.Definition.Title, TextWrapping = TextWrapping.Wrap, Classes = { "setting-label" } });
        if (snapshot.Error is { } error)
            body.Children.Add(new TextBlock { Text = error, TextWrapping = TextWrapping.Wrap, Classes = { "validation-error" } });
        foreach (var block in snapshot.Content?.Blocks ?? [])
            body.Children.Add(RenderBlock(block));
        if (snapshot.Content?.Actions is { Count: > 0 } actions)
        {
            var buttons = new WrapPanel { Orientation = Avalonia.Layout.Orientation.Horizontal };
            var failure = new TextBlock { IsVisible = false, TextWrapping = TextWrapping.Wrap, Classes = { "validation-error" } };
            foreach (var action in actions)
            {
                var button = new Button { Content = action.Label, IsEnabled = invoke is not null, Margin = new Thickness(0, 0, 8, 8) };
                AutomationProperties.SetAutomationId(button, "panel-action:" + action.Id);
                button.Click += async (_, _) =>
                {
                    if (invoke is null)
                        return;
                    buttons.IsEnabled = false;
                    failure.IsVisible = false;
                    try
                    {
                        await invoke(action);
                    }
                    catch (Exception exception) { failure.Text = exception.Message; failure.IsVisible = true; }
                    finally { buttons.IsEnabled = true; }
                };
                buttons.Children.Add(button);
            }
            body.Children.Add(buttons);
            body.Children.Add(failure);
        }
        Content = body;
    }

    private static Control RenderBlock(PanelBlock block)
    {
        var content = new StackPanel { Spacing = 6 };
        if (!string.IsNullOrEmpty(block.Text))
            content.Children.Add(new TextBlock { Text = block.Text, TextWrapping = TextWrapping.Wrap });
        if (block.Kind == "table")
            content.Children.Add(RenderTable(block));
        foreach (var series in block.Series ?? [])
        {
            content.Children.Add(new TextBlock { Text = series.Label, TextWrapping = TextWrapping.Wrap, Classes = { "muted" } });
            var chart = new ChartControl(block, series);
            AutomationProperties.SetName(chart, series.Label);
            AutomationProperties.SetHelpText(chart, chart.RangeLabel);
            content.Children.Add(chart);
            content.Children.Add(new TextBlock { Text = chart.RangeLabel, TextWrapping = TextWrapping.Wrap, FontSize = 11, Classes = { "muted" } });
        }
        return content;
    }

    private static Control RenderTable(PanelBlock block)
    {
        var rows = block.Rows ?? [];
        var columns = Math.Max(block.Columns?.Count ?? 0, rows.Select(row => row.Count).DefaultIfEmpty(0).Max());
        var table = new Grid { ColumnSpacing = 12, RowSpacing = 6 };
        for (var index = 0; index < columns; index++)
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var rowIndex = 0;
        void AddRow(IReadOnlyList<string> cells, bool header)
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (var column = 0; column < cells.Count; column++)
            {
                var value = new TextBlock { Text = cells[column], TextWrapping = TextWrapping.Wrap, MaxWidth = 280 };
                if (header)
                    value.Classes.Add("setting-label");
                Grid.SetColumn(value, column);
                Grid.SetRow(value, rowIndex);
                table.Children.Add(value);
            }
            rowIndex++;
        }
        if (block.Columns is { Count: > 0 } headers)
            AddRow(headers, header: true);
        foreach (var row in rows)
            AddRow(row, header: false);
        return new ScrollViewer { Content = table, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }
}
