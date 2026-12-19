using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Sonatry.Net.Host;
using Sonatry.NoteTaker.Views;
using Xunit;

namespace Sonatry.NoteTaker.Tests;

public sealed class TaskProposalsWindowTests
{
    [AvaloniaFact]
    public Task AcceptButtonCommitsTheExactProposalRevisionAndSources()
        => ReviewAsync("Принять", "confirmed");

    [AvaloniaFact]
    public Task RejectButtonCommitsTheExactProposalRevisionAndSources()
        => ReviewAsync("Отклонить", "rejected");

    private static async Task ReviewAsync(string buttonText, string expectedStatus)
    {
        await using var fixture = new TaskProposalsFixture();
        var window = new TaskProposalsWindow(fixture.Control, fixture.SessionId, _ => Task.CompletedTask);
        window.Show();
        try
        {
            Button? button = null;
            await UntilAsync(() =>
            {
                button = window.GetLogicalDescendants().OfType<Button>().FirstOrDefault(candidate => Equals(candidate.Content, buttonText));
                return button is not null;
            });
            button!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Obligation? reviewed = null;
            await UntilAsync(() =>
            {
                reviewed = fixture.Control.Actions.TaskProposals(HostIdentity.Local, fixture.SessionId, 0, 100).Single();
                return reviewed.Status == expectedStatus;
            });
            Assert.Equal(fixture.Proposal.Id, reviewed!.Id);
            Assert.Equal(fixture.Proposal.Revision + 1, reviewed.Revision);
            Assert.True(reviewed.UserEdited);
            Assert.Equal(new SourceReference(fixture.Source.SegmentId, fixture.Source.Revision), Assert.Single(reviewed.Sources));
        }
        finally { window.Close(); }
    }

    private static async Task UntilAsync(Func<bool> ready)
    {
        var elapsed = Stopwatch.StartNew();
        while (!ready())
        {
            if (elapsed.Elapsed > TimeSpan.FromSeconds(10))
                throw new TimeoutException("The task review button did not commit its decision.");
            await Task.Delay(20);
        }
    }
}
