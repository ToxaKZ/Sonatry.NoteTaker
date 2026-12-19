namespace Sonatry.NoteTaker.ViewModels;

public sealed class ProfilePostprocessorOption(string id, string title, bool available, bool selected) : ObservableObject
{
    private bool isSelected = selected;
    public string Id { get; } = id;
    public string Title { get; } = available ? title + " · " + id : id + " · недоступен в настройках модулей";
    public bool Available { get; } = available;
    public bool IsSelected
    {
        get => isSelected; set => Set(ref isSelected, value);
    }
}
