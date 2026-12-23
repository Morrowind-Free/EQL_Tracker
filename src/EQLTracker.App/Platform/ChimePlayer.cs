using System.Media;

namespace EQLTracker.App.Platform;

public static class ChimePlayer
{
    private const long CooldownMs = 300;
    private static int _playing;
    private static long _lastPlayTicks;

    public static void Play()
    {
        long now = Environment.TickCount64;
        if (now - Volatile.Read(ref _lastPlayTicks) < CooldownMs)
            return;
        if (Interlocked.Exchange(ref _playing, 1) != 0)
            return;
        Volatile.Write(ref _lastPlayTicks, now);

        Task.Run(() =>
        {
            try
            {
                Console.Beep(1180, 140);
            }
            catch
            {
                try { SystemSounds.Asterisk.Play(); } catch { }
            }
            finally
            {
                Volatile.Write(ref _playing, 0);
            }
        });
    }
}
