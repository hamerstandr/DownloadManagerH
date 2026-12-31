using DownloadManagerH.Models.Logging;
using DownloadManagerH.Windows;
using DownloadManagerH.Windows.Dialog;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Policy;
using System.Text.Json;
using System.Threading.Tasks;
using System.Timers;

namespace DownloadManagerH.Models
{
    public class DownloadManager : IDisposable
    {
        public List<DownloadItem> Downloads { get; set; } = [];
        private const string SaveFile = "downloads.json";
        private readonly AggregateSpeedLimiter speedLimiter = new(); private readonly SemaphoreSlim downloadSemaphore = new(Settings.MaxConcurrentDownloadsLimit);
        private readonly System.Timers.Timer scheduleTimer;
        private readonly System.Collections.Concurrent.ConcurrentDictionary<DownloadItem, CancellationTokenSource> running = new();
        private const long UnknownLengthLimit = 1024L * 1024 * 1024;
        private const long UnknownDiskReserve = 128L * 1024 * 1024;
        private readonly ILogger _logger;
        private readonly ConnectionPoolManager _connectionPool;
        private readonly ResourceManager _resourceManager;
        private readonly MemoryMonitor _memoryMonitor;
        private bool _disposed = false;
        
        public static string TempFilePath => Path.Combine(Settings.TempDirectory, "");
        public static string SaveFilePath => Path.Combine(Settings.DataDirectory, "downloads.json");
        public DownloadManager(ILogger logger = null)
        {
            _logger = logger ?? LoggerFactory.GetDefaultLogger();
            
            try
            {
                _logger.LogInfo("شروع مقداردهی اولیه مدیر دانلود");
                
                // مقداردهی اولیه مدیریت منابع
                _connectionPool = new ConnectionPoolManager(_logger) { MaxConnectionsPerHost = Settings.CountConctionDownloads };
                _resourceManager = new ResourceManager(_logger);
                _memoryMonitor = new MemoryMonitor(_logger);
                
                // ثبت مدیران منابع
                _resourceManager.RegisterResource("ConnectionPool", _connectionPool);
                _resourceManager.RegisterResource("MemoryMonitor", _memoryMonitor);
                
                // تنظیم event handler ها برای نظارت حافظه
                _memoryMonitor.MemoryPressureDetected += OnMemoryPressureDetected;
                _memoryMonitor.PotentialMemoryLeakDetected += OnPotentialMemoryLeakDetected;
                
                EnsureDataFolders();
                if (!Directory.Exists(Settings.TempDirectory))
                    Directory.CreateDirectory(Settings.TempDirectory);
                
                scheduleTimer = new System.Timers.Timer(10000); // هر ۱۰ ثانیه بررسی
                scheduleTimer.Elapsed += ScheduleTimer_Elapsed;
                scheduleTimer.Start();
                
                _logger.LogInfo("مقداردهی اولیه مدیر دانلود با موفقیت تکمیل شد");
            }
            catch (Exception ex)
            {
                _logger.LogError("خطا در مقداردهی اولیه مدیر دانلود", ex);
                throw;
            }
        }

        private static void EnsureDataFolders()
        {
            try
            {
                if (!Directory.Exists(Settings.DataDirectory))
                    Directory.CreateDirectory(Settings.DataDirectory);
                if (!Directory.Exists(Settings.TempDirectory))
                    Directory.CreateDirectory(Settings.TempDirectory);
                if (!Directory.Exists(Settings.DefaultDownloadPath))
                    Directory.CreateDirectory(Settings.DefaultDownloadPath);
            }
            catch { }
        }

        public static void SetDownloadPath(string path)
        {
            if (!Directory.Exists(path))
                Directory.CreateDirectory(path);
            Settings.DefaultDownloadPath = path;
        }

        private void ScheduleTimer_Elapsed(object sender, ElapsedEventArgs e)
        {
            if (_disposed) return;
            void DispatchDue()
            {
                if (_disposed) return;
                var now=DateTime.Now;
                foreach(var item in DownloadSchedule.SelectDueItems(Downloads,now,running.ContainsKey,downloadSemaphore.CurrentCount))
                    _ = StartDownloadAsync(item);
            }
            var dispatcher=System.Windows.Application.Current?.Dispatcher;
            if(dispatcher!=null && !dispatcher.CheckAccess())
                dispatcher.BeginInvoke((Action)DispatchDue);
            else DispatchDue();
        }

        // Called from the explicit group confirmation UI. Existing individual schedules
        // and paused/stopped/active transfers are intentionally excluded.
        public IReadOnlyList<DownloadItem> PreviewGroupSchedule(string group, IEnumerable<DownloadItem>? preferredOrder=null)
        {
            var key=DownloadSchedule.GroupKey(group);
            var members=Downloads.Where(d=>DownloadSchedule.GroupKey(d.Group)==key &&
                d.Status==DownloadStatus.Pending && !d.ScheduledTime.HasValue && !running.ContainsKey(d)).ToList();
            // If a UI list supplied the preview, never silently include hidden/nonselected members.
            return (preferredOrder??members).Where(members.Contains).Distinct().ToList();
        }

        public int ScheduleGroupBatch(string group,IEnumerable<DownloadItem> approvedMembers,DateTime time,int concurrency)
        {
            if(time<=DateTime.Now || TimeZoneInfo.Local.IsInvalidTime(time)) return 0;
            var eligible=PreviewGroupSchedule(group);
            var members=approvedMembers.Where(eligible.Contains).Distinct().ToArray();
            if(members.Length==0) return 0;
            Guid batch=Guid.NewGuid();
            for(int index=0;index<members.Length;index++)
            {
                var item=members[index];
                item.ScheduledBatchId=batch;
                item.ScheduledBatchConcurrency=Math.Clamp(concurrency,1,32);
                item.ScheduledBatchOrder=index;
                item.ScheduledTime=time;
            }
            try { SaveDownloads(); }
            catch
            {
                foreach(var item in members) ClearBatchSchedule(item);
                throw;
            }
            return members.Length;
        }

        // Cancellation removes only the future launch plan, never the downloads/files.
        public int CancelGroupBatchSchedules(string group)
        {
            var key=DownloadSchedule.GroupKey(group);
            var members=Downloads.Where(d=>DownloadSchedule.GroupKey(d.Group)==key &&
                d.Status==DownloadStatus.Pending && d.ScheduledBatchId.HasValue && !running.ContainsKey(d)).ToArray();
            if(members.Length==0) return 0;
            var original=members.Select(d=>(d.ScheduledTime,d.ScheduledBatchId,d.ScheduledBatchConcurrency,d.ScheduledBatchOrder)).ToArray();
            foreach(var item in members) ClearBatchSchedule(item);
            try { SaveDownloads(); }
            catch
            {
                for(int index=0;index<members.Length;index++)
                {
                    var item=members[index];var state=original[index];
                    item.ScheduledBatchId=state.ScheduledBatchId;
                    item.ScheduledBatchConcurrency=state.ScheduledBatchConcurrency;
                    item.ScheduledBatchOrder=state.ScheduledBatchOrder;
                    item.ScheduledTime=state.ScheduledTime;
                }
                throw;
            }
            return members.Length;
        }

        private static void ClearBatchSchedule(DownloadItem item)
        {
            item.ScheduledBatchId=null;
            item.ScheduledBatchConcurrency=1;
            item.ScheduledBatchOrder=0;
            item.ScheduledTime=null;
        }

        public event EventHandler<DownloadItem>? DownloadAdded;
        public event EventHandler<DownloadItem>? DownloadRemoved;
        public event EventHandler<DownloadItem>? DownloadUpdated;

        public void AddDownload(DownloadItem item)
        {
            try
            {
                item.AddedAt ??= DateTimeOffset.UtcNow;
                Downloads.Add(item);
                _logger.LogDownloadEvent(item, "دانلود اضافه شد", new { TotalDownloads = Downloads.Count });
                DownloadAdded?.Invoke(this, item);
            }
            catch (Exception ex)
            {
                _logger.LogError($"خطا در افزودن دانلود: {item?.FileName}", ex, item);
                throw;
            }
        }

        public void RemoveDownload(DownloadItem item)
        {
            try
            {
                var removed = Downloads.Remove(item);
                if (removed)
                {
                    _logger.LogDownloadEvent(item, "دانلود حذف شد", new { TotalDownloads = Downloads.Count });
                    DownloadRemoved?.Invoke(this, item);
                }
                else
                {
                    _logger.LogWarning($"تلاش برای حذف دانلود موجود نبود: {item?.FileName}");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError($"خطا در حذف دانلود: {item?.FileName}", ex, item);
                throw;
            }
        }

        public void UpdateDownload(DownloadItem item)
        {
            DownloadUpdated?.Invoke(this, item);
        }

        private readonly object saveGate = new();
        public void SaveDownloads()
        {
            try
            {
                _logger.LogDebug("شروع ذخیره لیست دانلودها");
                lock (saveGate)
                {
                    var json = JsonSerializer.Serialize(Downloads);
                    var staging = SaveFilePath + ".new";
                    File.WriteAllText(staging, json);
                    File.Move(staging, SaveFilePath, true);
                }
                _logger.LogInfo($"لیست دانلودها با موفقیت ذخیره شد - تعداد: {Downloads.Count}");
            }
            catch (Exception ex)
            {
                _logger.LogError("خطا در ذخیره لیست دانلودها", ex);
                throw;
            }
        }

        public void LoadDownloads()
        {
            try
            {
                if (File.Exists(SaveFilePath))
                {
                    _logger.LogDebug("شروع بارگذاری لیست دانلودها");
                    var json = File.ReadAllText(SaveFilePath);
                    Downloads = JsonSerializer.Deserialize<List<DownloadItem>>(json) ?? new List<DownloadItem>();
                    foreach (var item in Downloads.Where(d => d.Status == DownloadStatus.Downloading))
                        item.Status = DownloadStatus.Paused;
                    _logger.LogInfo($"لیست دانلودها با موفقیت بارگذاری شد - تعداد: {Downloads.Count}");
                }
                else
                {
                    _logger.LogInfo("فایل لیست دانلودها وجود ندارد، لیست خالی ایجاد شد");
                    Downloads = new List<DownloadItem>();
                }
            }
            catch (Exception ex)
            {
                _logger.LogError("خطا در بارگذاری لیست دانلودها", ex);
                Downloads = new List<DownloadItem>(); // لیست خالی در صورت خطا
            }
        }

        public IEnumerable<string> GetGroups()
        {
            return Downloads.Select(d => d.Group).Distinct().Where(g => !string.IsNullOrEmpty(g));
        }

        public int DownloadCount => Downloads?.Count ?? 0;
        public double AverageSpeed
        {
            get
            {
                var downloading = Downloads?.Where(d => d.Status == DownloadStatus.Downloading && !string.IsNullOrWhiteSpace(d.Speed));
                if (downloading == null || !downloading.Any())
                    return 0;
                var speeds = downloading.Select(d =>
                {
                    var s = d.Speed?.Replace("KB/s", "").Trim();
                    if (double.TryParse(s, out double val))
                        return val;
                    return 0d;
                });
                return speeds.Any() ? Math.Round(speeds.Average(), 1) : 0;
            }
        }



        // متدهای شروع، توقف، ادامه و مدیریت دانلودها با مدیریت خطا
        internal bool IsRunning(DownloadItem item)=>running.ContainsKey(item);
        public async Task<bool> StartDownloadAsync(DownloadItem item)
        {
            using var stop = new CancellationTokenSource();
            if (!running.TryAdd(item, stop)) return false;
            try { return await TransferAsync(item, stop.Token); }
            finally { running.TryRemove(item, out _); }
        }

        private async Task<bool> TransferAsync(DownloadItem item, CancellationToken stop)
        {
            var currentDownloadErrors = new System.Collections.Concurrent.ConcurrentBag<string>();
            try { await downloadSemaphore.WaitAsync(stop); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return false; }

            
            _logger.LogDownloadEvent(item, "شروع دانلود", new { Url = item.RemotePublicDownload ? "(phone public file)" : item.Url, FileName = item.FileName });
            
            try
            {
                lock (item)
                {
                    stop.ThrowIfCancellationRequested();
                    item.Status = DownloadStatus.Downloading;
                }
                if (item.AuthorizedDirectVideo) VideoDownloadSource.ValidateTransferAddress(item);
                if(item.RemotePublicDownload&&!H.Core.RemoteDownloadPolicy.TryAddress(item.Url,out _))throw new IOException("Only public direct links are permitted.");
                item.VerifiedSha256 = null;
                if (!FileIntegrity.TryNormalize(item.ExpectedSha256, out var expectedHash))
                    throw new IOException("هش مرجع SHA-256 باید ۶۴ رقم هگزادسیمال باشد.");
                item.ExpectedSha256 = expectedHash;
                EnsureDataFolders();
                
                // بررسی وجود فایل نهایی - اگر فایل از قبل وجود دارد، از کاربر بپرس
                string finalFile = Path.Combine(item.SavePath, item.FileName);
                bool overwrite = false;
                if (File.Exists(finalFile))
                {
                    // فایل از قبل وجود دارد - نمایش دیالوگ تعارض
                    string newFileName = "";
                    var result = System.Windows.Application.Current?.Dispatcher?.Invoke(() =>
                    {
                        return FileConflictDialog.Show(item, ref newFileName);
                    }) ?? FileConflictResult.Cancel;
                    
                    if (result == FileConflictResult.Cancel)
                    {
                        item.Status = DownloadStatus.Stopped;
                        return false;
                    }
                    else if (result == FileConflictResult.Rename && !string.IsNullOrEmpty(newFileName))
                    {
                        // تغییر نام فایل
                        item.FileName = newFileName;
                        finalFile = Path.Combine(item.SavePath, item.FileName);
                    }
                    // Keep the original until the replacement passes all integrity checks.
                    else if (result == FileConflictResult.Overwrite) overwrite = true;
                }

                // مسیر موقت برای دانلود
                if (string.IsNullOrWhiteSpace(item.FileName) || item.FileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    item.FileName is "." or "..") throw new IOException("نام فایل معتبر نیست.");
                if (item.TransferId == Guid.Empty) item.TransferId = Guid.NewGuid();
                string tempFile = Path.Combine(Settings.TempDirectory, $"{item.TransferId:N}.part");
                long existing = File.Exists(tempFile) ? new FileInfo(tempFile).Length : 0;
                if (!item.CanResume || (item.Validator == null && expectedHash.Length == 0) ||
                    existing == 0 || existing > item.TotalBytes || !ValidPartLayout(item, existing))
                {
                    item.Parts.Clear();
                }
                item.DownloadedBytes = item.Parts.Sum(p => p.Downloaded);
                if (item.Parts.Count == 0)
                {
                    item.Progress = 0;
                    if (File.Exists(tempFile)) File.Delete(tempFile);
                    // بررسی و اصلاح URL
                    if (!Uri.TryCreate(item.Url, UriKind.Absolute, out Uri? uri))
                    {
                        item.Status = DownloadStatus.Failed;
                        var errorMsg = $"آدرس URL نامعتبر است: {(item.RemotePublicDownload?"":item.Url)}";
                        currentDownloadErrors.Add(errorMsg);
                        _logger.LogError(errorMsg, null, item);
                        _logger.LogDownloadEvent(item, "دانلود ناموفق - URL نامعتبر");
                        ShowDownloadErrorSummary(item, currentDownloadErrors);
                        return false;
                    }
                    
                    PooledHttpClient? pooledClient = null;
                    try
                    {
                        // دریافت HttpClient از connection pool
                        var host = uri.Host;
                        var client = item.RemotePublicDownload ? H.Core.RemoteDownloadPolicy.Client : item.AuthorizedDirectVideo ? VideoDownloadSource.Client :
                    FileLinkInfo.EpisodeName(item.Url) != null ? FileLinkInfo.EpisodeClient :
                            (pooledClient = await _connectionPool.GetHttpClientAsync(host, stop)).Client;
                        
                        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                        request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 0);
                        request.Headers.AcceptEncoding.ParseAdd("identity");
                        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop);
                        if (item.AuthorizedDirectVideo) VideoDownloadSource.ValidateResponse(item, response);
                        
                        if (!response.IsSuccessStatusCode)
                        {
                            item.Status = DownloadStatus.Failed;
                            var errorMsg = $"خطا در دریافت اطلاعات فایل. کد خطا: {response.StatusCode}";
                            currentDownloadErrors.Add(errorMsg);
                            _logger.LogError(errorMsg, null, new { Url = item.RemotePublicDownload ? "(phone public file)" : item.Url, StatusCode = response.StatusCode });
                            _logger.LogDownloadEvent(item, "دانلود ناموفق - خطای HTTP");
                            ShowDownloadErrorSummary(item, currentDownloadErrors);
                            pooledClient?.ReportError();
                            return false;
                        }
                        
                        var range = response.Content.Headers.ContentRange;
                        bool rangeSupported = response.StatusCode == System.Net.HttpStatusCode.PartialContent;
                        if (response.StatusCode != System.Net.HttpStatusCode.OK && !rangeSupported)
                            throw new IOException("پاسخ کامل سرور معتبر نیست.");
                        if (rangeSupported && (range?.From != 0 || range.To != 0 || range.Unit != "bytes" ||
                            range.Length is null or <= 0 ||
                            response.Content.Headers.ContentLength is long probeLength && probeLength != 1 ||
                            response.Content.Headers.ContentEncoding.Any(e=>!e.Equals("identity", StringComparison.OrdinalIgnoreCase))))
                            throw new IOException("پاسخ آزمایشی سرور معتبر نیست.");
                        item.Validator = response.Headers.ETag is { IsWeak: false } tag ? tag.ToString() :
                            response.Content.Headers.LastModified?.ToString("R");
                        // Unvalidated parallel/resumed responses could combine distinct versions.
                        // A caller-provided SHA-256 is also a valid end-to-end identity check.
                        item.CanResume = rangeSupported && (item.Validator != null || expectedHash.Length != 0);
                        if (!rangeSupported && response.Content.Headers.ContentLength == null)
                        {
                            // Use the same complete 200 body that ignored the probe's Range header.
                            // No fictitious total, no second GET of potentially different content.
                            return await DownloadUnknownLengthAsync(item,response,tempFile,finalFile,overwrite,stop);
                        }
                        item.IsLengthUnknown = false;
                        item.TotalBytes = (rangeSupported ? range?.Length : response.Content.Headers.ContentLength) ?? 0;
                        
                        if (item.TotalBytes == 0)
                        {
                            item.Status = DownloadStatus.Failed;
                            var errorMsg = "حجم فایل نامشخص است یا فایل خالی است.";
                            currentDownloadErrors.Add(errorMsg);
                            _logger.LogError(errorMsg, null, item);
                            _logger.LogDownloadEvent(item, "دانلود ناموفق - حجم فایل صفر");
                            ShowDownloadErrorSummary(item, currentDownloadErrors);
                            return false;
                        }
                        
                        _logger.LogInfo($"اطلاعات فایل دریافت شد - حجم: {item.TotalBytes} بایت", new { FileName = item.FileName, Size = item.TotalBytes });
                        
                        item.ParallelParts = item.CanResume ? (int)Math.Min(item.TotalBytes, Math.Clamp(item.ParallelParts, 1, 32)) : 1;
                        long partSize = item.TotalBytes / item.ParallelParts;
                        for (int i = 0; i < item.ParallelParts; i++)
                        {
                            long start = i * partSize;
                            long end = i == item.ParallelParts - 1 ? item.TotalBytes - 1 : start + partSize - 1;
                            item.Parts.Add(new DownloadPart { Index = i, Start = start, End = end, Status = PartStatus.Pending });
                        }
                        
                        _logger.LogDebug($"فایل به {item.ParallelParts} بخش تقسیم شد", new { item.FileName, Parts = item.ParallelParts });
                        if (item.DownloadedBytes > 0)
                            item.Progress = ((double)item.DownloadedBytes / item.TotalBytes) * 100;
                        else
                            item.Progress = 0;
                    }
                    catch (OperationCanceledException) when (stop.IsCancellationRequested || IsStopped(item)) { return false; }
                    catch (HttpRequestException ex)
                    {
                        if (stop.IsCancellationRequested || IsStopped(item)) return false;
                        item.Status = DownloadStatus.Failed;
                        var errorMsg = $"خطا در اتصال به سرور: {ex.Message}";
                        currentDownloadErrors.Add(errorMsg);
                        _logger.LogError(errorMsg, ex, item);
                        _logger.LogDownloadEvent(item, "دانلود ناموفق - خطای شبکه");
                        ShowDownloadErrorSummary(item, currentDownloadErrors);
                        pooledClient?.ReportError();
                        return false;
                    }
                    catch (TaskCanceledException ex)
                    {
                        item.Status = DownloadStatus.Failed;
                        var errorMsg = "درخواست به سرور تایم‌اوت شد.";
                        currentDownloadErrors.Add(errorMsg);
                        _logger.LogError(errorMsg, ex, item);
                        _logger.LogDownloadEvent(item, "دانلود ناموفق - تایم‌اوت");
                        ShowDownloadErrorSummary(item, currentDownloadErrors);
                        pooledClient?.ReportError();
                        return false;
                    }
                    catch (Exception ex)
                    {
                        if (stop.IsCancellationRequested || IsStopped(item)) return false;
                        item.Status = DownloadStatus.Failed;
                        var errorMsg = $"خطای غیرمنتظره: {ex.Message}";
                        currentDownloadErrors.Add(errorMsg);
                        _logger.LogError(errorMsg, ex, item);
                        _logger.LogDownloadEvent(item, "دانلود ناموفق - خطای غیرمنتظره");
                        ShowDownloadErrorSummary(item, currentDownloadErrors);
                        pooledClient?.ReportError();
                        return false;
                    }
                    finally
                    {
                        // بازگرداندن HttpClient به pool
                        if (pooledClient != null)
                        {
                            _connectionPool.ReturnHttpClient(pooledClient);
                        }
                    }
                }
                
                // شروع دانلود بخش‌ها (در temp)
                foreach (var part in item.Parts)
                {
                    part.TempFilePath = tempFile;
                    // اگر بخش قبلاً کامل شده، آن را رد کن
                    if (part.Downloaded == part.End - part.Start + 1)
                    {
                        part.Status = PartStatus.Completed;
                        continue;
                    }
                    part.Status = PartStatus.Pending;

                }
                var meter = System.Diagnostics.Stopwatch.StartNew();
                long sample = item.DownloadedBytes;
                void Record(int bytes)
                {
                    lock (meter)
                    {
                        item.DownloadedBytes += bytes;
                        item.Progress = item.DownloadedBytes * 100.0 / item.TotalBytes;
                        if (meter.ElapsedMilliseconds < 500) return;
                        item.Speed = $"{(item.DownloadedBytes - sample) / 1024d / meter.Elapsed.TotalSeconds:F1} KB/s";
                        sample = item.DownloadedBytes;
                        meter.Restart();
                        DownloadUpdated?.Invoke(this, item);
                    }
                }
                // Limit every transfer, including special-policy clients that bypass the shared HTTP pool.
                // Ordinary HTTP also shares a per-host pool across simultaneous downloads.
                int connectionLimit = Settings.CountConctionDownloads;
                using var partSlots = new SemaphoreSlim(connectionLimit, connectionLimit);
                async Task TransferPart(DownloadPart part)
                {
                    await partSlots.WaitAsync(stop);
                    try { await DownloadPartAsync(item, part, tempFile, Record, currentDownloadErrors, stop); }
                    finally { partSlots.Release(); }
                }
                var tasks = item.Parts.Where(p => p.Status != PartStatus.Completed).Select(TransferPart);
                await Task.WhenAll(tasks);
                
                // بررسی وضعیت توقف یا暂停 - اگر دانلود متوقف شده، از تکمیل شدن جلوگیری کن
                if (item.Status == DownloadStatus.Paused || item.Status == DownloadStatus.Stopped)
                {
                    return false;
                }
                
                // بررسی نتیجه دانلود
                if (item.Parts.All(p => p.Status == PartStatus.Completed))
                {
                    // انتقال فایل از temp به مقصد
                    try
                    {
                        if (!Directory.Exists(item.SavePath))
                            Directory.CreateDirectory(item.SavePath);
                        if (item.DownloadedBytes != item.TotalBytes || new FileInfo(tempFile).Length != item.TotalBytes)
                            throw new IOException("اندازه فایل با پاسخ سرور مطابقت ندارد.");
                        // A hash mismatch must never replace a destination file. Disable resume so a retry reads new bytes.
                        string? verified;
                        try { verified = await FileIntegrity.VerifyExpectedAsync(tempFile, item.ExpectedSha256, stop); }
                        catch (FileIntegrity.HashMismatchException) { item.ValidatorInvalid = true; throw; }
                        lock (item)
                        {
                            if (IsStopped(item)) return false;
                            File.Move(tempFile, finalFile, overwrite);
                            item.VerifiedSha256 = verified;
                            item.Progress = 100;
                            item.Status = DownloadStatus.Completed;
                        }
                        
                        _logger.LogDownloadEvent(item, "دانلود تکمیل شد", new { 
                            FinalPath = finalFile, 
                            Size = item.TotalBytes,
                            Parts = item.Parts.Count 
                        });
                    }
                    catch (OperationCanceledException) when (stop.IsCancellationRequested || IsStopped(item)) { return false; }
                    catch (Exception ex)
                    {
                        if (IsStopped(item)) return false;
                        var errorMsg = $"انتقال فایل به مقصد با خطا مواجه شد: {ex.Message}";
                        currentDownloadErrors.Add(errorMsg);
                        _logger.LogError(errorMsg, ex, new { TempFile = tempFile, FinalFile = finalFile });
                        
                        item.Status = DownloadStatus.Failed;
                        ShowDownloadErrorSummary(item, currentDownloadErrors);
                        
                        // فایل موقت را حذف نکن تا امکان ادامه دانلود وجود داشته باشد
                        _logger.LogWarning($"فایل موقت حفظ شد: {tempFile}", new { TempFile = tempFile });
                        
                        return false;
                    }
                    NotifyCompleted(item);
                    //ShowSuccessMessage($"دانلود فایل '{item.FileName}' با موفقیت تکمیل شد.", "دانلود موفق");
                    return true;
                }
                else
                {
                    // اگر دانلود متوقف شده، وضعیت را تغییر نده
                    if (item.Status != DownloadStatus.Paused && item.Status != DownloadStatus.Stopped)
                    {
                        // در صورتی که خطا مربوط به پیدا نشدن فایل موقت است، وضعیت را به Failed تغییر نده
                        // تا کاربر بتواند دوباره شروع کند
                        var hasMissingTempFileError = currentDownloadErrors.Any(e => e.Contains("Could not find file") || e.Contains("فایل موقت"));
                        if (!hasMissingTempFileError)
                        {
                            item.Status = DownloadStatus.Failed;
                        }
                        else
                        {
                            // حفظ وضعیت برای امکان شروع مجدد
                            item.Status = DownloadStatus.Paused;
                            _logger.LogWarning($"وضعیت دانلود به Paused تغییر یافت تا امکان شروع مجدد وجود داشته باشد", new { FileName = item.FileName });
                        }
                    }
                    var failedParts = item.Parts.Count(p => p.Status == PartStatus.Failed);
                    var errorMsg = $"دانلود فایل '{item.FileName}' ناموفق بود. {failedParts} بخش از {item.Parts.Count} بخش با خطا مواجه شد.";
                    currentDownloadErrors.Add(errorMsg);
                    _logger.LogError(errorMsg, null, new { 
                        FileName = item.FileName, 
                        FailedParts = failedParts, 
                        TotalParts = item.Parts.Count 
                    });
                    _logger.LogDownloadEvent(item, "دانلود ناموفق - بخش‌های ناقص");
                    ShowDownloadErrorSummary(item, currentDownloadErrors);
                    return false;
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested || IsStopped(item)) { return false; }
            catch (Exception ex)
            {
                if (stop.IsCancellationRequested || IsStopped(item)) return false;
                // در صورت خطای غیرمنتظره، بررسی کن که آیا خطا مربوط به فایل موقت است
                var hasMissingTempFileError = ex.Message.Contains("Could not find file") || ex.Message.Contains("فایل موقت");
                if (!hasMissingTempFileError)
                {
                    item.Status = DownloadStatus.Failed;
                }
                else
                {
                    // حفظ وضعیت برای امکان شروع مجدد
                    item.Status = DownloadStatus.Paused;
                    _logger.LogWarning($"وضعیت دانلود به Paused تغییر یافت تا امکان شروع مجدد وجود داشته باشد", new { FileName = item.FileName });
                }
                
                var errorMsg = $"خطای غیرمنتظره در دانلود: {ex.Message}";
                currentDownloadErrors.Add(errorMsg);
                _logger.LogError(errorMsg, ex, item);
                _logger.LogDownloadEvent(item, "دانلود ناموفق - خطای غیرمنتظره");
                ShowDownloadErrorSummary(item, currentDownloadErrors);
                return false;
            }
            finally
            {
                item.Speed = "-";
                if (item.ValidatorInvalid)
                {
                    item.CanResume = false;
                    item.ValidatorInvalid = false;
                }
                downloadSemaphore.Release();
                SaveDownloads();
            }
        }

        private static bool IsStopped(DownloadItem item) => item.Status is DownloadStatus.Paused or DownloadStatus.Stopped;

        private static bool ValidPartLayout(DownloadItem item, long existing)
        {
            if (item.TotalBytes <= 0 || item.Parts.Count is < 1 or > 32) return false;
            long next = 0;
            foreach (var part in item.Parts.OrderBy(p=>p.Start))
            {
                if (part.Start != next || part.End < part.Start || part.End >= item.TotalBytes ||
                    part.Downloaded < 0 || part.Downloaded > part.End - part.Start + 1 ||
                    (part.Downloaded > 0 && part.Start + part.Downloaded > existing)) return false;
                next = part.End + 1;
            }
            return next == item.TotalBytes;
        }

        private static bool ChangedValidator(DownloadItem item, HttpResponseMessage response)
        {
            if (item.Validator == null) return false;
            string? actual = item.Validator.StartsWith("\"", StringComparison.Ordinal)
                ? response.Headers.ETag?.ToString()
                : response.Content.Headers.LastModified?.ToString("R");
            // A compliant If-Range response may omit the validator. A present
            // contradictory validator is definitely not the same representation.
            return actual != null && !String.Equals(actual, item.Validator, StringComparison.Ordinal);
        }
        private static long ReserveLimitedCapacity(string path)
        {
            var root=Path.GetPathRoot(Path.GetFullPath(path)) ?? throw new IOException("مسیر ذخیره نامعتبر است.");
            return Math.Max(0,new DriveInfo(root).AvailableFreeSpace-UnknownDiskReserve);
        }

        // A body without a length must have an unambiguous end-of-message: chunked HTTP/1.1
        // or HTTP/2+. A close-delimited HTTP/1.x interruption is indistinguishable from EOF.
        private async Task<bool> DownloadUnknownLengthAsync(DownloadItem item,HttpResponseMessage response,string tempFile,string finalFile,bool overwrite,CancellationToken cancellationToken)
        {
            if (response.Content.Headers.ContentRange!=null ||
                (response.Version.Major<2 && response.Headers.TransferEncodingChunked!=true))
                throw new IOException("دانلود بدون حجم مشخص به پایان معتبر HTTP نیاز دارد.");
            item.CanResume=false;
            item.IsLengthUnknown=true;
            item.TotalBytes=0;
            item.DownloadedBytes=0;
            item.Progress=0;
            item.ParallelParts=1;
            item.Parts.Clear();
            if(IsStopped(item)){item.Status=DownloadStatus.Stopped;return false;}

            using var stop=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            bool committed=false,tempOwned=false,stageOwned=false;
            string? stage=null;
            long actual=0;
            try
            {
                if(IsStopped(item)){item.Status=DownloadStatus.Stopped;return false;}
                var tempDirectory=Path.GetDirectoryName(tempFile)!;
                Directory.CreateDirectory(tempDirectory);
                long budget=Math.Min(UnknownLengthLimit,ReserveLimitedCapacity(tempDirectory));
                if(budget<=0)throw new IOException("فضای کافی برای دانلود بدون حجم مشخص وجود ندارد.");
                using(var output=new FileStream(tempFile,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous|FileOptions.SequentialScan))
                {
                    tempOwned=true;
                    using var input=await response.Content.ReadAsStreamAsync(stop.Token);
                    byte[] buffer=new byte[65536];
                    var clock=System.Diagnostics.Stopwatch.StartNew();
                    long sample=0;
                    while(true)
                    {
                        if(IsStopped(item))return false;
                        using var idle=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                        idle.CancelAfter(TimeSpan.FromSeconds(60));
                        int read;
                        try{read=await input.ReadAsync(buffer.AsMemory(),idle.Token);}
                        catch(OperationCanceledException) when(!stop.IsCancellationRequested)
                        {throw new IOException("خواندن بدنه دانلود بیش از یک دقیقه متوقف شد.");}
                        if(read==0)break;
                        if(IsStopped(item))return false;
                        stop.Token.ThrowIfCancellationRequested();
                        if(read>budget-actual || read>ReserveLimitedCapacity(tempDirectory))
                            throw new IOException("حجم دانلود بدون اندازه مشخص از سقف ۱ گیگابایت یا فضای ایمن دیسک بیشتر شد.");
                        if(!await speedLimiter.WaitAsync(read,()=>Settings.GlobalSpeedLimitKiB*1024L,()=>IsStopped(item),stop.Token))return false;
                        await output.WriteAsync(buffer.AsMemory(0,read),stop.Token);
                        actual+=read;
                        item.DownloadedBytes=actual;
                        if(clock.ElapsedMilliseconds>=500){
                            item.Speed=$"{(actual-sample)/1024d/clock.Elapsed.TotalSeconds:F1} KB/s";
                            sample=actual;clock.Restart();DownloadUpdated?.Invoke(this,item);
                        }
                    }
                    if(actual<=0)throw new IOException("فایل خالی است.");
                    await output.FlushAsync(stop.Token);
                    if(output.Length!=actual)throw new IOException("اندازه فایل موقت نامعتبر است.");
                }
                if(IsStopped(item))return false;
                stop.Token.ThrowIfCancellationRequested();
                Directory.CreateDirectory(item.SavePath);
                if(new FileInfo(tempFile).Length!=actual)throw new IOException("اندازه فایل موقت نامعتبر است.");
                // Stage on destination volume, never copy directly over an existing target.
                if(actual>ReserveLimitedCapacity(item.SavePath))throw new IOException("فضای کافی برای ذخیره امن فایل نهایی وجود ندارد.");
                stage=Path.Combine(item.SavePath,$".hsuite-{Guid.NewGuid():N}.part");
                using(var src=new FileStream(tempFile,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous|FileOptions.SequentialScan))
                using(var dst=new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous|FileOptions.SequentialScan))
                {
                    stageOwned=true;
                    await src.CopyToAsync(dst,65536,stop.Token);
                    await dst.FlushAsync(stop.Token);
                    if(dst.Length!=actual)throw new IOException("اندازه فایل مقصد موقت نامعتبر است.");
                }
                // Verify the exact staged bytes, not a server-provided digest or just the size.
                var verified = await FileIntegrity.VerifyExpectedAsync(stage, item.ExpectedSha256, stop.Token);
                lock(item)
                {
                    if(IsStopped(item)||stop.IsCancellationRequested)return false;
                    File.Move(stage,finalFile,overwrite);
                    item.VerifiedSha256 = verified;
                    committed=true;
                    item.TotalBytes=actual;
                    item.IsLengthUnknown=false;
                    item.Progress=100;
                    item.Status=DownloadStatus.Completed;
                }
                _logger.LogDownloadEvent(item,"دانلود بدون حجم اولیه تکمیل شد",new{FinalPath=finalFile,Size=actual});
                NotifyCompleted(item);
                return true;
            }
            catch(Exception ex) when((ex is OperationCanceledException or IOException or HttpRequestException)&&(stop.IsCancellationRequested||IsStopped(item))){return false;}
            finally
            {
                 try{if(stageOwned&&stage!=null && File.Exists(stage))File.Delete(stage);}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){_logger.LogWarning("پاک‌سازی موقت مقصد انجام نشد: "+ex.GetType().Name);}
                try{if(tempOwned&&File.Exists(tempFile))File.Delete(tempFile);}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){_logger.LogWarning("پاک‌سازی موقت انجام نشد: "+ex.GetType().Name);}
                if(!committed){item.TotalBytes=0;item.DownloadedBytes=0;item.Progress=0;item.IsLengthUnknown=true;}
            }
        }

        private async Task DownloadPartAsync(DownloadItem item, DownloadPart part, string tempFile, Action<int> record, System.Collections.Concurrent.ConcurrentBag<string> currentDownloadErrors, CancellationToken stop)
        {
            if (stop.IsCancellationRequested || IsStopped(item) || part.Status == PartStatus.Completed) return;
            part.Status = PartStatus.Downloading;
            
            PooledHttpClient pooledClient = null;
            try
            {
                if (!Uri.TryCreate(item.Url, UriKind.Absolute, out Uri uri))
                {
                    part.Status = PartStatus.Failed;
                    return;
                }

                // دریافت HttpClient از connection pool
                var host = uri.Host;
                var client = item.RemotePublicDownload ? H.Core.RemoteDownloadPolicy.Client : item.AuthorizedDirectVideo ? VideoDownloadSource.Client :
                    FileLinkInfo.EpisodeName(item.Url) != null ? FileLinkInfo.EpisodeClient :
                    (pooledClient = await _connectionPool.GetHttpClientAsync(host, stop)).Client;
                
                // ثبت فایل موقت برای پاک‌سازی
                _resourceManager.RegisterTempFile(tempFile);
                
                using var req = new HttpRequestMessage(HttpMethod.Get, uri);
                req.Headers.AcceptEncoding.ParseAdd("identity");
                long offset = part.Start + part.Downloaded;
                if (item.CanResume)
                {
                    req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(offset, part.End);
                    if (item.Validator != null) req.Headers.TryAddWithoutValidation("If-Range", item.Validator);
                }
                using var res = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, stop);
                if (item.AuthorizedDirectVideo) VideoDownloadSource.ValidateResponse(item, res);
                if (item.CanResume && (res.StatusCode is System.Net.HttpStatusCode.RequestedRangeNotSatisfiable or System.Net.HttpStatusCode.PreconditionFailed))
                    item.ValidatorInvalid = true;
                res.EnsureSuccessStatusCode();
                var range = res.Content.Headers.ContentRange;
                if (item.CanResume && (res.StatusCode != System.Net.HttpStatusCode.PartialContent ||
                    range?.Unit != "bytes" || range.From != offset || range.To != part.End || range.Length != item.TotalBytes ||
                    ChangedValidator(item, res) ||
                    res.Content.Headers.ContentEncoding.Any(e=>!e.Equals("identity", StringComparison.OrdinalIgnoreCase))))
                {
                    item.ValidatorInvalid = true;
                    throw new IOException("محتوای سرور یا محدوده درخواست تغییر کرد. دوباره تلاش کنید.");
                }
                if (!item.CanResume && res.StatusCode != System.Net.HttpStatusCode.OK)
                    throw new IOException("پاسخ دانلود کامل معتبر نیست.");
                long remaining = part.End - offset + 1;
                if (res.Content.Headers.ContentLength is long length && length != remaining)
                {
                    if (item.CanResume) item.ValidatorInvalid = true;
                    throw new IOException("طول بخش نادرست است.");
                }
                if (!item.CanResume && ChangedValidator(item, res))
                    throw new IOException("نسخه فایل از زمان بررسی تغییر کرده است.");
                var directory = Path.GetDirectoryName(tempFile);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                    Directory.CreateDirectory(directory);
                
                // استفاده از buffer pool برای بهتر بودن عملکرد
                using var fs = new FileStream(tempFile, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Write, 1, FileOptions.Asynchronous | FileOptions.RandomAccess);
                fs.Seek(part.Start + part.Downloaded, SeekOrigin.Begin);
                using var stream = await res.Content.ReadAsStreamAsync(stop);
                
                // استفاده از performance manager برای tracking
                using var performanceTracker = _resourceManager.GetResource<PerformanceManager>("PerformanceManager")?.StartTracking($"DownloadPart_{part.Index}");
                
                var buffer = new byte[65536];
                while (remaining > 0)
                {
                    if (item.Status is DownloadStatus.Paused or DownloadStatus.Stopped)
                    {
                        part.Status = PartStatus.Pending;
                        return;
                    }
                    using var idle = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    idle.CancelAfter(TimeSpan.FromSeconds(60));
                    int read;
                    try { read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), idle.Token); }
                    catch (OperationCanceledException) when (!stop.IsCancellationRequested)
                    { throw new IOException("خواندن بخش بیش از یک دقیقه متوقف شد."); }
                    if (read == 0) throw new EndOfStreamException("اتصال قبل از تکمیل بخش قطع شد.");
                    if(!await speedLimiter.WaitAsync(read,()=>Settings.GlobalSpeedLimitKiB*1024L,
                        ()=>item.Status is DownloadStatus.Paused or DownloadStatus.Stopped, stop))
                    {
                        part.Status=PartStatus.Pending;
                        return;
                    }
                    await fs.WriteAsync(buffer.AsMemory(0, read), stop);
                    remaining -= read;
                    part.Downloaded += read;
                    record(read);
                    if (part.Downloaded % 1048576 < read) SaveDownloads();
                }
                if (res.Content.Headers.ContentLength == null)
                {
                    using var end = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    end.CancelAfter(TimeSpan.FromSeconds(60));
                    if (await stream.ReadAsync(buffer.AsMemory(0, 1), end.Token) != 0)
                    {
                        item.ValidatorInvalid = true;
                        throw new IOException("بدنه بخش از محدوده اعلام شده بلندتر است.");
                    }
                }
                await fs.FlushAsync(stop);
                part.Status = PartStatus.Completed;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested || IsStopped(item))
            {
                part.Status = PartStatus.Pending;
            }
            catch (IOException ex)
            {
                part.Status = PartStatus.Failed;
                currentDownloadErrors.Add($"خطا در نوشتن فایل (بخش {part.Index}): {ex.Message}");
                pooledClient?.ReportError();
            }
            catch (Exception ex)
            {
                part.Status = PartStatus.Failed;
                currentDownloadErrors.Add($"خطای غیرمنتظره در دانلود بخش {part.Index}: {ex.Message}");
                pooledClient?.ReportError();
            }
            finally
            {
                // بازگرداندن HttpClient به pool
                if (pooledClient != null)
                {
                    _connectionPool.ReturnHttpClient(pooledClient);
                }
            }
        }

        public void PauseDownload(DownloadItem item)
        {
            lock(item)
            {
                if(item.Status==DownloadStatus.Completed)return;
                item.Status=item.CanResume?DownloadStatus.Paused:DownloadStatus.Stopped;
                if(running.TryGetValue(item,out var transfer))
                    try{transfer.Cancel();}catch(ObjectDisposedException){}
            }
            
            // ذخیره فوری وضعیت دانلود
            SaveDownloads();
        }

        public static async Task ResumeDownload(DownloadItem item)
        {
            var manager = MainWindow.Me?.manager;
            if (manager == null) return;
            
            // تغییر وضعیت به در حال دانلود
            item.Status = DownloadStatus.Downloading;
            
            // شروع مجدد دانلود
            await manager.StartDownloadAsync(item);
        }
        
        // متدهای نمایش پیام
        private static void ShowErrorMessage(string message, string title)
        {
            try
            {
                // استفاده از Dispatcher برای نمایش پیام در UI thread
                System.Windows.Application.Current?.Dispatcher?.Invoke(() =>
                {
                    CustomMessageBox.Show(message, title, CustomMessageBoxType.Error);
                });
            }
            catch
            {
                // در صورت عدم دسترسی به UI، پیام را در کنسول نمایش دهید
                Console.WriteLine($"خطا: {title} - {message}");
            }
        }
        
        private static void ShowSuccessMessage(string message, string title)
        {
            try
            {
                // استفاده از Dispatcher برای نمایش پیام در UI thread
                System.Windows.Application.Current?.Dispatcher?.Invoke(() =>
                {
                    CustomMessageBox.Show(message, title, CustomMessageBoxType.Success);
                });
            }
            catch
            {
                // در صورت عدم دسترسی به UI، پیام را در کنسول نمایش دهید
                Console.WriteLine($"موفقیت: {title} - {message}");
            }
        }
        private static void NotifyCompleted(DownloadItem item)
        {
            try
            {
                // استفاده از Dispatcher برای نمایش پیام در UI thread
                System.Windows.Application.Current?.Dispatcher?.Invoke(() =>
                {
                    CompletionFeedback.Notify(item, CompletionFeedback.Play, CompletDialog.Show);
                });
            }
            catch
            {
                // در صورت عدم دسترسی به UI، پیام را در کنسول نمایش دهید
                if (Settings.ShowFinishWindow) ShowSuccessMessage($"دانلود فایل '{item.FileName}' با موفقیت تکمیل شد.", "دانلود موفق");
            }
        }
        private static void ShowWarningMessage(string message, string title)
        {
            try
            {
                // استفاده از Dispatcher برای نمایش پیام در UI thread
                System.Windows.Application.Current?.Dispatcher?.Invoke(() =>
                {
                    CustomMessageBox.Show(message, title, CustomMessageBoxType.Warning);
                });
            }
            catch
            {
                // در صورت عدم دسترسی به UI، پیام را در کنسول نمایش دهید
                Console.WriteLine($"هشدار: {title} - {message}");
            }
        }
        
        private void ShowDownloadErrorSummary(DownloadItem item, System.Collections.Concurrent.ConcurrentBag<string> currentDownloadErrors)
        {
            if (currentDownloadErrors.Count == 0) return;
            
            try
            {
                // استفاده از Dispatcher برای نمایش پیام در UI thread
                System.Windows.Application.Current?.Dispatcher?.Invoke(() =>
                {
                    var mainMessage = $"خطا در دانلود فایل '{item.FileName}'";
                    var details = string.Join("\n", currentDownloadErrors);
                    
                    CustomMessageBox.Show(mainMessage, "خطای دانلود", CustomMessageBoxType.Error, details);
                });
            }
            catch
            {
                // در صورت عدم دسترسی به UI، پیام را در کنسول نمایش دهید
                Console.WriteLine($"خطای دانلود: {item.FileName}");
                foreach (var error in currentDownloadErrors)
                {
                    Console.WriteLine($"  - {error}");
                }
            }
        }
        
        // متدهای آماری برای Plugin API Server
        public int GetActiveDownloadsCount()
        {
            return Downloads?.Count(d => d.Status == DownloadStatus.Downloading || d.Status == DownloadStatus.Pending) ?? 0;
        }
        
        public int GetTotalDownloadsCount()
        {
            return Downloads?.Count ?? 0;
        }
        
        public int GetCompletedDownloadsCount()
        {
            return Downloads?.Count(d => d.Status == DownloadStatus.Completed) ?? 0;
        }
        
        public int GetFailedDownloadsCount()
        {
            return Downloads?.Count(d => d.Status == DownloadStatus.Failed || d.Status == DownloadStatus.Stopped) ?? 0;
        }
        
        public long GetTotalBytesDownloaded()
        {
            return Downloads?.Where(d => d.Status == DownloadStatus.Completed)
                           .Sum(d => d.TotalBytes) ?? 0;
        }
        
        public double GetAverageDownloadSpeed()
        {
            var activeDownloads = Downloads?.Where(d => d.Status == DownloadStatus.Downloading).ToList();
            if (activeDownloads == null || !activeDownloads.Any())
                return 0;
            
            var speeds = activeDownloads
                .Where(d => !string.IsNullOrEmpty(d.Speed) && d.Speed != "-")
                .Select(d =>
                {
                    var speedText = d.Speed.Replace(" KB/s", "").Replace(" MB/s", "").Replace(" GB/s", "");
                    if (double.TryParse(speedText, out var speed))
                    {
                        if (d.Speed.Contains("MB/s"))
                            return speed * 1024; // Convert to KB/s
                        if (d.Speed.Contains("GB/s"))
                            return speed * 1024 * 1024; // Convert to KB/s
                        return speed;
                    }
                    return 0.0;
                });
            
            return speeds.Any() ? Math.Round(speeds.Average(), 1) : 0;
        }

        /// <summary>
        /// مدیریت فشار حافظه
        /// </summary>
        private async void OnMemoryPressureDetected(object sender, MemoryPressureEventArgs e)
        {
            _logger.LogWarning($"فشار حافظه تشخیص داده شد: {e.Level} - {e.CurrentMemoryUsage / (1024 * 1024)} MB");
            
            if (e.Level == MemoryPressureLevel.Critical)
            {
                // توقف دانلودهای جدید تا کاهش فشار حافظه
                _logger.LogWarning("به دلیل فشار حافظه بحرانی، دانلودهای جدید موقتاً متوقف می‌شوند");
                
                // اجرای پاک‌سازی فوری
                await _resourceManager.ForceCleanupAsync();
                await _memoryMonitor.PerformCleanupAsync();
            }
        }

        /// <summary>
        /// مدیریت نشت حافظه احتمالی
        /// </summary>
        private void OnPotentialMemoryLeakDetected(object sender, MemoryLeakEventArgs e)
        {
            _logger.LogError($"نشت حافظه احتمالی: {e.MemoryIncreaseRate / (1024 * 1024):F2} MB/min در {e.TimeSpan.TotalMinutes:F1} دقیقه");
            
            // اجرای پاک‌سازی اضطراری
            Task.Run(async () =>
            {
                await _resourceManager.ForceCleanupAsync();
                await _memoryMonitor.PerformCleanupAsync();
            });
        }

        /// <summary>
        /// دریافت آمار مدیریت منابع
        /// </summary>
        public ResourceManagementStatistics GetResourceStatistics()
        {
            return new ResourceManagementStatistics
            {
                ConnectionPoolStats = _connectionPool?.GetStatistics(),
                ResourceStats = _resourceManager?.GetStatistics(),
                MemoryStats = _memoryMonitor?.GetStatistics()
            };
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                
                try
                {
                    _logger.LogInfo("شروع dispose کردن DownloadManager");
                    
                    // توقف تایمر
                    scheduleTimer?.Stop();
                    scheduleTimer?.Dispose();
                    
                    // dispose کردن semaphore
                    downloadSemaphore?.Dispose();
                    
                    // dispose کردن مدیران منابع
                    _connectionPool?.Dispose();
                    _resourceManager?.Dispose();
                    _memoryMonitor?.Dispose();
                    
                    _logger.LogInfo("DownloadManager با موفقیت dispose شد");
                }
                catch (Exception ex)
                {
                    _logger.LogError("خطا در dispose کردن DownloadManager", ex);
                }
            }
        }
    }

    /// <summary>
    /// آمار مدیریت منابع
    /// </summary>
    public class ResourceManagementStatistics
    {
        public ConnectionPoolStatistics ConnectionPoolStats { get; set; }
        public ResourceStatistics ResourceStats { get; set; }
        public MemoryStatistics MemoryStats { get; set; }
    }
}
