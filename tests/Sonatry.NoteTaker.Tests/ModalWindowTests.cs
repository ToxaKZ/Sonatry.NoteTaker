using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Sonatry.NoteTaker.Views;
using Xunit;

namespace Sonatry.NoteTaker.Tests;

public sealed class ModalWindowTests
{
    [AvaloniaTheory]
    [InlineData("profiles", "button")]
    [InlineData("profiles", "escape")]
    [InlineData("profiles", "command-w")]
    [InlineData("profiles", "control-w")]
    [InlineData("operation", "button")]
    [InlineData("operation", "escape")]
    [InlineData("operation", "command-w")]
    [InlineData("operation", "control-w")]
    public async Task CloseButtonAndShortcutsReleaseTheDialogWithoutClosingTheHost(string kind, string action)
    {
        await using var fixture = new ProfilesWindowFixture();
        Window window = kind == "profiles" ? new ProfilesWindow(fixture.Control) : new OperationWindow(fixture.Control);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        window.Show();
        try
        {
            window.GetLogicalDescendants().OfType<TextBox>().FirstOrDefault(input => input.IsEffectivelyVisible)?.Focus();
            switch (action)
            {
                case "button":
                    var id = kind == "profiles" ? "profiles-close" : "operation-close";
                    var button = Assert.Single(window.GetLogicalDescendants().OfType<Button>().Distinct(), input => AutomationProperties.GetAutomationId(input) == id);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    break;
                case "escape":
                    window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                    break;
                case "command-w":
                    window.KeyPressQwerty(PhysicalKey.W, RawInputModifiers.Meta);
                    break;
                case "control-w":
                    window.KeyPressQwerty(PhysicalKey.W, RawInputModifiers.Control);
                    break;
            }
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(window.IsVisible);
            Assert.NotEmpty(fixture.Control.Operations.List(["read", "control", "configure"]));
        }
        finally { if (window.IsVisible) { window.Close(); await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)); } }
    }
}
