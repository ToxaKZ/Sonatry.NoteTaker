using Avalonia;
using Avalonia.Controls;
using Sonatry.Net.Host;

namespace Sonatry.NoteTaker.Views;

public sealed class CredentialWindow : Window
{
    public CredentialWindow(HostControlService control, string? initialName = null)
    {
        DialogShortcuts.Attach(this);
        Title = "Сохранить ключ";
        Width = 480;
        Height = 340;
        CanResize = false;
        var name = new TextBox { Text = initialName, PlaceholderText = "Имя ключа, например openai-meeting" };
        var value = new TextBox { PlaceholderText = "Значение ключа", PasswordChar = '●' };
        var result = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var save = new Button { Content = "Сохранить", Classes = { "primary" } };
        save.Click += async (_, _) =>
        {
            try
            {
                save.IsEnabled = false;
                var keyName = name.Text ?? "";
                var secret = value.Text ?? "";
                await Task.Run(() => control.Actions.SetCredential(HostIdentity.Local, keyName, secret));
                value.Text = "";
                Close(keyName);
            }
            catch (Exception error) { result.Text = error.Message; }
            finally { save.IsEnabled = true; }
        };
        Content = new StackPanel
        {
            Margin = new Thickness(24),
            Spacing = 16,
            Children = { new TextBlock { Text = "Ключ провайдера", FontSize = 21 },
                new TextBlock { Text = "В настройках модуля сохраняется ссылка на этот ключ.", TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                name, value, result, new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 12, Children = { save, DialogShortcuts.CloseButton(this, "Отмена") } } }
        };
        Closed += (_, _) => value.Text = "";
    }
}
