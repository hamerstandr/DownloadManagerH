using System;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace CompanionStatus
{
    // One bounded, acknowledged exchange per sample. Never queue stale work.
    public sealed class Publisher : IDisposable
    {
        private readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Background);
        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private readonly Func<int> sample;
        private readonly Action<bool>? changed;
        private readonly string id;
        private bool disposed;
        public static bool Enabled => H.Core.Bus.Enabled;

        public Publisher(string id, Func<int> sample, Action<bool>? changed = null)
        {
            this.id = id;
            this.sample = sample;
            this.changed = changed;

            timer.Tick += Tick;
            timer.Interval = TimeSpan.FromMilliseconds(800);
            timer.Start();
        }

        private async void Tick(object? sender, EventArgs args)
        {
            if (!Enabled)
            {
                timer.Interval = TimeSpan.FromSeconds(5);
                changed?.Invoke(false);
                return;
            }
            timer.Stop();
            bool accepted = false;
            try
            {
                int value = sample();
                accepted=await H.Core.Bus.Report(id,value,stop.Token);
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.GetType().Name); }
            if (disposed) return;
            changed?.Invoke(accepted);
            timer.Interval = TimeSpan.FromSeconds(accepted ? 5 : 10);
            timer.Start();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            timer.Stop();
            timer.Tick -= Tick;
            stop.Cancel();
            stop.Dispose();
        }
    }
}
