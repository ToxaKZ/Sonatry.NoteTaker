using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Sonatry.NoteTaker.Services;
using Sonatry.NoteTaker.ViewModels;

namespace Sonatry.NoteTaker;

public partial class App : Avalonia.Application
{
    public ThemeService? Themes { get; private set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public ThemeService EnsureThemes(string configurationPath)
    {
        var path = Path.GetFullPath(configurationPath);
        if (Themes is null || Themes.ConfigurationPath != path)
            Themes = new(this, path);
        return Themes;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var options = AppLaunchOptions.Parse(desktop.Args ?? []);
            EnsureThemes(options.ConfigurationPath);
            desktop.MainWindow = new MainWindow(new MainWindowViewModel(options));
        }
        base.OnFrameworkInitializationCompleted();
    }
}
