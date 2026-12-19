using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Sonatry.NoteTaker.ViewModels;
using Sonatry.NoteTaker.Views;
using Sonatry.NoteTaker.Services;
using Avalonia.Controls.Templates;
using Sonatry.Presentation;
using Avalonia.Input;

namespace Sonatry.NoteTaker;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel viewModel;
    private bool closed;
    private bool closing;
    private readonly SystemAudioPlayer player = new();
    public MainWindow() : this(new(Services.AppLaunchOptions.Parse([]))) { }
    public MainWindow(MainWindowViewModel viewModel)
    {
        this.viewModel = viewModel;
        if (Avalonia.Application.Current is App app) app.EnsureThemes(viewModel.ConfigurationPath);
        InitializeComponent();
        DataContext = viewModel;
        ModulePanels.ItemTemplate = new FuncDataTemplate<PanelSnapshot>((panel, _) => panel is null ? new TextBlock() : new ModulePanelView(panel, async action =>
        {
            PanelActionValues? input = new(new Dictionary<string, string>(), false);
            if (action.RequiresConfirmation || action.Inputs?.Count > 0)
                input = await new PanelActionWindow(action).ShowDialog<PanelActionValues?>(this);
            if (input is not null)
                await viewModel.InvokePanelAsync(panel, action, input.Inputs, input.Confirmed);
        }));
        Opened += async (_, _) => await viewModel.InitializeAsync();
        AddHandler(KeyDownEvent, async (_, args) =>
        {
            if (!viewModel.IsReady || (args.KeyModifiers & (KeyModifiers.Meta | KeyModifiers.Control)) == 0) return;
            if (args.Key == Key.K) { args.Handled = true; SearchClick(this, new()); }
            else if (args.Key == Key.O) { args.Handled = true; ImportClick(this, new()); }
            else if (args.Key == Key.N) { args.Handled = true; RecordClick(this, new()); }
            else if (args.Key == Key.S && viewModel.SelectedWorkspaceTab == 1) { args.Handled = true; await viewModel.SaveNotesAsync(); }
        }, RoutingStrategies.Tunnel);
        Closing += async (_, args) =>
        {
            if (closed)
                return;
            args.Cancel = true;
            if (closing)
                return;
            closing = true;
            if (viewModel.HasUnsavedNotes)
            {
                var choice = await new UnsavedNotesWindow().ShowDialog<UnsavedNotesChoice>(this);
                if (choice == UnsavedNotesChoice.Save)
                    await viewModel.SaveAllDraftsAsync();
                else if (choice == UnsavedNotesChoice.Discard)
                    viewModel.DiscardDrafts();
                if (choice == UnsavedNotesChoice.Cancel || viewModel.HasUnsavedNotes)
                {
                    closing = false;
                    return;
                }
            }
            try
            {
                try
                {
                    player.Dispose();
                }
                finally { await viewModel.DisposeAsync(); }
            }
            catch (Exception error) { await viewModel.RunAsync(() => Task.FromException(error)); }
            finally { closed = true; Close(); }
        };
    }
    private async void ImportClick(object? sender, RoutedEventArgs args)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new()
        {
            Title = "Открыть аудиозапись",
            AllowMultiple = false,
            FileTypeFilter = [new("WAV audio") { Patterns = ["*.wav"] }]
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is { } path)
            await viewModel.ImportAsync(path);
    }
    private async void StopClick(object? sender, RoutedEventArgs args) => await viewModel.StopAsync();
    private async void CancelClick(object? sender, RoutedEventArgs args) => await viewModel.CancelAsync();
    private async void SaveNotesClick(object? sender, RoutedEventArgs args) => await viewModel.SaveNotesAsync();
    private async void ReloadNotesClick(object? sender, RoutedEventArgs args)
    {
        if (viewModel.HasUnsavedNotes)
        {
            var choice = await new UnsavedNotesWindow().ShowDialog<UnsavedNotesChoice>(this);
            if (choice == UnsavedNotesChoice.Cancel)
                return;
            if (choice == UnsavedNotesChoice.Save)
            {
                await viewModel.SaveAllDraftsAsync();
                if (viewModel.HasUnsavedNotes)
                    return;
            }
        }
        await viewModel.ReloadNotesAsync();
    }
    private async void RecordClick(object? sender, RoutedEventArgs args)
    {
        var command = await new CaptureWindow(viewModel.Runtime.Control, viewModel.Profiles.ToArray(), viewModel.SelectedProfile).ShowDialog<Sonatry.Api.CreateCaptureCommand?>(this);
        if (command is not null)
            await viewModel.StartCaptureAsync(command);
    }
    private async void SettingsClick(object? sender, RoutedEventArgs args)
    {
        await new SettingsWindow(viewModel.Runtime.Control).ShowDialog(this);
        await viewModel.RunAsync(viewModel.LoadConfigurationAsync);
    }
    private async void ProfilesClick(object? sender, RoutedEventArgs args)
    {
        await new ProfilesWindow(viewModel.Runtime.Control, viewModel.SelectedProfile).ShowDialog(this);
        await viewModel.RunAsync(viewModel.LoadConfigurationAsync);
    }
    private async void SearchClick(object? sender, RoutedEventArgs args)
    {
        var hit = await new SearchWindow(viewModel.Runtime.Control).ShowDialog<SearchHit?>(this);
        if (hit is not null)
        {
            WorkspaceTabs.SelectedIndex = 0;
            await viewModel.NavigateAsync(hit.SessionId, hit.SegmentId);
        }
    }
    private async void AnalysisClick(object? sender, RoutedEventArgs args)
    {
        if (viewModel.SelectedSession is { } session)
        {
            await new AnalysisWindow(viewModel.Runtime.Control, session.Id).ShowDialog(this);
            await viewModel.RefreshAnalysisAsync();
        }
    }
    private async void TasksClick(object? sender, RoutedEventArgs args)
    {
        if (viewModel.SelectedSession is { } session)
            await new TaskProposalsWindow(viewModel.Runtime.Control, session.Id,
            async segmentId =>
            {
                WorkspaceTabs.SelectedIndex = 0;
                await viewModel.NavigateAsync(session.Id, segmentId);
            }).ShowDialog(this);
    }
    private async void ExportClick(object? sender, RoutedEventArgs args)
    {
        if (viewModel.SelectedSession is not { } session)
            return;
        var file = await StorageProvider.SaveFilePickerAsync(new()
        {
            Title = "Экспорт транскрипта",
            SuggestedFileName = "transcript.md",
            FileTypeChoices = [new("Markdown") { Patterns = ["*.md"] }, new("JSON") { Patterns = ["*.json"] }, new("SubRip") { Patterns = ["*.srt"] }, new("WebVTT") { Patterns = ["*.vtt"] }]
        });
        if (file?.TryGetLocalPath() is not { } path)
            return;
        await viewModel.RunAsync(async () =>
        {
            var document = await viewModel.Runtime.TranscriptAsync(session.Id);
            var format = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
            if (format == "json")
                await Sonatry.Application.TranscriptExport.WriteJsonAsync(document, path);
            else
                await Sonatry.Application.TranscriptExport.WriteTextAsync(document, format, path);
        });
    }
    private async void PlayClick(object? sender, RoutedEventArgs args)
        => await viewModel.RunAsync(async () => player.Play(await viewModel.AudioExcerptAsync(), deleteAfterPlayback: true));
    private async void OperationsClick(object? sender, RoutedEventArgs args)
    {
        player.Stop();
        await new OperationWindow(viewModel.Runtime.Control, viewModel.SelectedSession?.Id, viewModel.SelectedLine?.Id).ShowDialog(this);
        await viewModel.RunAsync(viewModel.LoadConfigurationAsync);
        await viewModel.RefreshSelectedAsync();
    }
}
