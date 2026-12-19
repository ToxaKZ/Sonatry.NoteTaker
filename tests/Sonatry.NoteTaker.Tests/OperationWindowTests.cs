using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Sonatry.NoteTaker.ViewModels;
using Sonatry.NoteTaker.Views;
using Xunit;

namespace Sonatry.NoteTaker.Tests;

public sealed class OperationWindowTests
{
    [AvaloniaFact]
    public async Task CatalogInvokesActualEmbeddedModuleQueryOnWorkerAndPrefillsOnlyDeclaredFields()
    {
        await using var fixture = new OperationWindowFixture();
        var sessionId = Guid.NewGuid();
        var segmentId = Guid.NewGuid();
        var window = new OperationWindow(fixture.Control, sessionId, segmentId);
        var model = Assert.IsType<OperationWindowViewModel>(window.DataContext);
        window.Show();
        try
        {
            model.Search = "plugin.test.modules";
            Assert.Single(model.Operations);
            Assert.Equal("plugin.test.modules", model.SelectedOperation?.Id);
            using (var input = JsonDocument.Parse(model.Input))
            {
                Assert.Equal(sessionId, input.RootElement.GetProperty("sessionId").GetGuid());
                Assert.Equal(segmentId, input.RootElement.GetProperty("segmentId").GetGuid());
                Assert.Equal(2, input.RootElement.EnumerateObject().Count());
            }
            var uiThread = Environment.CurrentManagedThreadId;
            await model.InvokeAsync();
            using (var result = JsonDocument.Parse(model.Output))
            {
                Assert.Equal(sessionId, result.RootElement.GetProperty("sessionId").GetGuid());
                Assert.NotEqual(uiThread, result.RootElement.GetProperty("workerThreadId").GetInt32());
                Assert.Contains(result.RootElement.GetProperty("modules").EnumerateArray(), module => module.GetProperty("id").GetString() == "wav");
            }
            model.Search = "host.capabilities";
            Assert.Equal("{}", model.Input);
        }
        finally { await model.DisposeAsync(); window.Close(); }
    }

    [AvaloniaFact]
    public async Task JsonValidationAndSpecificActionConfirmationUseCommonCatalog()
    {
        await using var fixture = new OperationWindowFixture();
        var window = new OperationWindow(fixture.Control, Guid.NewGuid(), Guid.NewGuid());
        var model = Assert.IsType<OperationWindowViewModel>(window.DataContext);
        window.Show();
        try
        {
            model.Search = "plugin.test.confirmed-modules";
            Dispatcher.UIThread.RunJobs();
            Assert.False(Input<Button>(window, "operation-invoke").IsEnabled);
            await model.InvokeAsync();
            Assert.StartsWith("confirmation_required:", model.Output);

            model.Confirmed = true;
            model.Input = "{";
            Assert.False(model.Confirmed);
            model.Confirmed = true;
            await model.InvokeAsync();
            Assert.NotEqual("Выполнение…", model.Output);
            Assert.False(model.IsBusy);
            Assert.False(model.Confirmed);

            model.Input = "{\"sessionId\":123,\"segmentId\":false}";
            model.Confirmed = true;
            await model.InvokeAsync();
            Assert.Contains("could not be converted", model.Output, StringComparison.OrdinalIgnoreCase);

            model.Input = JsonSerializer.Serialize(new
            {
                sessionId = Guid.NewGuid(),
                segmentId = Guid.NewGuid()
            });
            Input<CheckBox>(window, "operation-confirmation").IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(model.CanInvoke);
            await model.InvokeAsync();
            using var result = JsonDocument.Parse(model.Output);
            Assert.NotEmpty(result.RootElement.GetProperty("modules").EnumerateArray());
            Assert.False(model.Confirmed);
        }
        finally { await model.DisposeAsync(); window.Close(); }
    }

    [AvaloniaFact]
    public async Task SensitiveCredentialOperationRequiresTrustedFormAndWritesNothing()
    {
        await using var fixture = new OperationWindowFixture();
        var window = new OperationWindow(fixture.Control);
        var model = Assert.IsType<OperationWindowViewModel>(window.DataContext);
        window.Show();
        try
        {
            model.Search = "credentials.set";
            Dispatcher.UIThread.RunJobs();
            Assert.False(model.CanEditInput);
            Assert.False(Input<TextBox>(window, "operation-input").IsEnabled);
            Assert.False(Input<Button>(window, "operation-invoke").IsEnabled);
            await model.InvokeAsync();
            Assert.Equal(model.SensitiveNotice, model.Output);
            Assert.False(Directory.Exists(fixture.CredentialsDirectory));
        }
        finally { await model.DisposeAsync(); window.Close(); }
    }

    private static T Input<T>(Control root, string key) where T : Control
        => Assert.Single(root.GetLogicalDescendants().OfType<T>(), control => AutomationProperties.GetAutomationId(control) == key);
}
