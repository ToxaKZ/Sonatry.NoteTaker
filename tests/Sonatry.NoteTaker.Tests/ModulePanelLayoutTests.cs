using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Sonatry.NoteTaker.ViewModels;
using Sonatry.NoteTaker.Views;
using Sonatry.Presentation;
using Xunit;

namespace Sonatry.NoteTaker.Tests;

public sealed class ModulePanelLayoutTests
{
    [AvaloniaFact]
    public async Task ActualInspectorWrapsModuleCaptionsAndMeasuresTheWholeChartWithinItsViewport()
    {
        var fixture = new NoteTakerE2EFixture();
        var model = new MainWindowViewModel(fixture.Options);
        var window = new MainWindow(model);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        window.Show();
        try
        {
            var elapsed = Stopwatch.StartNew();
            while (!model.IsReady || model.IsBusy)
            {
                Assert.False(model.HasError, model.Error);
                Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(10), model.Status);
                await Task.Delay(20);
            }
            model.Runtime.Control.Use(runtime =>
            {
                runtime.Services.GetRequiredService<IMeetingArchive>().SaveSession(new(Guid.NewGuid(), "Synthetic module layout",
                    SessionState.Completed, new(), [], DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 0, 0, null));
                return true;
            });
            await model.RefreshSelectedAsync();
            model.IsDetailsOpen = true;
            model.Panels.Clear();
            model.Panels.Add(new(new("layout-meter", "Уровень аудиосигнала"), new([
                new("text", "file: RMS -25.4 dBFS, peak -13.0 dBFS"),
                new("line", "file: RMS / audio time (s)", Series: [new("RMS dBFS", [new(0, -25.4), new(10.9, -40)])], Minimum: -80, Maximum: 0),
                new("histogram", "file: распределение амплитуды, окно 110 фреймов", Series: [new("Samples / absolute amplitude", [new(0.03125, 120000), new(0.96875, 0)])])
            ])));
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var panels = window.FindControl<ItemsControl>("ModulePanels")!;
            var scroll = Assert.Single(panels.GetLogicalAncestors().OfType<ScrollViewer>());
            var viewport = scroll.Viewport.Width;
            Assert.InRange(viewport, 260, 270);
            var view = Assert.Single(panels.GetLogicalDescendants().OfType<ModulePanelView>().Distinct());
            var contentWidth = viewport - 12;
            Assert.True(view.Bounds.Width <= contentWidth + 0.1, $"Panel width {view.Bounds.Width} exceeds usable viewport {contentWidth}.");
            foreach (var chart in view.GetLogicalDescendants().OfType<ChartControl>().Distinct())
            {
                Assert.InRange(chart.Bounds.Width, viewport - 24, contentWidth + 0.1);
                var position = chart.TranslatePoint(new Point(0, 0), scroll)!.Value;
                Assert.InRange(position.X, 0, viewport);
                Assert.True(position.X + chart.Bounds.Width <= contentWidth + 0.1);
            }
            foreach (var caption in view.GetLogicalDescendants().OfType<TextBlock>().Distinct())
            {
                Assert.True(caption.Bounds.Width <= contentWidth + 0.1, $"Caption '{caption.Text}' is {caption.Bounds.Width} wide; usable viewport {contentWidth}.");
                Assert.True(caption.TextLayout.Width <= contentWidth + 0.1, $"Caption text '{caption.Text}' exceeds its visible layout width.");
            }
        }
        finally
        {
            window.Close();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }
}
