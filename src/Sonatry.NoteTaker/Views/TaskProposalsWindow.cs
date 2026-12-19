using Avalonia;
using Avalonia.Controls;
using Sonatry.Api;
using Sonatry.Net.Host;

namespace Sonatry.NoteTaker.Views;

public sealed class TaskProposalsWindow : Window
{
    private readonly HostControlService control;
    private readonly Guid sessionId;
    private readonly Func<Guid, Task> showSource;
    private readonly StackPanel rows = new() { Spacing = 20 };
    private readonly TextBlock message = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    public TaskProposalsWindow(HostControlService control, Guid sessionId, Func<Guid, Task> showSource)
    {
        DialogShortcuts.Attach(this);
        this.control = control;
        this.sessionId = sessionId;
        this.showSource = showSource;
        Title = "Предложения задач";
        Width = 820;
        Height = 680;
        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(24),
                Spacing = 16,
                Children ={
            new TextBlock{Text="Задачи из итогов встречи",FontSize=24},message,rows,DialogShortcuts.CloseButton(this)}
            }
        };
        Opened += async (_, _) => await LoadAsync();
    }
    private async Task LoadAsync()
    {
        try
        {
            var proposals = await Task.Run(() => control.Actions.TaskProposals(HostIdentity.Local, sessionId, 0, 100));
            rows.Children.Clear();
            message.Text = proposals.Count == 0 ? "Предложений пока нет. Они появятся после итогового анализа." : "Проверьте исходные реплики перед принятием задачи.";
            foreach (var proposal in proposals)
            {
                var body = new StackPanel { Spacing = 10 };
                body.Children.Add(new TextBlock { Text = proposal.Text, TextWrapping = Avalonia.Media.TextWrapping.Wrap, FontSize = 17 });
                body.Children.Add(new TextBlock { Text = $"{proposal.Status} · r{proposal.Revision} · {proposal.Owner ?? "Ответственный не указан"}", Classes = { "muted" } });
                var links = new WrapPanel();
                foreach (var source in proposal.Sources)
                {
                    var link = new Button { Content = $"Исходная реплика · r{source.Revision}", Margin = new Thickness(0, 0, 8, 0) };
                    link.Click += async (_, _) =>
                    {
                        try
                        {
                            var excerpt = await Task.Run(() => control.Actions.Excerpt(HostIdentity.Local, sessionId, source.SegmentId, 0, 8000));
                            await new TranscriptSourceWindow(excerpt.Segment, source.Revision, () => showSource(source.SegmentId)).ShowDialog(this);
                        }
                        catch (Exception error) { message.Text = error.Message; }
                    };
                    links.Children.Add(link);
                }
                body.Children.Add(links);
                var accept = new Button { Content = "Принять", Classes = { "primary" } };
                var reject = new Button { Content = "Отклонить" };
                async Task Review(string decision)
                {
                    try
                    {
                        await Task.Run(() => control.Actions.ReviewTaskProposal(HostIdentity.Local, sessionId, proposal.Id, new(proposal.Revision, decision)));
                        await LoadAsync();
                    }
                    catch (Exception error) { message.Text = error.Message; }
                }
                accept.Click += async (_, _) => await Review("accepted");
                reject.Click += async (_, _) => await Review("rejected");
                body.Children.Add(new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 10, Children = { accept, reject } });
                rows.Children.Add(new Border { Padding = new Thickness(16), BorderBrush = Avalonia.Media.Brushes.DimGray, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = body });
            }
        }
        catch (Exception error) { message.Text = error.Message; }
    }
}
