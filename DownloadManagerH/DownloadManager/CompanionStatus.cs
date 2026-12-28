using System;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace CompanionStatus
{
    // One bounded, acknowledged exchange per sample. Never queue stale work.
    internal sealed class Publisher : IDisposable
    {
        private readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Background);
        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private readonly Func<int> sample;
        private readonly Action<bool>? changed;
        private readonly string id;
        private bool disposed;
        internal static bool Enabled
        {
            get
            {
                try { return Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\TrafficWatch", "CompanionStatus", 0) is int v && v == 1; }
                catch { return false; }
            }
        }

        internal Publisher(string id, Func<int> sample, Action<bool>? changed = null)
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
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                deadline.CancelAfter(1500);
                var token = deadline.Token;
                using var pipe = new NamedPipeClientStream(".", "TrafficWatchPluginPipe",
                    PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
                    System.Security.Principal.TokenImpersonationLevel.Identification);
                await pipe.ConnectAsync(900, token);
                var line = System.Text.Json.JsonSerializer.Serialize(new { method = "status", parameters = new { id, value } });
                await pipe.WriteAsync(Encoding.UTF8.GetBytes(line + "\n").AsMemory(), token);
                var reply = new byte[512];
                int used = 0;
                while (used < reply.Length)
                {
                    int n = await pipe.ReadAsync(reply.AsMemory(used), token);
                    if (n == 0) break;
                    used += n;
                    if (reply[used - 1] != 10) continue;
                    using var json = System.Text.Json.JsonDocument.Parse(reply.AsMemory(0, used));
                    accepted = json.RootElement.GetProperty("success").GetBoolean();
                    break;
                }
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
