using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Sonatry.NoteTaker.Views;
using Sonatry.Presentation;
using Xunit;

namespace Sonatry.NoteTaker.Tests;

public sealed class ModulePanelViewTests
{
    [AvaloniaFact]
    public void SchemaContentShowsActualRowsSeriesErrorsAndDelegatesTheExactAction()
    {
        var action = new PanelAction("inspect", "Inspect source", RequiresConfirmation: true);
        var snapshot = new PanelSnapshot(new("external.stats", "External statistics"), new([
            new("text", "Provided module text"),
            new("table", "Measurements", ["Track", "Count"], [["public", "7"]]),
            new("time-series", "Signal", Series: [new("RMS dBFS", [new(0, -80), new(1, -20)])], Minimum: -80, Maximum: 0),
            new("histogram", "Amplitude bins", Series: [new("Samples", [new(0.25, 5), new(0.75, 9)])])
        ], [action]), "Partial module result");
        PanelAction? invoked = null;
        var view = new ModulePanelView(snapshot, value => { invoked = value; return Task.CompletedTask; });
        var window = new Window { Content = view, Width = 640, Height = 800 };
        window.Show();
        try
        {
            var text = view.GetLogicalDescendants().OfType<TextBlock>().Select(label => label.Text).ToArray();
            Assert.Contains("Provided module text", text);
            Assert.Contains("Track", text);
            Assert.Contains("public", text);
            Assert.Contains("7", text);
            Assert.Contains("RMS dBFS", text);
            Assert.Contains("Samples", text);
            Assert.Contains("Partial module result", text);
            Assert.Equal(2, view.GetLogicalDescendants().OfType<ChartControl>().Distinct().Count());
            var button = Assert.Single(view.GetLogicalDescendants().OfType<Button>());
            Assert.Null(invoked);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var invokedAction = Assert.IsType<PanelAction>(invoked);
            Assert.Same(action, invokedAction);
            Assert.True(invokedAction.RequiresConfirmation);

            var readOnly = new ModulePanelView(snapshot);
            Assert.False(Assert.Single(readOnly.GetLogicalDescendants().OfType<Button>()).IsEnabled);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void NativeLineAndHistogramPaintRealPixelsUsingApplicationBrushes()
    {
        var line = new PanelBlock("line", "Measured signal", Minimum: -80, Maximum: 0);
        var empty = Render(new ChartControl(line, new("RMS", [])), "empty");
        var signal = Render(new ChartControl(line, new("RMS", [new(0, -80), new(1, -10), new(2, -40)])), "line");
        var histogram = Render(new ChartControl(new("histogram", "Amplitude"), new("Samples", [new(0.25, 2), new(0.75, 7)])), "histogram");
        Assert.False(empty.AsSpan().SequenceEqual(signal));
        Assert.False(empty.AsSpan().SequenceEqual(histogram));
        Assert.False(signal.AsSpan().SequenceEqual(histogram));
    }

    private static byte[] Render(ChartControl chart, string name)
    {
        var window = new Window { Content = chart, Width = 500, Height = 220 };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(chart.SeriesBrush);
            Assert.NotNull(chart.AxisBrush);
            chart.Measure(new Size(500, 180));
            chart.Arrange(new Rect(0, 0, 500, 180));
            using var bitmap = new RenderTargetBitmap(new PixelSize(500, 180), new Vector(96, 96));
            bitmap.Render(chart);
            using var stream = new MemoryStream();
            bitmap.Save(stream, PngBitmapEncoderOptions.Default);
            var png = stream.ToArray();
            var directory = Environment.GetEnvironmentVariable("SONATRY_TEST_E2E_DIRECTORY");
            if (directory is not null)
            {
                directory = Path.Combine(directory, "charts");
                Directory.CreateDirectory(directory);
                File.WriteAllBytes(Path.Combine(directory, name + ".png"), png);
            }
            return png;
        }
        finally { window.Close(); }
    }
}
