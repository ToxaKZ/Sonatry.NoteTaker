using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Sonatry.Api;
using Sonatry.Net.Host;

namespace Sonatry.NoteTaker.Views;

public sealed class AnalysisWindow : Window
{
    private readonly HostControlService control;
    private readonly Guid sessionId;
    private readonly TextBox goals = new() { PlaceholderText = "Цели встречи, по одной на строку", AcceptsReturn = true, MinHeight = 80 };
    private readonly TextBlock summary = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly TextBlock message = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly CheckBox consent = new() { Content = "Подтверждаю отправку текста настроенному LLM-провайдеру и возможные расходы" };
    private readonly CancellationTokenSource lifetime = new();
    public AnalysisWindow(HostControlService control, Guid sessionId)
    {
        DialogShortcuts.Attach(this);
        this.control = control;
        this.sessionId = sessionId;
        Title = "Итоги встречи";
        Width = 820;
        Height = 720;
        var run = new Button { Content = "Запустить анализ", Classes = { "primary" } };
        run.Click += async (_, _) =>
        {
            if (consent.IsChecked != true)
            {
                message.Text = "Подтвердите этот запуск анализа.";
                return;
            }
            try
            {
                run.IsEnabled = false;
                consent.IsChecked = false;
                var input = (goals.Text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var job = await Task.Run(() => control.Actions.StartAnalysis(HostIdentity.Local, new(sessionId, Guid.NewGuid().ToString(), input)));
                while (!lifetime.IsCancellationRequested)
                {
                    job = await Task.Run(() => control.Actions.Job(HostIdentity.Local, job.Id));
                    message.Text = $"Анализ: {job.Status}";
                    if (job.Status is "completed")
                    {
                        await LoadAsync();
                        break;
                    }
                    if (job.Status is "failed" or "canceled")
                    {
                        message.Text = job.Error?.Message ?? job.Status;
                        break;
                    }
                    await Task.Delay(300, lifetime.Token);
                }
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (Exception error) { message.Text = error.Message; }
            finally { run.IsEnabled = true; }
        };
        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(24),
                Spacing = 18,
                Children ={
            new TextBlock{Text="Итоговый анализ",FontSize=24},summary,goals,consent,run,message,DialogShortcuts.CloseButton(this)}
            }
        };
        Opened += async (_, _) => await LoadAsync();
        Closed += (_, _) => lifetime.Cancel();
    }
    private async Task LoadAsync()
    {
        try
        {
            var result = await Task.Run(() => control.Actions.Analysis(HostIdentity.Local, sessionId));
            var content = result.Artifact.Content.Deserialize<MeetingAnalysisContent>(ApiJson.Options)
                ?? throw new SonatryException("invalid_analysis", "Результат анализа недоступен.");
            summary.Text = string.Join("\n\n", new[]{content.Summary,
                "Решения\n"+string.Join("\n",content.Decisions.Select(value=>"• "+value.Text)),
                "Открытые вопросы\n"+string.Join("\n",content.OpenQuestions.Select(value=>"• "+value.Text)),
                "Продолжение\n"+content.FollowUp});
            message.Text = result.IsStale ? "Текст встречи изменился после этого анализа." : "Анализ соответствует текущему тексту.";
        }
        catch (SonatryException error) when (error.Code == "not_found") { summary.Text = "Итогов пока нет."; }
        catch (Exception error) { message.Text = error.Message; }
    }
}
