using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Sonatry.NoteTaker.Views;

public sealed class UnsavedNotesWindow : Window
{
    public UnsavedNotesWindow()
    {
        Title = "Несохранённые заметки";
        Width = 560;
        Height = 250;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        DialogShortcuts.Attach(this);
        var save = new Button { Content = "Сохранить все", Classes = { "primary" } };
        var discard = new Button { Content = "Не сохранять" };
        var cancel = new Button { Content = "Отмена" };
        save.Click += (_, _) => Close(UnsavedNotesChoice.Save);
        discard.Click += (_, _) => Close(UnsavedNotesChoice.Discard);
        cancel.Click += (_, _) => Close(UnsavedNotesChoice.Cancel);
        Content = new StackPanel
        {
            Margin = new Thickness(24),
            Spacing = 24,
            Children =
            {
                new TextBlock { Text = "Сохранить правки заметок?", FontSize = 22 },
                new TextBlock { Text = "В одной или нескольких встречах остались несохранённые правки.", TextWrapping = TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { save, discard, cancel } }
            }
        };
    }
}
