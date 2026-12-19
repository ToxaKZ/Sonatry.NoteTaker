using System.Diagnostics;
using System.Text;

namespace Sonatry.NoteTaker.Services;

public sealed class SystemAudioPlayer : IDisposable
{
    private readonly object gate = new();
    private Process? process;
    private string? ownedClip;
    private bool disposed;
    public void Play(string path, bool deleteAfterPlayback = false)
    {
        lock (gate)
        {
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                Stop();
                Start(path, deleteAfterPlayback);
            }
            catch
            {
                if (deleteAfterPlayback)
                    File.Delete(path);
                throw;
            }
        }
    }
    private void Start(string path, bool deleteAfterPlayback)
    {
        ProcessStartInfo command;
        if (OperatingSystem.IsMacOS())
            command = new("/usr/bin/afplay")
            {
                ArgumentList = { path }
            };
        else if (OperatingSystem.IsWindows())
        {
            var script = "$p=New-Object System.Media.SoundPlayer; $p.SoundLocation='" + path.Replace("'", "''", StringComparison.Ordinal) + "'; $p.PlaySync()";
            command = new("powershell.exe")
            {
                ArgumentList = { "-NoProfile", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) }
            };
        }
        else
        {
            var player = new[] { "pw-play", "paplay", "aplay" }.FirstOrDefault(name =>
                (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Any(directory => File.Exists(Path.Combine(directory, name))))
                ?? throw new SonatryException("playback_unavailable", "Для воспроизведения нужен pw-play, paplay или aplay.");
            command = new(player)
            {
                ArgumentList = { path }
            };
        }
        command.UseShellExecute = false;
        command.CreateNoWindow = true;
        var next = new Process { StartInfo = command, EnableRaisingEvents = true };
        var clip = deleteAfterPlayback ? path : null;
        next.Exited += (_, _) =>
        {
            lock (gate)
            {
                if (ReferenceEquals(process, next))
                {
                    process = null;
                    ownedClip = null;
                }
                try
                {
                    if (clip is not null)
                        File.Delete(clip);
                }
                catch (IOException) { /* The runtime also removes its playback directory on shutdown. */ }
                catch (UnauthorizedAccessException) { /* The runtime reports cleanup failures on shutdown. */ }
                finally { next.Dispose(); }
            }
        };
        process = next;
        ownedClip = clip;
        try
        {
            if (!next.Start())
                throw new SonatryException("playback_unavailable", "Не удалось запустить воспроизведение.");
        }
        catch
        {
            process = null;
            ownedClip = null;
            next.Dispose();
            throw;
        }
    }
    public void Stop()
    {
        lock (gate)
        {
            var current = process;
            var clip = ownedClip;
            process = null;
            ownedClip = null;
            if (current is null)
                return;
            try
            {
                if (!current.HasExited)
                {
                    current.Kill(entireProcessTree: true);
                    current.WaitForExit();
                }
            }
            finally
            {
                try
                {
                    if (clip is not null)
                        File.Delete(clip);
                }
                finally { current.Dispose(); }
            }
        }
    }
    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            Stop();
        }
    }
}
