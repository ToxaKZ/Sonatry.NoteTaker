using Microsoft.Extensions.DependencyInjection;
using Sonatry.Configuration;
using Sonatry.Net.Host;
using Sonatry.Notes;
using Sonatry.Storage.Sqlite;

namespace Sonatry.NoteTaker.Tests;

public sealed class TaskProposalsFixture : IAsyncDisposable
{
    private readonly string directory;
    public HostControlService Control
    {
        get;
    }
    public Guid SessionId { get; } = Guid.NewGuid();
    public TranscriptSegment Source
    {
        get;
    }
    public Obligation Proposal
    {
        get;
    }

    public TaskProposalsFixture()
    {
        var parent = Environment.GetEnvironmentVariable("SONATRY_TEST_STATE_DIRECTORY") ?? Path.GetTempPath();
        directory = Path.Combine(parent, "task-proposals-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "config.json");
            var configuration = new HostConfiguration(1,
                new()
                {
                    ["sqlite"] = new("sqlite", true, new()
                    {
                        ["databasePath"] = Path.Combine(directory, "archive.db")
                    })
                },
                new()
                {
                    ["local"] = new()
                }, ScopeId: "task-ui");
            var catalog = new PluginCatalog([new SqlitePlugin()]);
            var settings = new ConfigurationService(path, catalog);
            settings.Initialize(configuration);
            HostRuntime Create(HostConfiguration config) => HostRuntime.Create(config, path, catalog,
                (services, selected) => services.AddSonatryNotes(selected));
            Control = new(Create(configuration), settings, Create);
            Source = new(Guid.NewGuid(), SessionId, "audio", TimeSpan.Zero, TimeSpan.FromSeconds(2),
                "Synthetic source: review the documentation.", "en");
            Proposal = new(Guid.NewGuid(), SessionId, configuration.ScopeId, "Review the documentation", "Review the documentation",
                [new(Source.SegmentId, Source.Revision)], null, null);
            Control.Use(runtime =>
            {
                var archive = runtime.Services.GetRequiredService<IMeetingArchive>();
                archive.SaveSession(new(SessionId, "Synthetic task review", SessionState.Completed, new(),
                    [new("audio", "wav", "synthetic.wav")], DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 0, 1, null));
                archive.SaveSegment(Source);
                runtime.Services.GetRequiredKeyedService<INotesStore>("sqlite").SaveObligation(Proposal);
                return true;
            });
        }
        catch { Directory.Delete(directory, recursive: true); throw; }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await Control.DisposeAsync();
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
