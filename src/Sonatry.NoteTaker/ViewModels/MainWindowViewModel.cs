using System.Collections.ObjectModel;
using Sonatry.Api;
using System.Text.Json;
using Sonatry.Presentation;
using Sonatry.NoteTaker.Services;

namespace Sonatry.NoteTaker.ViewModels;

public sealed class MainWindowViewModel : ObservableObject, IAsyncDisposable
{
    private readonly AppLaunchOptions options;
    private readonly CancellationTokenSource lifetime = new();
    private NoteTakerRuntime? runtime;
    private Task? polling;
    private readonly SemaphoreSlim commands = new(1, 1);
    private readonly Dictionary<Guid, MeetingNotesSnapshot> drafts = [];
    private bool updatingSessions;
    private string? panelFingerprint;
    private SessionItemViewModel? selectedSession;
    private TranscriptLineViewModel? selectedLine;
    private Guid? loadedSession;
    private long loadedSequence = -1;
    private int notesRevision;
    private bool isReady;
    private bool isBusy;
    private string status = "Запуск Sonatry…";
    private string error = "";
    private string notes = "";
    private string? profile;
    private bool isDetailsOpen;
    private int selectedWorkspaceTab;
    private string analysisSummary = "";
    private string analysisState = "";
    public ObservableCollection<SessionItemViewModel> Sessions { get; } = [];
    public ObservableCollection<TranscriptLineViewModel> Transcript { get; } = [];
    public ObservableCollection<PanelSnapshot> Panels { get; } = [];
    public ObservableCollection<string> Profiles { get; } = [];
    public NoteTakerRuntime Runtime => runtime ?? throw new InvalidOperationException("The host is not ready.");
    public MainWindowViewModel(AppLaunchOptions options) => this.options = options;
    public string ConfigurationPath => options.ConfigurationPath;
    public bool IsReady
    {
        get => isReady; private set => Set(ref isReady, value);
    }
    public bool IsBusy
    {
        get => isBusy; private set
        {
            if (Set(ref isBusy, value))
                Raise(nameof(CanEditNotes));
        }
    }
    public string Status
    {
        get => status; private set => Set(ref status, value);
    }
    public string Error
    {
        get => error; private set
        {
            Set(ref error, value);
            Raise(nameof(HasError));
        }
    }
    public bool HasError => !string.IsNullOrEmpty(Error);
    public string? SelectedProfile
    {
        get => profile; set => Set(ref profile, value);
    }
    public string Notes
    {
        get => notes; set
        {
            if (Set(ref notes, value) && loadedSession is { } id)
            {
                drafts[id] = new(value, notesRevision);
                Raise(nameof(HasUnsavedNotes));
                Raise(nameof(HasCurrentNotesDraft));
                Raise(nameof(NotesStatus));
            }
        }
    }
    public bool HasUnsavedNotes => drafts.Count > 0;
    public bool HasCurrentNotesDraft => SelectedSession is { } selected && drafts.ContainsKey(selected.Id);
    public string NotesStatus => HasCurrentNotesDraft ? "Есть несохранённые изменения" : "Изменения сохранены";
    public bool HasSessions => Sessions.Count > 0;
    public bool HasSelectedLine => SelectedLine is not null;
    public string SelectedLineCaption => SelectedLine is { } line ? $"{line.Time}  {line.DisplaySpeaker}" : "Выберите реплику для прослушивания";
    public bool IsDetailsOpen { get => isDetailsOpen; set => Set(ref isDetailsOpen, value); }
    public int SelectedWorkspaceTab { get => selectedWorkspaceTab; set => Set(ref selectedWorkspaceTab, value); }
    public string MeetingSubtitle => SelectedSession is { } selected
        ? $"{selected.Snapshot.CreatedAt.ToLocalTime():dd MMMM, HH:mm}   {UiText.Count(Transcript.Count, "реплика", "реплики", "реплик")}" : "";
    public string AnalysisSummary { get => analysisSummary; private set { Set(ref analysisSummary, value); Raise(nameof(HasAnalysis)); } }
    public string AnalysisState { get => analysisState; private set => Set(ref analysisState, value); }
    public bool HasAnalysis => !string.IsNullOrWhiteSpace(AnalysisSummary);
    public string SelectedFailure => SelectedSession?.Snapshot.Failure?.Message ?? "";
    public bool HasSelectedFailure => !string.IsNullOrWhiteSpace(SelectedFailure);
    public string SelectedTitle => SelectedSession?.Title ?? "Ваши встречи";
    public string SelectedState => SelectedSession?.State ?? "Готово к записи";
    public string Inspector => SelectedLine is { } line
        ? $"{line.Time} · {line.DisplaySpeaker}\n\n{line.Text}" : "Выберите реплику в расшифровке, чтобы посмотреть её источник и результаты обработки.";
    public bool CanEditNotes => !IsBusy && loadedSession == SelectedSession?.Id && SelectedSession is not null;
    public bool HasSession => SelectedSession is not null;
    public bool CanStop => SelectedSession?.Snapshot.State is SessionState.Starting or SessionState.Running or SessionState.Stopping;
    public SessionItemViewModel? SelectedSession
    {
        get => selectedSession;
        set
        {
            var changedId = selectedSession?.Id != value?.Id;
            if (!Set(ref selectedSession, value))
                return;
            if (changedId)
                ClearWorkspace();
            Raise(nameof(SelectedTitle));
            Raise(nameof(SelectedState));
            Raise(nameof(SelectedFailure));
            Raise(nameof(HasSelectedFailure));
            Raise(nameof(HasSession));
            Raise(nameof(CanStop));
            Raise(nameof(MeetingSubtitle));
            Raise(nameof(NotesStatus));
            Raise(nameof(HasCurrentNotesDraft));
            if (changedId && !updatingSessions)
                _ = RunAsync(LoadSelectedAsync);
        }
    }
    public TranscriptLineViewModel? SelectedLine
    {
        get => selectedLine;
        set
        {
            if (Set(ref selectedLine, value))
            {
                Raise(nameof(Inspector));
                Raise(nameof(HasSelectedLine));
                Raise(nameof(SelectedLineCaption));
            }
        }
    }

    public async Task InitializeAsync()
    {
        await RunAsync(async () =>
        {
            runtime = await NoteTakerRuntime.OpenAsync(options);
            await LoadConfigurationAsync();
            await RefreshAsync();
            IsReady = true;
            Status = "Готово";
            polling = PollAsync();
        });
    }
    public async Task ImportAsync(string path) => await RunAsync(async () =>
    {
        var session = await Runtime.ImportAsync(path, SelectedProfile);
        await RefreshAsync(session.Id);
        Status = "Распознавание начато";
    });
    public Task StartCaptureAsync(CreateCaptureCommand command) => RunAsync(async () =>
    {
        var session = await Runtime.StartCaptureAsync(command);
        await RefreshAsync(session.Id);
        Status = "Запись началась";
    });
    public Task<string> AudioExcerptAsync()
    {
        var selected = SelectedSession ?? throw new InvalidOperationException("Выберите встречу.");
        var line = SelectedLine ?? throw new InvalidOperationException("Выберите реплику для прослушивания.");
        return Runtime.AudioExcerptAsync(selected.Id, line.Segment);
    }
    public Task NavigateAsync(Guid sessionId, Guid segmentId) => RunAsync(async () =>
    {
        loadedSequence = -1;
        await RefreshAsync(sessionId);
        SelectedLine = Transcript.FirstOrDefault(line => line.Id == segmentId);
    });
    public Task RefreshSelectedAsync() => RunAsync(async () =>
    {
        loadedSequence = -1;
        await RefreshAsync();
        await RefreshNotesAsync(discardDraft: false);
    });
    public Task ReloadNotesAsync() => RunSelectedAsync(id =>
        SelectedSession?.Id == id ? RefreshNotesAsync(discardDraft: true) : Task.CompletedTask);
    public Task RefreshAnalysisAsync() => RunAsync(async () =>
    {
        if (SelectedSession is { } selected) await LoadAnalysisAsync(selected.Id);
    });

    private async Task LoadAnalysisAsync(Guid id)
    {
        var result = await Runtime.AnalysisAsync(id);
        if (SelectedSession?.Id != id) return;
        var content = result?.Artifact.Content.Deserialize<MeetingAnalysisContent>(ApiJson.Options);
        AnalysisSummary = content is null ? "" : string.Join("\n\n", new[]
        {
            content.Summary,
            content.Decisions.Count > 0 ? "Решения\n" + string.Join("\n", content.Decisions.Select(value => "• " + value.Text)) : "",
            content.OpenQuestions.Count > 0 ? "Открытые вопросы\n" + string.Join("\n", content.OpenQuestions.Select(value => "• " + value.Text)) : "",
            content.FollowUp
        }.Where(value => !string.IsNullOrWhiteSpace(value)));
        AnalysisState = result?.IsStale == true ? "После этих итогов расшифровка изменилась. Их можно подготовить заново." : "";
    }

    private async Task RefreshNotesAsync(bool discardDraft)
    {
        if (SelectedSession is not { } selected)
            return;
        var saved = await Runtime.NotesAsync(selected.Id);
        if (SelectedSession?.Id != selected.Id)
            return;
        if (!discardDraft && drafts.TryGetValue(selected.Id, out var draft))
        {
            if (saved.Revision != draft.Revision)
                Error = "Сохранённые заметки изменились. Ваш черновик сохранён в окне. Скопируйте его или загрузите сохранённую версию перед новой правкой.";
            return;
        }
        drafts.Remove(selected.Id);
        notes = saved.Text;
        notesRevision = saved.Revision;
        Raise(nameof(Notes));
        Raise(nameof(HasUnsavedNotes));
        Raise(nameof(HasCurrentNotesDraft));
        Raise(nameof(NotesStatus));
    }
    private Task RunSelectedAsync(Func<Guid, Task> action)
        => SelectedSession is { } selected ? RunAsync(() => action(selected.Id)) : Task.CompletedTask;

    public Task StopAsync() => RunSelectedAsync(async id =>
    {
        await Runtime.StopAsync(id);
        await RefreshAsync();
    });
    public Task CancelAsync() => RunSelectedAsync(async id =>
    {
        await Runtime.CancelAsync(id);
        await RefreshAsync();
    });
    public Task SaveNotesAsync() => RunSelectedAsync(async id =>
    {
        if (!drafts.TryGetValue(id, out var draft))
            return;
        await PersistNotesAsync(id, draft.Text, draft.Revision);
        Status = "Заметки сохранены";
    });
    public Task SaveAllDraftsAsync() => RunAsync(async () =>
    {
        foreach (var (id, draft) in drafts.ToArray())
            await PersistNotesAsync(id, draft.Text, draft.Revision);
        Status = "Заметки сохранены";
    });
    public void DiscardDrafts()
    {
        drafts.Clear();
        Raise(nameof(HasUnsavedNotes));
        Raise(nameof(HasCurrentNotesDraft));
        Raise(nameof(NotesStatus));
    }
    private async Task PersistNotesAsync(Guid id, string text, int expectedRevision)
    {
        var saved = await Runtime.SaveNotesAsync(id, text, expectedRevision);
        if (loadedSession == id)
            notesRevision = saved.Revision;
        if (drafts.TryGetValue(id, out var draft) && draft.Text != text)
            drafts[id] = draft with
            {
                Revision = saved.Revision
            };
        else
            drafts.Remove(id);
        Raise(nameof(HasUnsavedNotes));
        Raise(nameof(HasCurrentNotesDraft));
        Raise(nameof(NotesStatus));
    }
    public async Task LoadConfigurationAsync()
    {
        var active = await Runtime.CapabilitiesAsync();
        Profiles.Clear();
        foreach (var id in active.Profiles.Keys)
            Profiles.Add(id);
        SelectedProfile = active.ActiveProfile;
    }
    public async Task RunAsync(Func<Task> action)
    {
        await commands.WaitAsync();
        try
        {
            IsBusy = true;
            Error = "";
            await action();
        }
        catch (Exception failure) { Error = failure.Message; Status = "Действие не выполнено"; }
        finally { IsBusy = false; commands.Release(); }
    }
    private async Task RefreshAsync(Guid? selectId = null)
    {
        var selectedId = selectId ?? SelectedSession?.Id;
        var snapshots = await Runtime.SessionsAsync(selectedId);
        selectedId = selectId ?? SelectedSession?.Id;
        updatingSessions = true;
        try
        {
            var ids = snapshots.Select(snapshot => snapshot.Id).ToHashSet();
            foreach (var removed in Sessions.Where(item => !ids.Contains(item.Id)).ToArray())
                Sessions.Remove(removed);
            for (var index = 0; index < snapshots.Length; index++)
            {
                var snapshot = snapshots[index];
                var existing = Sessions.FirstOrDefault(item => item.Id == snapshot.Id);
                if (existing is null)
                    Sessions.Insert(index, new(snapshot));
                else
                {
                    existing.Update(snapshot);
                    var oldIndex = Sessions.IndexOf(existing);
                    if (oldIndex != index)
                        Sessions.Move(oldIndex, index);
                }
            }
            SelectedSession = Sessions.FirstOrDefault(session => session.Id == selectedId) ?? Sessions.FirstOrDefault();
            Raise(nameof(SelectedTitle));
            Raise(nameof(SelectedState));
            Raise(nameof(CanStop));
            Raise(nameof(HasSessions));
            Raise(nameof(MeetingSubtitle));
            Raise(nameof(HasSelectedFailure));
            Raise(nameof(SelectedFailure));
        }
        finally { updatingSessions = false; }
        await LoadSelectedAsync();
        Status = $"{UiText.Count(Sessions.Count, "встреча", "встречи", "встреч")} · {UiText.Count(Transcript.Count, "реплика", "реплики", "реплик")}";
    }
    private void ClearWorkspace()
    {
        loadedSession = null;
        loadedSequence = -1;
        panelFingerprint = null;
        Transcript.Clear();
        Panels.Clear();
        SelectedLine = null;
        notes = "";
        notesRevision = 0;
        AnalysisSummary = "";
        AnalysisState = "";
        Raise(nameof(Notes));
        Raise(nameof(CanEditNotes));
    }

    private async Task LoadSelectedAsync()
    {
        if (runtime is null || SelectedSession is not { } selected)
            return;
        var id = selected.Id;
        var document = await runtime.TranscriptAsync(id);
        if (SelectedSession?.Id != id)
            return;
        if (loadedSession != id || loadedSequence != document.Session.LastEventSequence || Transcript.Count != document.Segments.Count)
        {
            var chosen = loadedSession == id ? SelectedLine?.Id : null;
            var ids = document.Segments.Select(segment => segment.SegmentId).ToHashSet();
            foreach (var removed in Transcript.Where(line => !ids.Contains(line.Id)).ToArray())
                Transcript.Remove(removed);
            var existingLines = Transcript.ToDictionary(line => line.Id);
            for (var index = 0; index < document.Segments.Count; index++)
            {
                var segment = document.Segments[index];
                if (!existingLines.TryGetValue(segment.SegmentId, out var existing))
                    Transcript.Insert(index, new(segment));
                else
                {
                    existing.Update(segment);
                    if (!ReferenceEquals(Transcript[index], existing))
                        Transcript.Move(Transcript.IndexOf(existing), index);
                }
            }
            SelectedLine = Transcript.FirstOrDefault(line => line.Id == chosen);
            Raise(nameof(Inspector));
            loadedSequence = document.Session.LastEventSequence;
        }
        if (loadedSession != id)
        {
            var snapshot = drafts.TryGetValue(id, out var draft) ? draft : await runtime.NotesAsync(id);
            if (SelectedSession?.Id != id)
                return;
            notes = snapshot.Text;
            notesRevision = snapshot.Revision;
            loadedSession = id;
            Raise(nameof(Notes));
            Raise(nameof(CanEditNotes));
            Raise(nameof(NotesStatus));
            Raise(nameof(HasCurrentNotesDraft));
            await LoadAnalysisAsync(id);
            if (SelectedSession?.Id != id) return;
        }
        Raise(nameof(MeetingSubtitle));
        await RefreshPanelsAsync();
    }
    private IReadOnlyList<SourceReference> VisibleSources() => Transcript.TakeLast(100)
        .Select(line => new SourceReference(line.Id, line.Segment.Revision)).ToArray();
    private async Task RefreshPanelsAsync()
    {
        if (SelectedSession is not { } session || runtime is null)
            return;
        var id = session.Id;
        var snapshots = await runtime.PanelsAsync(id, VisibleSources(), SelectedLine is { } selected ? new(selected.Id, selected.Segment.Revision) : null);
        if (SelectedSession?.Id != id)
            return;
        var fingerprint = JsonSerializer.Serialize(snapshots, ApiJson.Options);
        if (fingerprint != panelFingerprint)
        {
            panelFingerprint = fingerprint;
            Panels.Clear();
            foreach (var panel in snapshots)
                Panels.Add(panel);
        }
        var annotations = snapshots.SelectMany(panel => panel.Content?.Annotations ?? []).GroupBy(value => value.Source)
            .ToDictionary(group => group.Key, group => string.Join("\n", group.Select(value => value.Text)));
        foreach (var line in Transcript)
            line.Annotation = annotations.GetValueOrDefault(new SourceReference(line.Id, line.Segment.Revision), "");
    }
    public Task InvokePanelAsync(PanelSnapshot panel, PanelAction action, IReadOnlyDictionary<string, string> input, bool confirmed)
    {
        var sessionId = SelectedSession?.Id;
        var sources = VisibleSources();
        SourceReference? source = SelectedLine is { } selected ? new(selected.Id, selected.Segment.Revision) : null;
        return RunAsync(async () =>
        {
            await Runtime.PanelActionAsync(panel, action, sessionId, input, confirmed, sources, source);
            if (SelectedSession?.Id == sessionId)
                await RefreshPanelsAsync();
        });
    }
    private async Task PollAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        try
        {
            while (await timer.WaitForNextTickAsync(lifetime.Token))
            {
                if (!await commands.WaitAsync(0, lifetime.Token))
                    continue;
                try
                {
                    await RefreshAsync();
                }
                catch (Exception failure) { Error = failure.Message; }
                finally { commands.Release(); }
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
    }
    public async ValueTask DisposeAsync()
    {
        await lifetime.CancelAsync();
        if (polling is not null)
            await polling;
        await commands.WaitAsync();
        try
        {
            if (runtime is not null)
                await runtime.DisposeAsync();
        }
        finally { commands.Release(); }
        lifetime.Dispose();
    }
}
