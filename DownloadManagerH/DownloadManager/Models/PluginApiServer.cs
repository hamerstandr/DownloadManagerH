using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Linq;
using System.Security.Cryptography;
using System.Diagnostics;
using DownloadManagerH.Models.Logging;
using DownloadManagerH.Windows;
using DownloadManagerH.Windows.Dialog;

namespace DownloadManagerH.Models
{
    /// <summary>
    /// Enhanced Plugin API Server for browser extension communication
    /// Provides secure, robust communication with browser extensions
    /// </summary>
    public class PluginApiServer : IDisposable
    {
        private readonly HttpListener _listener;
        private readonly DownloadManager _downloadManager;
        private readonly ILogger _logger;
        private readonly int _port;
        private readonly string _ipAddress;
        private bool _isRunning = false;
        private readonly Dictionary<string, Queue<DateTime>> _rateLimitTracker;
        private readonly object _rateLimitLock = new object();
        private readonly System.Threading.SemaphoreSlim reviewGate = new(1,1);
        
        // Configuration
        private const int MAX_REQUESTS_PER_MINUTE = 60;
        private const int MAX_PAYLOAD_SIZE = 1024 * 1024; // 1MB
        private const string API_VERSION = "2.0";
        private static readonly HashSet<string> AllowedCorsOrigins = new(StringComparer.OrdinalIgnoreCase)
        {
            "http://127.0.0.1:24680",
            "http://localhost:24680",
            "chrome-extension://",
            "moz-extension://"
        };
        
        public event EventHandler<PluginEventArgs>? PluginEvent;
        
        public PluginApiServer(DownloadManager downloadManager, ILogger logger, int port = 24680, string ipAddress = "127.0.0.1")
        {
            _downloadManager = downloadManager ?? throw new ArgumentNullException(nameof(downloadManager));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _port = port;
            _ipAddress = ipAddress;
            _rateLimitTracker = [];
            
            _listener = new HttpListener();
            _listener.Prefixes.Add($"http://{_ipAddress}:{_port}/");
            _listener.Prefixes.Add($"http://localhost:{_port}/");
            
            _logger.LogInfo($"Plugin API Server initialized on {_ipAddress}:{_port}");
        }
        
        public async Task Start()
        {
            if (_isRunning) return;
            
            try
            {
                _listener.Start();
                _isRunning = true;
                
                _logger.LogInfo("Plugin API Server started successfully");
                
                // Start listening loop
                _ = Task.Run(ListenLoop);
                
                OnPluginEvent(new PluginEventArgs("ServerStarted", "Plugin API Server started", null));
            }
            catch (Exception ex)
            {
                _logger.LogError("Failed to start Plugin API Server", ex);
                throw;
            }
        }
        
        public void Stop()
        {
            if (!_isRunning) return;
            
            try
            {
                _isRunning = false;
                _listener?.Stop();
                
                _logger.LogInfo("Plugin API Server stopped");
                OnPluginEvent(new PluginEventArgs("ServerStopped", "Plugin API Server stopped", null));
            }
            catch (Exception ex)
            {
                _logger.LogError("Error stopping Plugin API Server", ex);
            }
        }
        
        private async Task ListenLoop()
        {
            while (_isRunning)
            {
                try
                {
                    var context = await _listener.GetContextAsync();
                    
                    // Handle request asynchronously
                    _ = Task.Run(() => HandleRequestAsync(context));
                }
                catch (HttpListenerException ex) when (!_isRunning)
                {
                    // Expected when stopping the server
                    _logger.LogDebug("HttpListener stopped", ex);
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError("Error in listen loop", ex);
                    await Task.Delay(1000); // Brief delay before retrying
                }
            }
        }
        
        private async Task HandleRequestAsync(HttpListenerContext context)
        {
            var request = context.Request;
            var response = context.Response;
            
            try
            {
                // Set CORS headers only for trusted local and browser-extension origins.
                var origin = request.Headers["Origin"];
                if (IsAllowedCorsOrigin(origin))
                {
                    response.Headers.Add("Access-Control-Allow-Origin", origin);
                    response.Headers.Add("Vary", "Origin");
                }
                response.Headers.Add("Access-Control-Allow-Methods", "GET, POST, OPTIONS");
                response.Headers.Add("Access-Control-Allow-Headers", "Content-Type, User-Agent, X-DMH-Api-Token");
                
                // Handle preflight requests
                if (request.HttpMethod == "OPTIONS")
                {
                    response.StatusCode = 200;
                    response.Close();
                    return;
                }
                
                if (!IsLoopbackRequest(request))
                {
                    await SendErrorResponse(response, 403, "Only loopback requests are allowed");
                    return;
                }

                if (!IsAuthorizedRequest(request))
                {
                    await SendErrorResponse(response, 401, "Missing or invalid API token");
                    return;
                }

                // Rate limiting
                if (!CheckRateLimit(GetRateLimitKey(request)))
                {
                    await SendErrorResponse(response, 429, "Rate limit exceeded");
                    return;
                }
                
                // Validate request size
                if (request.ContentLength64 > MAX_PAYLOAD_SIZE)
                {
                    await SendErrorResponse(response, 413, "Payload too large");
                    return;
                }
                
                // Route request based on URL path
                var path = request.Url.AbsolutePath.ToLower();
                
                _logger.LogDebug($"Plugin API request: {request.HttpMethod} {path} from {request.RemoteEndPoint}");
                
                switch (path)
                {
                    case "/add/":
                        await HandleAddDownloadRequest(request, response);
                        break;
                        
                    case "/status/":
                        await HandleStatusRequest(request, response);
                        break;
                        
                    case "/settings/":
                        await HandleSettingsRequest(request, response);
                        break;
                        
                    case "/focus/":
                        await HandleFocusRequest(request, response);
                        break;
                        
                    case "/stats/":
                        await HandleStatsRequest(request, response);
                        break;
                        
                    default:
                        await SendErrorResponse(response, 404, "Endpoint not found");
                        break;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError($"Error handling plugin request: {request?.Url}", ex);
                await SendErrorResponse(response, 500, "Internal server error");
            }
        }
        
        private async Task HandleAddDownloadRequest(HttpListenerRequest request, HttpListenerResponse response)
        {
            if (request.HttpMethod != "POST")
            {
                await SendErrorResponse(response, 405, "Method not allowed");
                return;
            }
            
            try
            {
                // Read request body
                string requestBody;
                using (var reader = new StreamReader(request.InputStream, request.ContentEncoding))
                {
                    requestBody = await reader.ReadToEndAsync();
                }
                
                if (string.IsNullOrWhiteSpace(requestBody))
                {
                    await SendErrorResponse(response, 400, "Empty request body");
                    return;
                }
                
                // Parse request
                var downloadRequest = ParseDownloadRequest(requestBody);
                if (downloadRequest == null || !downloadRequest.Links.Any())
                {
                    await SendErrorResponse(response, 400, "No valid links found");
                    return;
                }
                
                // Validate links
                var validLinks = ValidateLinks(downloadRequest.Links);
                if (!validLinks.Any())
                {
                    await SendErrorResponse(response, 400, "No valid download links");
                    return;
                }
                
                bool review=downloadRequest.Type=="review";
                if(review && !await reviewGate.WaitAsync(0))
                {
                    await SendErrorResponse(response,409,"Another native review is active");
                    return;
                }
                PluginResponse result;
                try { result=await ProcessDownloadRequest(downloadRequest,validLinks); }
                finally { if(review)reviewGate.Release(); }
                
                // Send response
                await SendJsonResponse(response, 200, result);
                
                // Log successful request
                _logger.LogInfo($"Plugin download request processed: {validLinks.Count} links from {request.RemoteEndPoint}");
                
                OnPluginEvent(new PluginEventArgs("DownloadAdded", $"{validLinks.Count} downloads added", downloadRequest));
            }
            catch (JsonException ex)
            {
                _logger.LogWarning($"Invalid JSON in plugin request: {ex.Message}");
                await SendErrorResponse(response, 400, "Invalid JSON format");
            }
            catch (Exception ex)
            {
                _logger.LogError("Error processing download request", ex);
                await SendErrorResponse(response, 500, "Error processing request");
            }
        }
        
        private async Task HandleStatusRequest(HttpListenerRequest request, HttpListenerResponse response)
        {
            var status = new
            {
                status = "running", reviewDialog = true, reviewBatch = true,
                version = API_VERSION,
                timestamp = DateTime.UtcNow,
                activeDownloads = _downloadManager.GetActiveDownloadsCount(),
                totalDownloads = _downloadManager.GetTotalDownloadsCount(),
                serverInfo = new
                {
                    port = _port,
                    address = _ipAddress,
                    uptime = DateTime.UtcNow - Process.GetCurrentProcess().StartTime.ToUniversalTime()
                }
            };
            
            await SendJsonResponse(response, 200, status);
        }
        
        private async Task HandleSettingsRequest(HttpListenerRequest request, HttpListenerResponse response)
        {
            if (request.HttpMethod == "GET")
            {
                var settings = new
                {
                    defaultDownloadPath = Settings.DefaultDownloadPath,
                    addDownloadsDirectly = Settings.AddDownloadsDirectly,
                    maxConcurrentDownloads = Settings.MaxConcurrentDownloadsLimit,
                    enableClipboardMonitoring = Settings.MonitorClipboard
                };
                
                await SendJsonResponse(response, 200, settings);
            }
            else
            {
                await SendErrorResponse(response, 405, "Method not allowed");
            }
        }
        
        private async Task HandleFocusRequest(HttpListenerRequest request, HttpListenerResponse response)
        {
            if (request.HttpMethod != "POST")
            {
                await SendErrorResponse(response, 405, "Method not allowed");
                return;
            }
            
            try
            {
                // Focus main window on UI thread
                System.Windows.Application.Current?.Dispatcher?.Invoke(() =>
                {
                    var mainWindow = MainWindow.Me;
                    if (mainWindow != null)
                    {
                        if (mainWindow.WindowState == System.Windows.WindowState.Minimized)
                        {
                            mainWindow.WindowState = System.Windows.WindowState.Normal;
                        }
                        
                        mainWindow.Activate();
                        mainWindow.Focus();
                    }
                });
                
                await SendJsonResponse(response, 200, new { success = true, message = "Window focused" });
                
                _logger.LogInfo("Main window focused via plugin API");
            }
            catch (Exception ex)
            {
                _logger.LogError("Error focusing main window", ex);
                await SendErrorResponse(response, 500, "Error focusing window");
            }
        }
        
        private async Task HandleStatsRequest(HttpListenerRequest request, HttpListenerResponse response)
        {
            var stats = new
            {
                downloads = new
                {
                    total = _downloadManager.GetTotalDownloadsCount(),
                    active = _downloadManager.GetActiveDownloadsCount(),
                    completed = _downloadManager.GetCompletedDownloadsCount(),
                    failed = _downloadManager.GetFailedDownloadsCount()
                },
                performance = new
                {
                    totalBytesDownloaded = _downloadManager.GetTotalBytesDownloaded(),
                    averageSpeed = _downloadManager.GetAverageDownloadSpeed(),
                    uptime = DateTime.UtcNow - Process.GetCurrentProcess().StartTime.ToUniversalTime()
                },
                system = new
                {
                    memoryUsage = GC.GetTotalMemory(false),
                    threadCount = System.Diagnostics.Process.GetCurrentProcess().Threads.Count
                }
            };
            
            await SendJsonResponse(response, 200, stats);
        }
        
        private PluginDownloadRequest? ParseDownloadRequest(string requestBody)
        {
            try
            {
                // Try to parse as enhanced request format first
                if (requestBody.TrimStart().StartsWith("{"))
                {
                    return JsonSerializer.Deserialize<PluginDownloadRequest>(requestBody, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });
                }
                
                // Try to parse as simple array
                if (requestBody.TrimStart().StartsWith("["))
                {
                    var urls = JsonSerializer.Deserialize<string[]>(requestBody);
                    return new PluginDownloadRequest
                    {
                        Links = urls.Select(url => new PluginLinkData { Url = url }).ToList(),
                        Type = "simple",
                        Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                    };
                }
                
                // Try to parse as single URL
                if (requestBody.StartsWith("http://") || requestBody.StartsWith("https://"))
                {
                    return new PluginDownloadRequest
                    {
                        Links = new List<PluginLinkData> { new PluginLinkData { Url = requestBody.Trim() } },
                        Type = "single",
                        Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                    };
                }
                
                return null;
            }
            catch (Exception ex)
            {
                _logger.LogWarning($"Error parsing download request: {ex.Message}");
                return null;
            }
        }
        
        private List<PluginLinkData> ValidateLinks(List<PluginLinkData> links)
        {
            var validLinks = new List<PluginLinkData>();
            
            foreach (var link in links.Take(50))
            {
                if (string.IsNullOrWhiteSpace(link.Url))
                    continue;
                
                if (!IsSafeDownloadUrl(link.Url, out var reason))
                {
                    _logger.LogWarning($"Invalid URL rejected: {reason}");
                    continue;
                }

                if (link.Headers?.Count > 0 || link.Cookies?.Count > 0) continue;
                link.Referrer = string.Empty;
                link.UserAgent = string.Empty;
                validLinks.Add(link);
            }
            
            return validLinks;
        }
        
        private async Task<PluginResponse> ProcessDownloadRequest(PluginDownloadRequest request, List<PluginLinkData> validLinks)
        {
            var addedDownloads = new List<string>();
            var errors = new List<string>();
            bool cancelled=false, handoffApproved=false;
            
            try
            {
                if (validLinks.Count == 1)
                {
                    // Single download
                    var link = validLinks[0];
                    var result = await ProcessSingleDownload(link, request.Type == "review");
                    cancelled=result.Cancelled; handoffApproved=result.HandoffApproved;
                    
                    if (result.Added)
                    {
                        addedDownloads.Add(link.Url);
                    }
                    else if (!result.Cancelled)
                    {
                        errors.Add($"Failed to add: {link.Url}");
                    }
                }
                else
                {
                    // Batch download
                    await ProcessBatchDownload(validLinks, addedDownloads, errors);
                    cancelled=addedDownloads.Count==0 && errors.Count==0;
                }
                
                return new PluginResponse
                {
                    Success = addedDownloads.Any(),
                    Message = $"Added {addedDownloads.Count} downloads",
                    AddedCount = addedDownloads.Count,
                    Cancelled = cancelled, HandoffApproved = handoffApproved && addedDownloads.Count==1 && errors.Count==0,
                    ErrorCount = errors.Count,
                    AddedUrls = addedDownloads,
                    Errors = errors
                };
            }
            catch (Exception ex)
            {
                _logger.LogError("Error processing download request", ex);
                return new PluginResponse
                {
                    Success = false,
                    Message = "Internal error processing downloads",
                    ErrorCount = 1,
                    Errors = [ex.Message]
                };
            }
        }
        
        private readonly record struct SingleReviewResult(bool Added,bool Cancelled,bool HandoffApproved);
        private async Task<SingleReviewResult> ProcessSingleDownload(PluginLinkData linkData, bool requireReview = false)
        {
            try
            {
                if (Settings.AddDownloadsDirectly && !requireReview)
                {
                    // Add directly without dialog
                    await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        var downloadItem = CreateDownloadItem(linkData);
                        _downloadManager.AddDownload(downloadItem);
                        _downloadManager.SaveDownloads();
                        MainWindow.Me?.RefreshList();
                    });
                    
                    return new(true,false,false);
                }
                else
                {
                    // Show dialog on UI thread
                    SingleReviewResult result = new(false,false,false);
                    
                    await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        try
                        {
                            var dialog = new InputDialog(suggestClipboard: false) { WindowStartupLocation=System.Windows.WindowStartupLocation.CenterScreen, ShowActivated=true, Topmost=true };
                            dialog.txtUrl.Text = linkData.Url;
                            dialog.txtFileName.Text = FileLinkInfo.EpisodeName(linkData.Url) ?? ExtractFileName(linkData.Url, linkData.Filename);
                            dialog.txtSavePath.Text = Settings.DefaultDownloadPath;
                            
                            if (dialog.ShowDialog() == true)
                            {
                                var downloadItem = new DownloadItem
                                {
                                    Url = dialog.Url,
                                    FileName = dialog.FileName,
                                    SavePath = dialog.SavePath,
                                    Group = dialog.Group, ScheduledTime = dialog.ScheduledTime,
                                    ExpectedSha256 = dialog.ExpectedSha256,
                                    Status = DownloadStatus.Pending,
                                    Speed = "-",
                                    Headers = linkData.Headers,
                                    Referrer = linkData.Referrer,
                                    Cookies = linkData.Cookies,
                                    ParallelParts=Settings.ParallelParts
                                };
                                
                                _downloadManager.AddDownload(downloadItem);
                                _downloadManager.SaveDownloads();
                                MainWindow.Me?.RefreshList();
                                
                                // SaveDownloads has succeeded; acknowledge handoff only for the exact accepted original URL.
                                result = new(true,false,requireReview && QueuePresentation.SameDownloadUrl(linkData.Url,dialog.Url));
                                if(dialog.ShouldStartDownload) _ = _downloadManager.StartDownloadAsync(downloadItem);
                            }
                            else result = new(false,true,false);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError("Error in single download dialog", ex);
                        }
                    });
                    
                    return result;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError($"Error processing single download: {linkData.Url}", ex);
                return new(false,false,false);
            }
        }
        
        private async Task ProcessBatchDownload(List<PluginLinkData> links, List<string> addedDownloads, List<string> errors)
        {
            await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
            {
                try
                {
                    var groups = _downloadManager.GetGroups().ToList();
                    if (!groups.Contains("پیش‌فرض"))
                        groups.Insert(0, "پیش‌فرض");
                    
                    var linkItems = links.Select(l => new BulkLinkItem
                    {
                        Url = l.Url,
                        FileName = ExtractFileName(l.Url, l.Filename),
                        IsSelected = true
                    }).ToList();
                    
                    var dialog = new BulkAddDialog(linkItems.Select(l => l.Url).ToList(), groups, Settings.DefaultDownloadPath) { WindowStartupLocation=System.Windows.WindowStartupLocation.CenterScreen, ShowActivated=true, Topmost=true };
                    
                    if (dialog.ShowDialog() == true)
                    {
                        var selectedLinks = dialog.GetSelectedLinks(); var addedItems=new List<DownloadItem>();
                        
                        foreach (var selectedLink in selectedLinks)
                        {
                            try
                            {
                                var originalLink = links.FirstOrDefault(l => l.Url == selectedLink.Url);
                                if (originalLink==null) break;
                                var downloadItem = new DownloadItem
                                {
                                    Url = selectedLink.Url,
                                    FileName = ExtractFileName(selectedLink.Url),
                                    SavePath = dialog.SavePath,
                                    Group = dialog.SelectedGroup,
                                    Status = DownloadStatus.Pending,
                                    Speed = "-",
                                    Headers = originalLink.Headers,
                                    Referrer = originalLink.Referrer,
                                    Cookies = originalLink.Cookies,
                                    ParallelParts=Settings.ParallelParts
                                };
                                
                                _downloadManager.AddDownload(downloadItem);
                                addedDownloads.Add(selectedLink.Url); addedItems.Add(downloadItem);
                            }
                            catch (Exception ex)
                            {
                                _logger.LogError($"Error adding batch download: {selectedLink.Url}", ex);
                                errors.Add($"Failed to add: {selectedLink.Url}");
                            }
                        }
                        
                        if (addedDownloads.Any())
                        {
                            _downloadManager.SaveDownloads();
                            MainWindow.Me?.RefreshList(); if(dialog.ShouldStartDownloads) foreach(var item in addedItems) _ = _downloadManager.StartDownloadAsync(item);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError("Error in batch download dialog", ex);
                    errors.Add("Error showing batch download dialog");
                }
            });
        }
        
        private static DownloadItem CreateDownloadItem(PluginLinkData linkData)
        {
            return new DownloadItem
            {
                Url = linkData.Url,
                FileName = ExtractFileName(linkData.Url, linkData.Filename),
                SavePath = Settings.DefaultDownloadPath,
                Status = DownloadStatus.Pending,
                Speed = "-",
                Headers = linkData.Headers,
                Referrer = linkData.Referrer,
                Cookies = linkData.Cookies,
                Metadata = new DownloadMetadata
                {
                    ContentType = linkData.Filetype ?? "application/octet-stream",
                    CreatedAt = linkData.Timestamp > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(linkData.Timestamp).DateTime : DateTime.Now
                },
                ParallelParts=Settings.ParallelParts
            };
        }
        
        private static string ExtractFileName(string url, string suggestedName = null)
        {
            if (!string.IsNullOrWhiteSpace(suggestedName))
                return suggestedName;
            
            try
            {
                var uri = new Uri(url);
                var fileName = FileLinkInfo.EpisodeName(url) ?? Path.GetFileName(uri.AbsolutePath);
                var decoded = Uri.UnescapeDataString(fileName);
                if (H.Core.ManagedDownloadPipe.ValidName(decoded)) fileName = decoded;
                
                if (string.IsNullOrWhiteSpace(fileName) || fileName == "/")
                {
                    fileName = "download";
                }
                
                return fileName;
            }
            catch
            {
                return "download";
            }
        }
        
        private static bool IsAllowedCorsOrigin(string? origin)
        {
            if (string.IsNullOrWhiteSpace(origin))
                return false;

            return AllowedCorsOrigins.Any(allowed =>
                allowed.EndsWith("://", StringComparison.Ordinal)
                    ? origin.StartsWith(allowed, StringComparison.OrdinalIgnoreCase)
                    : string.Equals(origin, allowed, StringComparison.OrdinalIgnoreCase));
        }

        private bool IsAuthorizedRequest(HttpListenerRequest request)
        {
            if (request.HttpMethod == "OPTIONS")
                return true;

            var configuredToken = Settings.PluginApiToken;
            if (string.IsNullOrWhiteSpace(configuredToken))
                return false;

            var providedToken = request.Headers["X-DMH-Api-Token"];
            if (string.IsNullOrWhiteSpace(providedToken))
                return false;

            var configuredBytes = Encoding.UTF8.GetBytes(configuredToken);
            var providedBytes = Encoding.UTF8.GetBytes(providedToken);
            return configuredBytes.Length == providedBytes.Length &&
                   CryptographicOperations.FixedTimeEquals(configuredBytes, providedBytes);
        }

        private bool IsLoopbackRequest(HttpListenerRequest request)
        {
            var address = request.RemoteEndPoint?.Address;
            return address != null && IPAddress.IsLoopback(address);
        }

        private string GetRateLimitKey(HttpListenerRequest request)
        {
            var origin = request.Headers["Origin"] ?? "no-origin";
            var tokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Settings.PluginApiToken ?? string.Empty)))[..16];
            return $"{request.RemoteEndPoint.Address}|{origin}|{tokenHash}";
        }

        private bool CheckRateLimit(string key)
        {
            lock (_rateLimitLock)
            {
                var now = DateTime.UtcNow;
                var windowStart = now.AddMinutes(-1);

                if (!_rateLimitTracker.TryGetValue(key, out var timestamps))
                {
                    timestamps = new Queue<DateTime>();
                    _rateLimitTracker[key] = timestamps;
                }

                while (timestamps.Count > 0 && timestamps.Peek() < windowStart)
                {
                    timestamps.Dequeue();
                }

                if (timestamps.Count >= MAX_REQUESTS_PER_MINUTE)
                    return false;

                timestamps.Enqueue(now);
                return true;
            }
        }

        private bool IsSafeDownloadUrl(string url, out string reason)
        {
            reason = string.Empty;

            if (url.Length > 4096)
            {
                reason = "URL length exceeds 4096 characters";
                return false;
            }

            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                reason = $"unsupported scheme or malformed URL: {url}";
                return false;
            }

            if (uri.UserInfo.Length > 0)
            {
                reason = $"embedded credentials are not allowed: {uri.Host}";
                return false;
            }

            if (!Settings.IsDomainAllowed(url))
            {
                reason = $"blocked by domain policy: {uri.Host}";
                return false;
            }

            if (IsPrivateOrLoopbackHost(uri.Host))
            {
                reason = $"private or loopback host is not allowed: {uri.Host}";
                return false;
            }

            return true;
        }

        private static bool IsPrivateOrLoopbackHost(string host)
        {
            if (IPAddress.TryParse(host, out var ipAddress))
                return IsPrivateOrLoopbackAddress(ipAddress);

            return host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                   host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsPrivateOrLoopbackAddress(IPAddress ipAddress)
        {
            if (IPAddress.IsLoopback(ipAddress))
                return true;

            if (ipAddress.AddressFamily == AddressFamily.InterNetwork)
            {
                var bytes = ipAddress.GetAddressBytes();
                return bytes[0] == 10 ||
                       (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) ||
                       (bytes[0] == 192 && bytes[1] == 168) ||
                       (bytes[0] == 169 && bytes[1] == 254);
            }

            if (ipAddress.AddressFamily == AddressFamily.InterNetworkV6)
            {
                var bytes = ipAddress.GetAddressBytes();
                return ipAddress.IsIPv6LinkLocal ||
                       ipAddress.IsIPv6SiteLocal ||
                       (bytes.Length > 0 && (bytes[0] & 0xfe) == 0xfc);
            }

            return false;
        }

        private static async Task SendJsonResponse(HttpListenerResponse response, int statusCode, object data)
        {
            response.StatusCode = statusCode;
            response.ContentType = "application/json; charset=utf-8";
            
            var json = JsonSerializer.Serialize(data, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                WriteIndented = false
            });
            
            var buffer = Encoding.UTF8.GetBytes(json);
            response.ContentLength64 = buffer.Length;
            
            await response.OutputStream.WriteAsync(buffer, 0, buffer.Length);
            response.Close();
        }
        
        private async Task SendErrorResponse(HttpListenerResponse response, int statusCode, string message)
        {
            var error = new
            {
                error = true,
                statusCode = statusCode,
                message = message,
                timestamp = DateTime.UtcNow
            };
            
            await SendJsonResponse(response, statusCode, error);
        }
        
        protected virtual void OnPluginEvent(PluginEventArgs e)
        {
            PluginEvent?.Invoke(this, e);
        }
        
        public void Dispose()
        {
            Stop();
            _listener?.Close();
        }
    }
    
    // Supporting classes
    public class PluginDownloadRequest
    {
        public List<PluginLinkData> Links { get; set; } = new List<PluginLinkData>();
        public string Type { get; set; } = "";
        public long Timestamp { get; set; }
        public string ExtensionVersion { get; set; } = "";
    }
    
    public class PluginLinkData
    {
        public string Url { get; set; } = "";
        public string Filename { get; set; } = "";
        public string Filesize { get; set; } = "";  
        public string Filetype { get; set; } = "";
        public string Referrer { get; set; } = "";
        public string Title { get; set; } = "";
        public string UserAgent { get; set; } = "";
        public long Timestamp { get; set; }
        public Dictionary<string, string> Headers { get; set; } = [];
        public List<string> Cookies { get; set; } = [];
    }
    
    public class PluginResponse
    {
        public bool Success { get; set; }
        public string Message { get; set; } = "";
        public int AddedCount { get; set; }
        public bool Cancelled { get; set; }
        public bool HandoffApproved { get; set; }
        public int ErrorCount { get; set; }
        public List<string> AddedUrls { get; set; } = [];
        public List<string> Errors { get; set; } = [];
    }
    
    public class PluginEventArgs : EventArgs
    {
        public string EventType { get; }
        public string Message { get; }
        public object Data { get; }
        public DateTime Timestamp { get; }
        
        public PluginEventArgs(string eventType, string message, object data)
        {
            EventType = eventType;
            Message = message;
            Data = data;
            Timestamp = DateTime.UtcNow;
        }
    }
    
    public class BulkLinkItem
    {
        public string Url { get; set; } = "";
        public string FileName { get; set; } = "";
        public bool IsSelected { get; set; }
    }
}