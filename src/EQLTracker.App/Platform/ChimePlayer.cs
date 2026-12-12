using System.Media;

namespace EQLTracker.App.Platform;

public static class ChimePlayer
{
    public static void Play()
    {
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
        });
    }
}
