using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using Sonatry.Api;
using Sonatry.Configuration;
using Sonatry.Net.Host;

namespace Sonatry.NoteTaker.ViewModels;

public sealed class ProfilesWindowViewModel : ObservableObject, IAsyncDisposable
{
    private readonly HostControlService control;
    private readonly CancellationTokenSource lifetime = new();
    private ConfigurationSnapshot? snapshot;
    private IReadOnlyList<ModuleDescriptor> modules = [];
    private string? selectedProfile;
    private string recognizerId = "";
    private string segmenterId = "";
    private string language = "auto";
    private string chunkSeconds = "30";
    private string audioQueueCapacity = "2";
    private string pipelineJson = "";
    private string message = "Загрузка профилей…";
    private bool useCustomPipeline;
    private bool isBusy;
    private bool hasPendingReload;
    private Task? pending;
    private Task? disposal;

    public ProfilesWindowViewModel(HostControlService control, string? selectedProfile = null)
    {
        this.control = control ?? throw new ArgumentNullException(nameof(control));
        this.selectedProfile = selectedProfile;
    }

    public ObservableCollection<string> Profiles { get; } = [];
    public ObservableCollection<string> Recognizers { get; } = [];
    public ObservableCollection<string> Segmenters { get; } = [];
    public ObservableCollection<ProfilePostprocessorOption> Postprocessors { get; } = [];
    public string? SelectedProfile
    {
        get => selectedProfile;
        set
        {
            if (Set(ref selectedProfile, value))
                LoadEditor();
        }
    }
    public string RecognizerId
    {
        get => recognizerId;
        set
        {
            if (Set(ref recognizerId, value ?? ""))
                Raise(nameof(GraphSummary));
        }
    }
    public string SegmenterId
    {
        get => segmenterId;
        set
        {
            if (Set(ref segmenterId, value ?? ""))
                Raise(nameof(GraphSummary));
        }
    }
    public string Language
    {
        get => language; set => Set(ref language, value ?? "");
    }
    public string ChunkSeconds
    {
        get => chunkSeconds;
        set
        {
            if (Set(ref chunkSeconds, value ?? ""))
            {
                Raise(nameof(ShortWindowHint));
                Raise(nameof(HasShortWindowHint));
            }
        }
    }
    public string ShortWindowHint => int.TryParse(ChunkSeconds, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds) && seconds is >= 1 and <= 5
        ? $"Короткое окно ({UiText.Count(seconds, "секунда", "секунды", "секунд")}) может разрезать фразу и ухудшить распознавание из-за потери контекста."
        : "";
    public bool HasShortWindowHint => ShortWindowHint.Length > 0;
    public string AudioQueueCapacity
    {
        get => audioQueueCapacity; set => Set(ref audioQueueCapacity, value ?? "");
    }
    public string PipelineJson
    {
        get => pipelineJson; set => Set(ref pipelineJson, value ?? "");
    }
    public bool UseCustomPipeline
    {
        get => useCustomPipeline;
        set
        {
            if (Set(ref useCustomPipeline, value))
                Raise(nameof(GraphSummary));
        }
    }
    public string GraphSummary => UseCustomPipeline ? "Используется граф на вкладке «Граф (JSON)»." : $"Источник → {SegmenterId} → {RecognizerId} → текст";
    public string ActiveProfileDescription => snapshot is null ? "" : "По умолчанию: " + snapshot.Configuration.ActiveProfile;
    public bool NoPostprocessors => Postprocessors.Count == 0;
    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (Set(ref isBusy, value))
            {
                Raise(nameof(CanEdit));
                Raise(nameof(CanApply));
            }
        }
    }
    public bool CanEdit => disposal is null && !IsBusy && snapshot is not null;
    public bool CanApply => CanEdit && HasPendingReload;
    public bool HasPendingReload
    {
        get => hasPendingReload;
        private set
        {
            if (Set(ref hasPendingReload, value))
                Raise(nameof(CanApply));
        }
    }
    public string Message
    {
        get => message; private set => Set(ref message, value);
    }

    public Task LoadAsync() => RunAsync(async () =>
    {
        var state = await Task.Run(() => (Configuration: control.Actions.Configuration(HostIdentity.Local),
            Modules: control.Actions.Capabilities(HostIdentity.Local).Modules), lifetime.Token);
        modules = state.Modules;
        LoadSnapshot(state.Configuration);
        Message = HasPendingReload ? "Есть сохранённые настройки, которые ещё не применены." : "Выберите профиль и настройте обработку.";
    });

    public Task ValidateAsync() => RunAsync(async () =>
    {
        var (configuration, profile) = BuildDraft();
        await Task.Run(() => ValidateDraftAsync(configuration, profile), lifetime.Token);
        Message = "Граф проверен на активных модулях. Аудио не запускалось.";
    });

    public Task SaveAsync() => RunAsync(async () =>
    {
        var (configuration, profile) = BuildDraft();
        var revision = snapshot!.Revision;
        var result = await Task.Run(async () =>
        {
            await ValidateDraftAsync(configuration, profile);
            return await control.Actions.PutConfiguration(HostIdentity.Local,
                new(configuration, Reload: !control.Busy())
                {
                    ExpectedRevision = revision
                });
        }, lifetime.Token);
        modules = await Task.Run(() => control.Actions.Capabilities(HostIdentity.Local).Modules, lifetime.Token);
        LoadSnapshot(result);
        Message = HasPendingReload
            ? "Сохранено. Примените настройки после завершения записи или фонового задания."
            : "Профиль сохранён и применён.";
    });

    public Task ApplyAsync() => RunAsync(async () =>
    {
        var result = await Task.Run(() => control.Actions.Reload(HostIdentity.Local), lifetime.Token);
        modules = await Task.Run(() => control.Actions.Capabilities(HostIdentity.Local).Modules, lifetime.Token);
        LoadSnapshot(result);
        Message = "Сохранённые настройки применены.";
    });

    public void InsertStandardGraph()
    {
        PipelineJson = JsonSerializer.Serialize(new PipelineDefinition(
            [new("source", "$source"), new("segmenter", "$segmenter"), new("asr", "$recognizer")],
            [new("source", "audio.frame", "segmenter", "audio.frame"), new("segmenter", "speech.segment", "asr", "speech.segment")],
            [new("asr", "transcript.segment")]), ConfigurationStore.JsonOptions);
        UseCustomPipeline = true;
    }

    private void LoadSnapshot(ConfigurationSnapshot state)
    {
        snapshot = state;
        var selected = SelectedProfile;
        Profiles.Clear();
        foreach (var id in state.Configuration.Profiles.Keys.Order(StringComparer.Ordinal))
            Profiles.Add(id);
        selectedProfile = selected is not null && state.Configuration.Profiles.ContainsKey(selected) ? selected : state.Configuration.ActiveProfile;
        Raise(nameof(SelectedProfile));
        Raise(nameof(ActiveProfileDescription));
        Raise(nameof(CanEdit));
        HasPendingReload = state.PendingReload;
        LoadEditor();
    }

    private void LoadEditor()
    {
        if (snapshot is null || SelectedProfile is null || !snapshot.Configuration.Profiles.TryGetValue(SelectedProfile, out var profile))
            return;
        SetOptions(Recognizers, ModuleKind.SpeechRecognizer, profile.RecognizerId);
        SetOptions(Segmenters, ModuleKind.SpeechSegmenter, profile.SegmenterId);
        RecognizerId = profile.RecognizerId;
        SegmenterId = profile.SegmenterId;
        Language = profile.Language;
        ChunkSeconds = profile.ChunkSeconds.ToString(CultureInfo.InvariantCulture);
        AudioQueueCapacity = profile.AudioQueueCapacity.ToString(CultureInfo.InvariantCulture);
        UseCustomPipeline = profile.Pipeline is not null;
        PipelineJson = profile.Pipeline is null ? "" : JsonSerializer.Serialize(profile.Pipeline, ConfigurationStore.JsonOptions);
        Postprocessors.Clear();
        var selected = (profile.Postprocessors ?? []).ToHashSet(StringComparer.Ordinal);
        foreach (var (id, instance) in snapshot.Configuration.Plugins.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            var definition = snapshot.PluginTypes.FirstOrDefault(type => type.Type == instance.Type);
            var available = instance.Enabled && definition?.ProvidesCapability("segment-postprocessor") == true;
            if (available || selected.Contains(id))
                Postprocessors.Add(new(id, definition?.Description ?? id, available, selected.Contains(id)));
        }
        foreach (var missing in selected.Except(Postprocessors.Select(option => option.Id)))
            Postprocessors.Add(new(missing, missing, false, true));
        Raise(nameof(NoPostprocessors));
    }

    private void SetOptions(ObservableCollection<string> options, ModuleKind kind, string selected)
    {
        options.Clear();
        foreach (var id in modules.Where(module => module.Kind == kind).Select(module => module.Id).Append(selected).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            options.Add(id);
    }

    private (HostConfiguration Configuration, SessionProfile Profile) BuildDraft()
    {
        if (snapshot is null || SelectedProfile is null)
            throw new InvalidOperationException("Выберите профиль.");
        var configuration = ConfigurationStore.Snapshot(snapshot.Configuration);
        var graph = UseCustomPipeline
            ? JsonSerializer.Deserialize<PipelineDefinition>(PipelineJson, ConfigurationStore.JsonOptions) ?? throw new ArgumentException("Укажите граф в формате JSON.")
            : null;
        var profile = configuration.Profiles[SelectedProfile] with
        {
            RecognizerId = RecognizerId,
            SegmenterId = SegmenterId,
            Language = Language,
            ChunkSeconds = Integer(ChunkSeconds, "Максимум речевого окна"),
            AudioQueueCapacity = Integer(AudioQueueCapacity, "Размер очереди"),
            Postprocessors = Postprocessors.Where(option => option.IsSelected).Select(option => option.Id).ToArray(),
            Pipeline = graph
        };
        configuration.Profiles[SelectedProfile] = profile;
        return (configuration, profile);
    }

    private async Task ValidateDraftAsync(HostConfiguration configuration, SessionProfile profile)
    {
        control.Settings.ReadCatalog().Validate(configuration);
        await control.UseAsync(async runtime =>
        {
            var source = runtime.Host.Modules.FirstOrDefault(module => module.Kind == ModuleKind.AudioSource && module.Id == runtime.Configuration.FileSourceId)
                ?? runtime.Host.Modules.FirstOrDefault(module => module.Kind == ModuleKind.AudioSource)
                ?? throw new SonatryException("module_unavailable", "Для проверки нужен включённый модуль источника аудио.");
            await runtime.Host.ValidateSessionAsync(new("Проверка профиля", [new("validation", source.Id, "")], profile));
            return true;
        });
    }

    private Task RunAsync(Func<Task> operation)
    {
        if (disposal is not null || IsBusy)
            return pending ?? Task.CompletedTask;
        IsBusy = true;
        pending = RunCoreAsync(operation);
        return pending;
    }
    private async Task RunCoreAsync(Func<Task> operation)
    {
        try
        {
            await operation();
        }
        catch (OperationCanceledException) { Message = "Операция отменена."; }
        catch (SonatryException error) when (error.Code == "module_unavailable")
        {
            Message = "Модуль недоступен в работающем движке. Включите и примените его в настройках модулей. " + error.Message;
        }
        catch (SonatryException error) { Message = error.Code + ": " + error.Message; }
        catch (Exception error) { Message = error.Message; }
        finally { IsBusy = false; }
    }
    private static int Integer(string value, string label) => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result)
        ? result : throw new ArgumentException(label + ": введите целое число.");

    public ValueTask DisposeAsync()
    {
        disposal ??= DisposeCoreAsync();
        return new(disposal);
    }
    private async Task DisposeCoreAsync()
    {
        try
        {
            await lifetime.CancelAsync();
            if (pending is not null)
                await pending;
        }
        finally { lifetime.Dispose(); }
    }
}
