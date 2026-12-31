using System;
using System.Windows.Threading;
using System.IO;
using System.Linq;

namespace DownloadManagerH.Models
{
    public class ClipboardMonitor
    {
        private readonly DispatcherTimer timer;
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetClipboardSequenceNumber();
        private readonly Func<uint> sequenceNumber;
        private readonly Func<string> readText;
        private uint lastSequence;
        private bool reviewing;
        public bool IsEnabled { get; set; } = true;
        public event Action<string>? NewUrlFound;
        public ClipboardMonitor() : this(GetClipboardSequenceNumber, System.Windows.Clipboard.GetText) { }

        internal ClipboardMonitor(Func<uint> sequenceNumber, Func<string> readText)
        {
            this.sequenceNumber = sequenceNumber;
            this.readText = readText;
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += Timer_Tick;
        }
        public void Start()
        {
            if (timer.IsEnabled || !IsEnabled) return;
            // Do not replay text that predates startup or explicit enablement.
            lastSequence = sequenceNumber();
            timer.Start();
        }
        public void Stop()
        {
            if (timer.IsEnabled)
                timer.Stop();
        }
        // Navigation URLs are not a download request. Clipboard monitoring is
        // opt-in and only suggests explicit, recognizable, public file links.
        // Signed/private URLs remain available through the manual Add dialog.
        public static string FilterClipboardText(string? text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 16384) return string.Empty;
            var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (lines.Length == 0 || lines.Length > 50) return string.Empty;
            foreach (var line in lines)
            {
                if (line.Length > 4096 || line.Any(char.IsWhiteSpace) || line.Contains('\\') ||
                    !H.Core.RemoteDownloadPolicy.TryAddress(line, out var uri) || uri == null ||
                    !Settings.IsDomainAllowed(line) ||
                    uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp ||
                    uri.IsLoopback || uri.HostNameType != UriHostNameType.Dns ||
                    !uri.Host.Contains('.') || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
                    !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
                    return string.Empty;
                var name = Uri.UnescapeDataString(Path.GetFileName(uri.AbsolutePath));
                if (!H.Core.ManagedDownloadPipe.ValidName(name) || name.Any(char.IsControl)) return string.Empty;
                var extension = Path.GetExtension(name).TrimStart('.');
                if (!Settings.DownloadableExtensions.Contains(extension)) return string.Empty;
            }
            return string.Join(Environment.NewLine, lines.Select(line => new Uri(line).AbsoluteUri).Distinct(StringComparer.Ordinal));
        }
        private void Timer_Tick(object? sender, EventArgs e) => Poll();

        internal void Poll()
        {
            if (!timer.IsEnabled || !IsEnabled || reviewing) return;
            var sequence = sequenceNumber();
            if (sequence == 0 || sequence == lastSequence) return;
            string text;
            try
            {
                text = FilterClipboardText(readText());
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                return; // Another process owns the clipboard. Retry this change on the next tick.
            }
            if (!IsEnabled || !timer.IsEnabled || sequenceNumber() != sequence) return;
            lastSequence = sequence;
            if (text.Length == 0) return;
            reviewing = true;
            try { NewUrlFound?.Invoke(text); }
            finally { reviewing = false; }
        }
    }
}
