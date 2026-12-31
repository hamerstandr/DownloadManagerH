using System;
using System.Media;

namespace DownloadManagerH.Models;

public static class CompletionFeedback
{
    public static void Play(int tone)
    {
        try
        {
            var sound = tone switch
            {
                1 => SystemSounds.Beep,
                2 => SystemSounds.Exclamation,
                _ => SystemSounds.Asterisk
            };
            sound.Play();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            System.Diagnostics.Trace.TraceWarning("Windows sound unavailable: {0}", e.GetType().Name);
        }
    }

    public static void Notify(DownloadItem item, Action<int> play, Action<DownloadItem> show)
    {
        if (item.Status != DownloadStatus.Completed) return;
        if (Settings.PlayFinishSound) play(Settings.FinishTone);
        if (Settings.ShowFinishWindow) show(item);
    }
}
