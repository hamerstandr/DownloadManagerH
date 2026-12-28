using System.Net;
using System.Text.Json;

namespace DownloadManagerH.Windows;

// Only offers links for review. Never accepts file paths, headers or start commands.
internal sealed class BrowserInbox(Action<string[]> review, Func<object> stats) : IDisposable
{
    private readonly HttpListener listener = new();
    private const string Prefix = "http://127.0.0.1:19091/dmh/";
    private int reviewing;

    public void Start()
    {
        listener.Prefixes.Add(Prefix);
        listener.Start();
        _ = Task.Run(ListenAsync);
    }

    private async Task ListenAsync()
    {
        while (listener.IsListening)
        {
            try
            {
                var context = await listener.GetContextAsync();
                using var response = context.Response;
                response.StatusCode = 400;
                var request = context.Request;
                var origin = request.Headers["Origin"];
                if (request.HttpMethod != "POST" || request.Headers["X-DMH"] != "1" ||
                    request.Url?.Host != "127.0.0.1" ||
                    (origin != null && !origin.StartsWith("chrome-extension://", StringComparison.Ordinal)
                                    && !origin.StartsWith("moz-extension://", StringComparison.Ordinal)))
                    continue;

                if (request.Url.AbsolutePath == "/dmh/review")
                {
                    if (request.ContentLength64 is < 1 or > 65536) continue;
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                    var urls = await JsonSerializer.DeserializeAsync<string[]>(request.InputStream,
                        cancellationToken: timeout.Token);
                    if (urls is not { Length: > 0 and <= 100 } ||
                        urls.Any(s => !Uri.TryCreate(s, UriKind.Absolute, out var u) ||
                            u.Scheme is not ("http" or "https") || u.UserInfo.Length != 0 ||
                            string.IsNullOrEmpty(u.Host) || s.Any(char.IsWhiteSpace))) continue;
                    if (Interlocked.Exchange(ref reviewing, 1) != 0)
                    {
                        response.StatusCode = 409;
                        continue;
                    }
                    _ = System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        try { review(urls.Distinct(StringComparer.Ordinal).ToArray()); }
                        catch (Exception ex) { System.Windows.MessageBox.Show(ex.Message, "خطا در بررسی لینک"); }
                        finally { Interlocked.Exchange(ref reviewing, 0); }
                    });
                }
                else if (request.Url.AbsolutePath == "/dmh/focus")
                    _ = System.Windows.Application.Current.Dispatcher.InvokeAsync(() => review([]));
                else if (request.Url.AbsolutePath == "/dmh/stats")
                {
                    var snapshot = await System.Windows.Application.Current.Dispatcher.InvokeAsync(stats);
                    response.StatusCode = 200;
                    response.ContentType = "application/json";
                    response.Close(JsonSerializer.SerializeToUtf8Bytes(snapshot), false);
                    continue;
                }
                else if (request.Url.AbsolutePath != "/dmh/status") continue;

                response.StatusCode = 200;
                response.Close("DMH/1"u8.ToArray(), false);
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException
                or OperationCanceledException or JsonException or System.IO.IOException)
            {
                if (!listener.IsListening) return;
            }
        }
    }

    public void Dispose() => listener.Close();
}
