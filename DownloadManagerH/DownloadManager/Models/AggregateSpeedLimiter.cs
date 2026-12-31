using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace DownloadManagerH.Models
{
    // One gate for all connections and both transfer modes. No accumulated idle credit.
    public sealed class AggregateSpeedLimiter
    {
        private readonly SemaphoreSlim gate = new(1,1);
        public async Task<bool> WaitAsync(int bytes, Func<long> bytesPerSecond, Func<bool> stopped,
            CancellationToken cancellationToken=default)
        {
            if (stopped()) return false;
            cancellationToken.ThrowIfCancellationRequested();
            if (bytes <= 0 || bytesPerSecond() <= 0) return true;
            while (!await gate.WaitAsync(100,cancellationToken).ConfigureAwait(false))
                if (stopped()) return false;
            try
            {
                double remaining=bytes;
                while (remaining > 0)
                {
                    if (stopped()) return false;
                    cancellationToken.ThrowIfCancellationRequested();
                    long rate=bytesPerSecond();
                    if (rate <= 0) return true;
                    // Re-read the current setting and stop state at most every 100 ms.
                    double seconds=Math.Min(0.1,remaining/rate);
                    long timestamp=Stopwatch.GetTimestamp();
                    await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(1,Math.Ceiling(seconds*1000))),
                        cancellationToken).ConfigureAwait(false);
                    remaining-=rate*Stopwatch.GetElapsedTime(timestamp).TotalSeconds;
                }
                return !stopped();
            }
            finally { gate.Release(); }
        }
    }
}