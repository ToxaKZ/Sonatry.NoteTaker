using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sonatry.Application;
using Sonatry.Net.Host;

namespace Sonatry.NoteTaker.ViewModels;

public sealed class OperationWindowViewModel : ObservableObject, IAsyncDisposable
{
    private static readonly JsonSerializerOptions DisplayJson = new(OperationJson.Options) { WriteIndented = true };
    private readonly HostControlService control;
    private readonly Guid? sessionId;
    private readonly Guid? segmentId;
    private readonly IReadOnlyList<OperationDefinition> catalog;
    private readonly CancellationTokenSource lifetime = new();
    private OperationDefinition? selectedOperation;
    private string search = "";
    private string input = "{}";
    private string output = "";
    private bool confirmed;
    private bool isBusy;
    private Task? pending;
    private Task? disposal;

    public OperationWindowViewModel(HostControlService control, Guid? sessionId = null, Guid? segmentId = null)
    {
        this.control = control ?? throw new ArgumentNullException(nameof(control));
        this.sessionId = sessionId;
        this.segmentId = segmentId;
        catalog = control.Operations.List(HostIdentity.Local.Permissions);
        Filter();
    }

    public ObservableCollection<OperationDefinition> Operations { get; } = [];
    public string Search
    {
        get => search;
        set
        {
            if (Set(ref search, value ?? ""))
                Filter();
        }
    }
    public OperationDefinition? SelectedOperation
    {
        get => selectedOperation;
        set
        {
            if (!Set(ref selectedOperation, value))
                return;
            Input = Prefill(value);
            Confirmed = false;
            Output = "";
            Raise(nameof(Title));
            Raise(nameof(Description));
            Raise(nameof(InputSchema));
            Raise(nameof(RequiresConfirmation));
            Raise(nameof(ConfirmationLabel));
            Raise(nameof(CanEditInput));
            Raise(nameof(CanInvoke));
            Raise(nameof(SensitiveNotice));
        }
    }
    public string Title => SelectedOperation is { } operation ? operation.Title + " · " + operation.Id : "Выберите операцию";
    public string Description => SelectedOperation?.Description ?? "Общий каталог возможностей движка и подключённых модулей.";
    public string InputSchema => SelectedOperation is { } operation ? JsonSerializer.Serialize(operation.InputSchema, DisplayJson) : "{}";
    public string SensitiveNotice => SelectedOperation?.SensitiveInput == true
        ? "Для ввода ключа используйте раздел ключей в настройках. JSON-форма хранит только обычные параметры."
        : "";
    public bool RequiresConfirmation => SelectedOperation?.RequiresConfirmation == true;
    public string ConfirmationLabel => SelectedOperation is { } operation
        ? "Подтверждаю: " + operation.Title + " (" + operation.Id + ") с указанным вводом"
        : "Подтвердить операцию";
    public bool CanEditInput => !IsBusy && SelectedOperation is { SensitiveInput: false };
    public bool CanSelectOperation => !IsBusy;
    public bool CanInvoke => disposal is null && CanEditInput && (!RequiresConfirmation || Confirmed);
    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (!Set(ref isBusy, value))
                return;
            Raise(nameof(CanEditInput));
            Raise(nameof(CanInvoke));
            Raise(nameof(CanSelectOperation));
        }
    }
    public string Input
    {
        get => input;
        set
        {
            if (!Set(ref input, value ?? ""))
                return;
            Confirmed = false;
        }
    }
    public string Output
    {
        get => output; private set => Set(ref output, value);
    }
    public bool Confirmed
    {
        get => confirmed;
        set
        {
            if (Set(ref confirmed, value))
                Raise(nameof(CanInvoke));
        }
    }

    public Task InvokeAsync()
    {
        if (disposal is not null)
            return Task.CompletedTask;
        if (IsBusy)
            return pending ?? Task.CompletedTask;
        var operation = SelectedOperation;
        if (operation is null)
        {
            Output = "Выберите операцию.";
            return Task.CompletedTask;
        }
        if (operation.SensitiveInput)
        {
            Output = SensitiveNotice;
            return Task.CompletedTask;
        }
        var json = Input;
        var confirmation = Confirmed;
        Confirmed = false;
        IsBusy = true;
        Output = "Выполнение…";
        pending = InvokeCoreAsync(operation, json, confirmation);
        return pending;
    }

    private async Task InvokeCoreAsync(OperationDefinition operation, string json, bool confirmation)
    {
        try
        {
            var result = await Task.Run(async () =>
            {
                using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = OperationJson.Options.MaxDepth });
                var response = await control.Operations.InvokeAsync(operation.Id, new(document.RootElement.Clone(), confirmation),
                    HostIdentity.Local.Permissions, "notetaker", lifetime.Token);
                return JsonSerializer.Serialize(response, DisplayJson);
            }, lifetime.Token);
            Output = result;
        }
        catch (OperationCanceledException) { Output = "Операция отменена."; }
        catch (SonatryException exception) { Output = exception.Code + ": " + exception.Message; }
        catch (Exception exception) { Output = exception.Message; }
        finally { IsBusy = false; }
    }

    private void Filter()
    {
        var selectedId = SelectedOperation?.Id;
        var query = Search.Trim();
        Operations.Clear();
        foreach (var operation in catalog.Where(operation => query.Length == 0 ||
            operation.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            operation.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            operation.Category.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            operation.Description.Contains(query, StringComparison.OrdinalIgnoreCase)))
            Operations.Add(operation);
        SelectedOperation = Operations.FirstOrDefault(operation => operation.Id == selectedId) ?? Operations.FirstOrDefault();
    }

    private string Prefill(OperationDefinition? operation)
    {
        var values = new JsonObject();
        if (operation is null || operation.SensitiveInput || operation.InputSchema.ValueKind != JsonValueKind.Object ||
            !operation.InputSchema.TryGetProperty("properties", out var properties) || properties.ValueKind != JsonValueKind.Object)
            return "{}";
        foreach (var property in properties.EnumerateObject())
        {
            if (property.Name == "sessionId" && sessionId is { } session)
                values[property.Name] = session;
            else if (property.Name == "segmentId" && segmentId is { } segment)
                values[property.Name] = segment;
            else if (property.Value.ValueKind == JsonValueKind.Object && property.Value.TryGetProperty("default", out var defaultValue))
                values[property.Name] = JsonNode.Parse(defaultValue.GetRawText());
        }
        return values.ToJsonString(DisplayJson);
    }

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
