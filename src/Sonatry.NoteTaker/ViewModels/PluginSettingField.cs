using System;
using System.Globalization;
using System.Linq;
using Sonatry.Configuration;

namespace Sonatry.NoteTaker.ViewModels;

public sealed class PluginSettingField : ObservableObject
{
    private string value;
    private string? error;

    public PluginSettingField(PluginParameter parameter, string value)
    {
        Parameter = parameter ?? throw new ArgumentNullException(nameof(parameter));
        this.value = value ?? throw new ArgumentNullException(nameof(value));
        RefreshValidation();
    }

    public PluginParameter Parameter
    {
        get;
    }
    public string Label => string.IsNullOrWhiteSpace(Parameter.Description) ? Parameter.Key : Parameter.Description;
    public bool IsCredentialReference => Parameter.Kind is "credential" or "secret";

    public string HelpText
    {
        get
        {
            var range = Parameter.Minimum is not null || Parameter.Maximum is not null
                ? $"Диапазон: {Parameter.Minimum?.ToString(CultureInfo.InvariantCulture) ?? "…"} — {Parameter.Maximum?.ToString(CultureInfo.InvariantCulture) ?? "…"}."
                : "";
            var reference = IsCredentialReference
                ? "Только имя сохранённого ключа. Сам ключ вводится отдельно в настройках ключей."
                : "";
            return string.Join(" ", new[] { Parameter.Help, range, reference }.Where(text => !string.IsNullOrWhiteSpace(text)));
        }
    }

    public string Value
    {
        get => value;
        set
        {
            if (!Set(ref this.value, value ?? ""))
                return;
            Raise(nameof(BooleanValue));
            RefreshValidation();
        }
    }

    public bool? BooleanValue
    {
        get => bool.TryParse(value, out var enabled) ? enabled : null;
        set => Value = value == true ? "true" : "false";
    }

    public string? Error
    {
        get => error;
        private set
        {
            if (Set(ref error, value))
                Raise(nameof(HasError));
        }
    }

    public bool HasError => Error is not null;

    public void Validate()
    {
        try
        {
            PluginParameterValidator.Validate(Parameter, Value);
            Error = null;
        }
        catch (SonatryException exception)
        {
            Error = exception.Message;
            throw;
        }
    }

    private void RefreshValidation()
    {
        try
        {
            Validate();
        }
        catch (SonatryException) { }
    }
}
