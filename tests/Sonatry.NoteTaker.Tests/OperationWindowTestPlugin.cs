using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Sonatry.Application;
using Sonatry.Configuration;

namespace Sonatry.NoteTaker.Tests;

public sealed class OperationWindowTestPlugin : IHostPlugin
{
    public PluginDefinition Definition { get; } = new("operation-window-test", "test", "Native module query for UI tests.", []);

    public void Register(IServiceCollection services, string instanceId, PluginInstance instance, PluginContext context)
    {
        foreach (var confirmed in new[] { false, true })
            services.AddSingleton<IOperationHandler>(new JsonOperation<OperationWindowTestInput, JsonElement>(
                confirmed ? "plugin.test.confirmed-modules" : "plugin.test.modules", "Native modules", "Query the actual embedded native Core module definitions.", "test", ["read"],
                (input, operation, token) =>
                {
                    token.ThrowIfCancellationRequested();
                    var modules = operation.Services.GetRequiredService<INativeEngineControl>().Invoke("engine.types");
                    return ValueTask.FromResult(JsonSerializer.SerializeToElement(new
                    {
                        input.SessionId,
                        input.SegmentId,
                        Modules = modules,
                        WorkerThreadId = Environment.CurrentManagedThreadId
                    }, OperationJson.Options));
                }, requiresConfirmation: confirmed));
    }
}
