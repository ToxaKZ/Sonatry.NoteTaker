using Avalonia;
using Avalonia.Controls;
using Sonatry.Presentation;

namespace Sonatry.NoteTaker.Views;

public sealed class PanelActionWindow : Window
{
    public PanelActionWindow(PanelAction action)
    {
        DialogShortcuts.Attach(this);
        Title = action.Label;
        Width = 520;
        Height = 420;
        var inputs = new Dictionary<string, TextBox>();
        var body = new StackPanel { Margin = new Thickness(24), Spacing = 14 };
        body.Children.Add(new TextBlock { Text = action.Label, FontSize = 22, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        foreach (var parameter in action.Inputs ?? [])
        {
            var text = new TextBox { Text = parameter.Default };
            inputs[parameter.Id] = text;
            body.Children.Add(new TextBlock { Text = parameter.Label });
            body.Children.Add(text);
        }
        var confirmed = new CheckBox { Content = "Подтверждаю это действие", IsVisible = action.RequiresConfirmation };
        body.Children.Add(confirmed);
        var run = new Button { Content = "Выполнить", Classes = { "primary" } };
        run.Click += (_, _) =>
        {
            if (action.RequiresConfirmation && confirmed.IsChecked != true)
                return;
            Close(new PanelActionValues(inputs.ToDictionary(value => value.Key, value => value.Value.Text ?? ""), confirmed.IsChecked == true));
        };
        body.Children.Add(new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 12, Children = { run, DialogShortcuts.CloseButton(this, "Отмена") } });
        Content = new ScrollViewer { Content = body };
    }
}
