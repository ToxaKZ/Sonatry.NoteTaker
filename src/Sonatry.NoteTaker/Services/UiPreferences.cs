namespace Sonatry.NoteTaker.Services;

public sealed record UiPreferences(int SchemaVersion = 1, ThemePreference Theme = ThemePreference.System);
