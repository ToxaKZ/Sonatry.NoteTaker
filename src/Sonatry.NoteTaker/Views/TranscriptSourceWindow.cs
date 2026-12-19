using Avalonia;
using Avalonia.Controls;

namespace Sonatry.NoteTaker.Views;

public sealed class TranscriptSourceWindow : Window
{
    public TranscriptSourceWindow(TranscriptSegment segment, int expectedRevision, Func<Task> navigate)
    {
        DialogShortcuts.Attach(this);
        Title = "Исходная реплика";
        Width = 740;
        Height = 480;
        var open = new Button { Content = "Выбрать в транскрипте" };
        open.Click += async (_, _) => { await navigate(); Close(); };
        var header = $"{segment.Start:hh\\:mm\\:ss} · {segment.TrackId} · r{segment.Revision}";
        var warning = segment.Revision == expectedRevision ? "Версия соответствует ссылке." : $"Ссылка указывает на r{expectedRevision}; текущая реплика изменена. Пересмотрите предложение после обновления итогов.";
        var body = new Grid { Margin = new Thickness(24), RowDefinitions = new("Auto,Auto,*,Auto"), RowSpacing = 16 };
        body.Children.Add(new TextBlock { Text = header, FontSize = 20 });
        var status = new TextBlock { Text = warning, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        Grid.SetRow(status, 1);
        body.Children.Add(status);
        var content = new TextBox { Text = segment.Text, IsReadOnly = true, AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        Grid.SetRow(content, 2);
        body.Children.Add(content);
        var footer = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 12, Children = { open, DialogShortcuts.CloseButton(this) } };
        Grid.SetRow(footer, 3);
        body.Children.Add(footer);
        Content = body;
    }
}
