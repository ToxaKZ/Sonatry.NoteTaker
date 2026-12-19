using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Sonatry.NoteTaker.Views;

public static class DialogShortcuts
{
    public static Button CloseButton(Window window, string label = "Закрыть")
    {
        var button = new Button { Content = label };
        button.Click += (_, _) => window.Close();
        return button;
    }

    public static void Attach(Window window)
    {
        window.AddHandler(InputElement.KeyDownEvent, (_, args) =>
        {
            if (args.Key == Key.Escape || args.Key == Key.W &&
                (args.KeyModifiers.HasFlag(KeyModifiers.Meta) || args.KeyModifiers.HasFlag(KeyModifiers.Control)))
            {
                window.Close();
                args.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
    }
}
