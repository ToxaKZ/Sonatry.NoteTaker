namespace Sonatry.NoteTaker.ViewModels;

public sealed class SessionItemViewModel(SessionSnapshot snapshot) : ObservableObject
{
    private SessionSnapshot snapshot = snapshot;
    public Guid Id => snapshot.Id;
    public string Title => snapshot.Title;
    public string State => snapshot.State switch
    {
        SessionState.Created => "Создана",
        SessionState.Starting => "Запуск",
        SessionState.Running => "Запись",
        SessionState.Stopping => "Завершение",
        SessionState.Completed => "Завершена",
        SessionState.Canceled => "Отменена",
        SessionState.Failed => "Ошибка",
        _ => snapshot.State.ToString()
    };
    public string Subtitle => $"{snapshot.CreatedAt.ToLocalTime():dd MMM, HH:mm} · {UiText.Count(snapshot.SegmentCount, "реплика", "реплики", "реплик")}";
    public SessionSnapshot Snapshot => snapshot;
    public void Update(SessionSnapshot value)
    {
        snapshot = value;
        Raise(nameof(Title));
        Raise(nameof(State));
        Raise(nameof(Subtitle));
        Raise(nameof(Snapshot));
    }
}
