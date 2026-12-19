using System.Text;
using Sonatry.NoteTaker.Services;
using Xunit;

namespace Sonatry.NoteTaker.Tests;

public sealed class SystemAudioPlayerTests
{
    [Fact]
    public async Task OwnedSilentClipsAreDeletedOnCompletionStopAndLatePlay()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "This integration check uses macOS afplay.");
        var directory = Path.Combine(Path.GetTempPath(), "sonatry-playback-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            using var player = new SystemAudioPlayer();
            var completed = WriteSilence(directory, "completed.wav", 0.05);
            player.Play(completed, deleteAfterPlayback: true);
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (File.Exists(completed) && DateTime.UtcNow < deadline)
                await Task.Delay(20, TestContext.Current.CancellationToken);
            Assert.False(File.Exists(completed));

            var stopped = WriteSilence(directory, "stopped.wav", 30);
            player.Play(stopped, deleteAfterPlayback: true);
            player.Stop();
            Assert.False(File.Exists(stopped));

            var borrowed = WriteSilence(directory, "borrowed.wav", 30);
            player.Play(borrowed);
            player.Stop();
            Assert.True(File.Exists(borrowed));

            player.Dispose();
            var late = WriteSilence(directory, "late.wav", 0.05);
            Assert.Throws<ObjectDisposedException>(() => player.Play(late, deleteAfterPlayback: true));
            Assert.False(File.Exists(late));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static string WriteSilence(string directory, string name, double seconds)
    {
        const int rate = 16000;
        var bytes = new byte[(int)(rate * seconds) * 2];
        var path = Path.Combine(directory, name);
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + bytes.Length);
        writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(rate);
        writer.Write(rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(bytes.Length);
        writer.Write(bytes);
        return path;
    }
}
