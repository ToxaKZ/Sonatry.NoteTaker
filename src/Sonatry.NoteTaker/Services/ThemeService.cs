using Avalonia.Styling;
using Avalonia.Threading;

namespace Sonatry.NoteTaker.Services;

public sealed class ThemeService
{
    private readonly Avalonia.Application application;
    private readonly UiPreferencesStore preferences;
    public string ConfigurationPath { get; }
    public string PreferencesPath => preferences.Path;
    public ThemePreference Preference { get; private set; }
    public event EventHandler? PreferenceChanged;

    public ThemeService(Avalonia.Application application, string configurationPath)
    {
        Dispatcher.UIThread.VerifyAccess();
        this.application = application ?? throw new ArgumentNullException(nameof(application));
        ConfigurationPath = Path.GetFullPath(configurationPath);
        preferences = new(Path.Combine(Path.GetDirectoryName(ConfigurationPath)!, "notetaker.ui.json"));
        Preference = preferences.Read().Theme;
        Apply();
    }

    public void SetPreference(ThemePreference preference)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (!Enum.IsDefined(preference))
            throw new ArgumentOutOfRangeException(nameof(preference));
        preferences.Write(new(Theme: preference));
        var changed = Preference != preference;
        Preference = preference;
        Apply();
        if (changed)
            PreferenceChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Apply() => application.RequestedThemeVariant = Preference switch
    {
        ThemePreference.Light => ThemeVariant.Light,
        ThemePreference.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default
    };
}
