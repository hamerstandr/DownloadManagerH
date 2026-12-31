using System.Collections.ObjectModel;
using System.Windows;
using Microsoft.Win32;
using System.IO;
using System.Reflection;
using System.Windows.Input;
using System.Linq;
using System.Windows.Controls;
using System.ComponentModel;
using DownloadManagerH.Windows.Dialog;
using DownloadManagerH.Models;
using DownloadManagerH;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shell;
using System;

using System.Collections.Generic;

namespace DownloadManagerH.Windows
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window, INotifyPropertyChanged
    {
        //public DownloadManager Getmanager() { return (DownloadManager)DataContext; }
        internal readonly Models.DownloadManager manager;
        private CompanionStatus.Publisher? statusPublisher;
        private readonly ObservableCollection<DownloadItem> downloadList;
        private NativeMessagingHost? nativeMessagingHost;
        private DownloadListener? browserBridge; private bool browserBridgeStarting;
        internal bool BrowserBridgeActive => browserBridge != null;
        internal async System.Threading.Tasks.Task StartBrowserBridgeAsync()
        {
            if (browserBridge != null || browserBridgeStarting) return; browserBridgeStarting=true;
            var next = new DownloadListener(manager, 24680, "127.0.0.1");
            try { await next.StartAsync(); browserBridge = next; Settings.BrowserBridgeEnabled=true; Settings.Save(); }
            catch { next.Dispose(); throw; } finally { browserBridgeStarting=false; }
        }
        internal void StopBrowserBridge(bool disablePreference=false) { browserBridge?.Dispose(); browserBridge = null; if(disablePreference){Settings.BrowserBridgeEnabled=false;Settings.Save();} }
        private readonly ClipboardMonitor clipboardMonitor;
        public ObservableCollection<GroupMenuItem> GroupMenuItems { get; set; } = new ObservableCollection<GroupMenuItem>();
        public int DownloadCount => manager.DownloadCount;
        public double AverageSpeed => manager.AverageSpeed;
        public List<DownloadItem> Downloads => manager.Downloads;

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged(string name)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        public MainWindow() : this(false) { }

        internal MainWindow(bool isolated)
        {
            manager = isolated ? new(Models.Logging.LoggerFactory.CreateMemoryLogger()) : new();
            InitializeComponent();
            H.UI.Glass.Attach(this,false);
            Title = "H Suite  ·  " + Title;
            Me = this;
            manager.LoadDownloads();
            downloadList = new ObservableCollection<DownloadItem>(manager.Downloads);
            dgDownloads.ItemsSource = downloadList;
            CollectionViewSource.GetDefaultView(downloadList).Filter = MatchesQueueView;
            if (!isolated)
            {
                var lifetime = new System.Threading.CancellationTokenSource();
                Closed += (_, _) => lifetime.Cancel();
                _ = H.Core.Bus.Listen(false, command =>
                {
                    bool accepted = false;
                    foreach (var item in downloadList.ToArray())
                    {
                        if (command == H.Core.ActionCode.PauseQueue && item.Status == DownloadStatus.Downloading && item.CanResume)
                        {
                            manager.PauseDownload(item);
                            accepted = true;
                        }
                        else if (command == H.Core.ActionCode.ResumeQueue && item.Status == DownloadStatus.Paused && item.CanResume)
                        {
                            _ = ResumeFromSuiteAsync(item);
                            accepted = true;
                        }
                    }
                    return accepted;
                }, lifetime.Token);
                statusPublisher = new CompanionStatus.Publisher("download-manager", () => downloadList.Count);
                // A same-user named pipe returns a bounded snapshot of managed completed
                // rows only. The Center asks for it after explicit desktop opt-in.
                var completedBridge = new H.Core.ManagedDownloadPipe(async cancel =>
                    await Dispatcher.InvokeAsync(() => downloadList
                        .Where(item => item.Status == DownloadStatus.Completed && item.TotalBytes > 0 &&
                            item.TotalBytes == item.DownloadedBytes &&
                            H.Core.ManagedDownloadPipe.ValidName(item.FileName) &&
                            !string.IsNullOrWhiteSpace(item.SavePath) && Path.IsPathFullyQualified(item.SavePath))
                        .Select(item => new H.Core.ManagedDownloadEntry(item.FileName,item.TotalBytes,Path.Combine(item.SavePath,item.FileName)))
                        .Take(H.Core.ManagedDownloadPipe.MaxEntries).ToArray(),
                        System.Windows.Threading.DispatcherPriority.Background,cancel).Task);
                Closed += (_,_) => completedBridge.Dispose();
                var downloadCenterBridge=new H.Core.DownloadCenterPipe(async(q,ct)=>
                    await Dispatcher.InvokeAsync(()=>HandleCenterDownload(q,ct),System.Windows.Threading.DispatcherPriority.Background,ct).Task);
                Closed += (_,_)=>downloadCenterBridge.Dispose();
            }

            // اضافه کردن event handlers
            manager.DownloadAdded += Manager_DownloadAdded;
            manager.DownloadRemoved += Manager_DownloadRemoved;
            manager.DownloadUpdated += Manager_DownloadUpdated;

            RefreshList();
            //add event dgDownloads
            //dgDownloads.MouseDoubleClick += DgDownloads_MouseDoubleClick;
            //dgDownloads.KeyDown += DgDownloads_KeyDown;
            //dgDownloads.LoadingRow += DgDownloads_LoadingRow; // برای مقداردهی سرعت
            //addon
            RefreshList();
            RefreshGroupMenuItems(); // عملی و داینامیک
            this.DataContext = this;
            if (!isolated) this.Closing += MainWindow_Closing;
            // Taskbar thumbnails never act on an unselected or ineligible transfer.
            var taskbarTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(750) };
            taskbarTimer.Tick += (_, _) => { RefreshTaskbar(); RefreshQueueIfNeeded(); };
            Loaded += (_, _) => { RefreshTaskbar(); RefreshQueueIfNeeded(); taskbarTimer.Start(); };
            Closed += (_, _) => taskbarTimer.Stop();
            
            // راه‌اندازی Native Messaging Host
            // Do not start a stdio native host inside the normal desktop UI.
            
            // مانیتور کلیپ‌بورد
            clipboardMonitor = new ClipboardMonitor();
            clipboardMonitor.IsEnabled = Settings.MonitorClipboard;
            clipboardMonitor.NewUrlFound += ClipboardMonitor_NewUrlFound;
            if (Settings.MonitorClipboard)
                clipboardMonitor.Start();
            Loaded += async (_,_) =>
            {
                if(Settings.BrowserBridgeEnabled)
                    try { await StartBrowserBridgeAsync(); }
                    catch(Exception ex) { System.Diagnostics.Debug.WriteLine("Local download bridge startup failed: "+ex.GetType().Name); }
            };
            
        }

        private string currentQueueFilter = "all";
        private string currentQueueSearch = "";
        private string currentQueueCategory = "all";
        private string? currentQueueGroup;
        private bool railSync;
        private string lastQueueSignature = "";
        private bool MatchesQueueView(object value) => value is DownloadItem item &&
            QueuePresentation.Matches(item, currentQueueFilter, currentQueueSearch, currentQueueCategory, currentQueueGroup);
        private void QueueView_Changed(object sender, RoutedEventArgs e)
        {
            if (downloadList == null || queueFilter == null || queueSearch == null) return;
            currentQueueFilter = (queueFilter.SelectedItem as ComboBoxItem)?.Tag as string ?? "all";
            currentQueueSearch = queueSearch.Text.Trim();
            if(!railSync && queueStatusRail!=null) { railSync=true; queueStatusRail.SelectedItem=queueStatusRail.Items.OfType<ListBoxItem>().FirstOrDefault(i=>Equals(i.Tag,currentQueueFilter)); railSync=false; }
            lastQueueSignature = "";
            RefreshQueueIfNeeded(true);
        }
        private void QueueStatusRail_Changed(object sender, SelectionChangedEventArgs e)
        {
            if(downloadList==null || queueFilter==null || railSync || queueStatusRail.SelectedItem is not ListBoxItem it) return;
            queueFilter.SelectedItem=queueFilter.Items.OfType<ComboBoxItem>().FirstOrDefault(i=>Equals(i.Tag,it.Tag));
        }
        private void QueueCategoryRail_Changed(object sender, SelectionChangedEventArgs e)
        {
            if(downloadList==null || queueCategoryRail.SelectedItem is not ListBoxItem it) return;
            currentQueueCategory=it.Tag as string ?? "all"; RefreshQueueIfNeeded(true);
        }
        private void QueueGroup_Changed(object sender, SelectionChangedEventArgs e)
        {
            if(downloadList==null || railSync) return;
            currentQueueGroup=(queueGroupPicker.SelectedItem as QueuePresentation.GroupFilter)?.Name;
            RefreshQueueIfNeeded(true);
        }
        private void RefreshRail()
        {
            var categories = new Dictionary<string, int>();
            var statuses = new Dictionary<DownloadStatus, int>();
            foreach (var item in downloadList)
            {
                var category = QueuePresentation.Category(item.FileName);
                categories[category] = categories.GetValueOrDefault(category) + 1;
                var status = item.Status;
                statuses[status] = statuses.GetValueOrDefault(status) + 1;
            }
            void Count(string key, int value)
            {
                if (FindName(key) is TextBlock label) label.Text = value.ToString(CultureInfo.CurrentCulture);
            }
            Count("status_all", downloadList.Count);
            Count("status_active", statuses.GetValueOrDefault(DownloadStatus.Downloading));
            Count("status_waiting", statuses.GetValueOrDefault(DownloadStatus.Pending));
            Count("status_paused", statuses.GetValueOrDefault(DownloadStatus.Paused) + statuses.GetValueOrDefault(DownloadStatus.Stopped));
            Count("status_complete", statuses.GetValueOrDefault(DownloadStatus.Completed));
            Count("status_failed", statuses.GetValueOrDefault(DownloadStatus.Failed));
            Count("category_all", downloadList.Count);
            foreach (var key in new[]{"video","audio","document","app","archive","image","other"})
                Count("category_" + key, categories.GetValueOrDefault(key));

            var groups = QueuePresentation.Groups(downloadList, GroupMenuItems.Select(g => g.GroupName));
            if (queueGroupPicker != null && !queueGroupPicker.Items.Cast<object>().SequenceEqual(groups))
            {
                railSync = true;
                try
                {
                    var selected = groups.FirstOrDefault(g => g.Name == currentQueueGroup) ?? groups[0];
                    currentQueueGroup = selected.Name;
                    queueGroupPicker.ItemsSource = groups;
                    queueGroupPicker.SelectedItem = selected;
                }
                finally { railSync = false; }
            }
            if(bridgeState!=null) bridgeState.Text=BrowserBridgeActive?"اتصال محلی مرورگر: فعال":"اتصال محلی مرورگر: غیرفعال";
        }
        private void RefreshConnectionDetails()
        {
            if (connectionPanel?.IsExpanded != true || connectionTab?.IsSelected != true) return;
            var transfer = dgDownloads.SelectedItem as DownloadItem;
            connectionHost.Text = QueuePresentation.DisplayHost(transfer?.Url);
            var count = transfer?.Parts?.Count ?? 0;
            connectionParts.Text = transfer == null ? "یک دانلود انتخاب کنید" :
                count > 0 ? $"تعداد بخش‌های فایل: {count}" : "اطلاعات بخش‌ها در دسترس نیست";
        }

        private void RefreshQueueIfNeeded(bool force = false)
        {
            if (downloadList == null || queueSummary == null) return;
            RefreshRail();
            RefreshConnectionDetails();
            var shown = downloadList.Where(MatchesQueueView).ToArray();
            var active = shown.Count(d => d.Status == DownloadStatus.Downloading);
            queueSummary.Text = $"{shown.Length} فایل • {active} فعال";
            // Refresh only when the set of filtered items changes; avoid selection loss on progress ticks.
            var signature = string.Join("|", shown.Select(d => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(d)));
            if (!force && signature == lastQueueSignature) return;
            lastQueueSignature = signature;
            var view = CollectionViewSource.GetDefaultView(downloadList);
            if (view == null) return;
            var selected = dgDownloads.SelectedItem;
            view.Refresh();
            if (selected is DownloadItem item && shown.Contains(item)) dgDownloads.SelectedItem = item;
        }
        private void TaskbarSelection_Changed(object sender, SelectionChangedEventArgs e) { RefreshTaskbar(); RefreshConnectionDetails(); }
        private void TaskbarAdd_Click(object sender, EventArgs e) => btnAdd_Click(sender, new RoutedEventArgs());
        private void TaskbarPause_Click(object sender, EventArgs e)
        {
            if (dgDownloads.SelectedItem is DownloadItem { Status: DownloadStatus.Downloading, CanResume: true })
                btnPause_Click(sender, new RoutedEventArgs());
        }
        private void TaskbarResume_Click(object sender, EventArgs e)
        {
            if (dgDownloads.SelectedItem is DownloadItem { Status: DownloadStatus.Paused, CanResume: true })
                btnResume_Click(sender, new RoutedEventArgs());
        }
        private void RefreshTaskbar()
        {
            if (TaskbarItemInfo == null || downloadList == null || dgDownloads == null) return;
            var state = QueuePresentation.Taskbar(downloadList, dgDownloads.SelectedItem as DownloadItem);
            TaskbarItemInfo.ThumbButtonInfos[1].IsEnabled = state.CanPause;
            TaskbarItemInfo.ThumbButtonInfos[2].IsEnabled = state.CanResume;
            TaskbarItemInfo.ProgressValue = state.Progress;
            TaskbarItemInfo.ProgressState = state.State;
        }
        private void MainWindow_Closing(object? sender, CancelEventArgs e)
        {
            // Hide to tray instead of closing
            e.Cancel = true;
            this.Hide();
        }

        private void DgDownloads_LoadingRow(object sender, System.Windows.Controls.DataGridRowEventArgs e)
        {
            if (e.Row.Item is DownloadItem item)
            {
                // مقداردهی سرعت (در صورت نیاز)
                if (item.Status == DownloadStatus.Downloading)
                {
                    // فرض بر این است که DownloadManager مقدار سرعت را به‌روزرسانی می‌کند
                    // اگر نه، اینجا می‌توانید مقداردهی تستی انجام دهید
                    if (string.IsNullOrEmpty(item.Speed))
                        item.Speed = "0 KB/s";
                }
                else
                {
                    item.Speed = "-";
                }
            }
        }
        private static void ShowDownloadDetailsWindowDialog(DownloadItem item)
        {
            if (item.Status != DownloadStatus.Completed)
            {
                //item.ParallelParts=3;
                // اگر دانلود کامل شده است، نمایش جزئیات
                var win = new DownloadDetailsWindow(item);
                win.ShowDialog();
            }
            else// if (item.Status == DownloadStatus.Failed)
            {
                // اگر دانلود شکست خورده است، نمایش جزئیات و امکان شروع مجدد
                var retryWin = new CompletDialog(item);
                retryWin.ShowDialog();
            }
        }
        private void DgDownloads_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (dgDownloads.SelectedItem is DownloadItem item)
            {
                ShowDownloadDetailsWindowDialog(item);


            }
        }

        private void DgDownloads_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && dgDownloads.SelectedItem is DownloadItem item)
            {
                ShowDownloadDetailsWindowDialog(item);
            }
        }

        private void btnAdd_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new InputDialog();
            if (dialog.ShowDialog() == true)
            {
                var item = new DownloadItem
                {
                    Url = dialog.Url,
                    FileName = dialog.FileName,
                    SavePath = dialog.SavePath,
                    Group = dialog.Group,
                    Status = DownloadStatus.Pending,
                    ScheduledTime = dialog.ScheduledTime,
                    ExpectedSha256 = dialog.ExpectedSha256,
                    Speed = "-",
                    ParallelParts=Settings.ParallelParts
                };
                AddDownloadWithGroupSync(item);
                
                // اگر کاربر دکمه شروع را زده باشد، دانلود را شروع کن و به پنجره جزئیات برو
                if (dialog.ShouldStartDownload)
                {
                    _= manager.StartDownloadAsync(item);
                    dgDownloads.Items.Refresh();
                    OnPropertyChanged(nameof(AverageSpeed));
                    
                    // نمایش پنجره جزئیات دانلود
                    var detailsWindow = new DownloadDetailsWindow(item);
                    detailsWindow.Show();
                }
                // دیالوگ خودکار بسته شده است (ShowDialog منتظر مانده بود تا DialogResult تنظیم شود)
            }
        }

        private void btnVideo_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new VideoDownloadDialog(manager.GetGroups(), Settings.DefaultDownloadPath,
                Settings.ParallelParts, BrowserBridgeActive) { Owner = this };
            if (dialog.ShowDialog() != true || dialog.Item is not DownloadItem item) return;
            AddDownloadWithGroupSync(item);
            RefreshList();
            if (dialog.ShouldStartDownload)
            {
                _ = manager.StartDownloadAsync(item);
                new DownloadDetailsWindow(item).Show();
            }
        }

        private void DgDownloads_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            if (dgDownloads.SelectedItem is DownloadItem item)
            {
                // Use semantic menu names; inserting actions must not change the enabled state of
                // Retry, Remove, Open folder/file or other existing commands.
                var menuItems=dgDownloads.ContextMenu.Items.OfType<MenuItem>().ToArray();
                var menuStart=menuItems.First(m=>m.Name=="menuStart");
                var menuPause=menuItems.First(m=>m.Name=="menuPause");
                var menuResume=menuItems.First(m=>m.Name=="menuResume");
                var menuOpenFolder=menuItems.First(m=>m.Name=="menuOpenFolder");
                var menuOpenFile=menuItems.First(m=>m.Name=="menuOpenFile");
                menuItems.First(m=>m.Name=="menuRemove").IsEnabled=true;
                menuItems.First(m=>m.Name=="menuDetails").IsEnabled=true;
                menuItems.First(m=>m.Name=="menuChangeGroup").IsEnabled=true;
                menuItems.First(m=>m.Name=="menuManageGroups").IsEnabled=true;

                bool canStart = item.Status == DownloadStatus.Pending || item.Status == DownloadStatus.Stopped || item.Status == DownloadStatus.Failed;
                bool canPause = item.Status == DownloadStatus.Downloading;
                bool canResume = item.Status == DownloadStatus.Paused;
                bool isCompleted = item.Status == DownloadStatus.Completed;

                menuStart.IsEnabled = canStart;
                menuPause.IsEnabled = canPause;
                menuResume.IsEnabled = canResume;
                menuOpenFolder.IsEnabled = isCompleted || !string.IsNullOrWhiteSpace(item.SavePath);
                menuOpenFile.IsEnabled = isCompleted;
                menuItems.First(m=>m.Name=="menuOpenWith").IsEnabled=isCompleted;
                menuItems.First(m=>m.Name=="menuOpenPlayer").IsEnabled=MediaPlayerHandoff.IsEligibleName(item);
                menuItems.First(m=>m.Name=="menuRetry").IsEnabled=item.Status is DownloadStatus.Failed or DownloadStatus.Completed;
            }
            else
            {
                // No item selected, disable all
                foreach (var menuItem in dgDownloads.ContextMenu.Items.OfType<MenuItem>())
                {
                    menuItem.IsEnabled = false;
                }
            }
        }

        private void btnRemove_Click(object sender, RoutedEventArgs e)
        {
            if (dgDownloads.SelectedItem is DownloadItem item)
            {
                manager.RemoveDownload(item);
                downloadList.Remove(item);
                manager.SaveDownloads();
                OnPropertyChanged(nameof(DownloadCount));
                OnPropertyChanged(nameof(AverageSpeed));
            }
        }

        private async void btnStart_Click(object sender, RoutedEventArgs e)
        {
            if (dgDownloads.SelectedItem is DownloadItem item)
            {
                var win = new DownloadDetailsWindow(item);
                win.Show();
                var success = await manager.StartDownloadAsync(item);
                dgDownloads.Items.Refresh();
                OnPropertyChanged(nameof(AverageSpeed));
                
                // پیام‌های خطا و موفقیت قبلاً در DownloadManager نمایش داده شده‌اند
            }
        }

        private void btnPause_Click(object sender, RoutedEventArgs e)
        {
            if (dgDownloads.SelectedItem is DownloadItem item)
            {
                if (!item.CanResume)
                {
                    var result = CustomMessageBox.Show("این دانلود قابل توقف نیست و در صورت توقف باید از ابتدا شروع شود. آیا مطمئن هستید؟", "توقف دانلود", CustomMessageBoxType.YesNo);
                    if (result != CustomMessageBoxResult.Yes) return;
                }
                manager.PauseDownload(item);
                dgDownloads.Items.Refresh();
                // حذف SaveDownloads تکراری چون در PauseDownload انجام شده
                OnPropertyChanged(nameof(AverageSpeed));
            }
        }

        private async System.Threading.Tasks.Task ResumeFromSuiteAsync(DownloadItem item)
        {
            try { await Models.DownloadManager.ResumeDownload(item); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.GetType().Name); }
        }

        private void btnResume_Click(object sender, RoutedEventArgs e)
        {
            if (dgDownloads.SelectedItem is DownloadItem item)
            {
                Models.DownloadManager.ResumeDownload(item);
                dgDownloads.Items.Refresh();
                manager.SaveDownloads();
            }
        }

        private async void btnToggleDownload_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.DataContext is DownloadItem item)
            {
                switch (item.Status)
                {
                    case DownloadStatus.Pending:
                    case DownloadStatus.Stopped:
                        var win = new DownloadDetailsWindow(item);
                        win.Show();
                        var success = await manager.StartDownloadAsync(item);
                        dgDownloads.Items.Refresh();
                        OnPropertyChanged(nameof(AverageSpeed));
                        break;
                        
                    case DownloadStatus.Downloading:
                        if (!item.CanResume)
                        {
                            var result = CustomMessageBox.Show("این دانلود قابل توقف نیست و در صورت توقف باید از ابتدا شروع شود. آیا مطمئن هستید؟", "توقف دانلود", CustomMessageBoxType.YesNo);
                            if (result != CustomMessageBoxResult.Yes) return;
                        }
                        manager.PauseDownload(item);
                        dgDownloads.Items.Refresh();
                        // حذف SaveDownloads تکراری چون در PauseDownload انجام شده
                        OnPropertyChanged(nameof(AverageSpeed));
                        break;
                        
                    case DownloadStatus.Paused:
                        Models.DownloadManager.ResumeDownload(item);
                        dgDownloads.Items.Refresh();
                        manager.SaveDownloads();
                        break;
                        
                    case DownloadStatus.Failed:
                        var retryWin = new DownloadDetailsWindow(item);
                        retryWin.Show();
                        var retrySuccess = await manager.StartDownloadAsync(item);
                        dgDownloads.Items.Refresh();
                        OnPropertyChanged(nameof(AverageSpeed));
                        break;
                }
            }
        }

        private void btnExport_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog { Filter = "JSON Files (*.json)|*.json" };
            if (dialog.ShowDialog() == true)
            {
                File.WriteAllText(dialog.FileName, System.Text.Json.JsonSerializer.Serialize(manager.Downloads));
                CustomMessageBox.Show("لیست دانلودها با موفقیت ذخیره شد.", "ذخیره", CustomMessageBoxType.OK);
            }
        }

        private void btnImport_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Filter = "JSON Files (*.json)|*.json" };
            if (dialog.ShowDialog() == true)
            {
                var json = File.ReadAllText(dialog.FileName);
                var list = System.Text.Json.JsonSerializer.Deserialize<System.Collections.Generic.List<DownloadItem>>(json);
                if (list != null)
                {
                    foreach (var item in list)
                    {
                        manager.AddDownload(item);
                        downloadList.Add(item);
                    }
                    manager.SaveDownloads();
                    dgDownloads.Items.Refresh();
                    CustomMessageBox.Show("لیست دانلودها با موفقیت وارد شد.", "واردسازی", CustomMessageBoxType.OK);
                }
            }
        }

        private void btnStartup_Click(object sender, RoutedEventArgs e)
        {
            var exePath = Environment.ProcessPath ?? throw new InvalidOperationException("نمی‌توان مسیر فایل اجرایی برنامه را تشخیص داد.");
            if (!StartupHelper.IsInStartup())
            {
                StartupHelper.AddToStartup(exePath);
                CustomMessageBox.Show("برنامه به استارتاپ ویندوز اضافه شد.", "استارتاپ", CustomMessageBoxType.OK);
            }
            else
            {
                StartupHelper.RemoveFromStartup();
                CustomMessageBox.Show("برنامه از استارتاپ ویندوز حذف شد.", "استارتاپ", CustomMessageBoxType.OK);
            }
        }

        private void btnSettings_Click(object sender, RoutedEventArgs e)
        {
            var win = new SettingsWindow();
            if (win.ShowDialog() == true)
            {
                // بروزرسانی Semaphore برای دانلود همزمان
                RefreshList();
                //manager = new DownloadManager();
                //manager.LoadDownloads();
                //downloadList = new ObservableCollection<DownloadItem>(manager.Downloads);
                //dgDownloads.ItemsSource = downloadList;
            }
        }

        private void btnHelp_Click(object sender, RoutedEventArgs e)
        {
            string help = "راهنمای استفاده از دانلود منجر حامد 🚀\n\n" +
                "۱. افزودن دانلود: روی دکمه ➕ کلیک کنید و لینک را وارد نمایید.\n" +
                "۲. شروع/توقف دانلود: از دکمه‌های ▶️ و ⏸️ استفاده کنید.\n" +
                "۳. مدیریت گروه‌ها: از منوی 🗂️ استفاده کنید.\n" +
                "۴. تنظیمات: از منوی ⚙️ برای شخصی‌سازی برنامه استفاده کنید.\n" +
                "🧩 افزونه مرورگر: پس از نصب، روی هر لینک راست‌کلیک و گزینه 'ارسال به دانلود منجر حامد 🚀' را انتخاب کنید.\n" +
                "💡 برای دریافت راهنمای بیشتر، به README.md مراجعه کنید.";
            CustomMessageBox.Show(help, "راهنمای برنامه", CustomMessageBoxType.OK);
        }

        private void btnResourceTest_Click(object sender, RoutedEventArgs e)
        {
            var testWindow = new ResourceTestWindow();
            testWindow.ShowDialog();
        }

        private void RefreshGroupMenuItems()
        {
            GroupMenuItems.Clear();
            // Load groups from groups.json
            var groupsFile = "groups.json";
            if (File.Exists(groupsFile))
            {
                var json = File.ReadAllText(groupsFile);
                var groups = System.Text.Json.JsonSerializer.Deserialize<System.Collections.Generic.List<GroupManagerWindow.DownloadGroup>>(json);
                if (groups != null)
                {
                    foreach (var g in groups)
                    {
                        // Pick an emoji/color for each group (for demo: blue/green/...) based on index or color)
                        string emoji = "🟦";
                        if (g.Color == "#333" || g.Color == "#0000ff") emoji = "🟦";
                        else if (g.Color == "#4caf50" || g.Color == "#00ff00") emoji = "🟩";
                        else if (g.Color == "#ffeb3b" || g.Color == "#ffff00") emoji = "🟨";
                        else if (g.Color == "#f44336" || g.Color == "#ff0000") emoji = "🟥";
                        else emoji = "🟪";
                        GroupMenuItems.Add(new GroupMenuItem {
                            GroupName = g.Name,
                            DisplayName = $"{emoji} {g.Name}",
                            ToolTip = $"انتقال به {g.Name}"
                        });
                    }
                }
            }
        }

        private void MenuGroupManager_Click(object sender, RoutedEventArgs e)
        {
            var win = new GroupManagerWindow();
            win.ShowDialog();
            RefreshGroupMenuItems();
        }

        private void MenuChangeGroup_Click(object sender, RoutedEventArgs e)
        {
            if (dgDownloads.SelectedItem is DownloadItem item && sender is MenuItem mi && mi.DataContext is GroupMenuItem group)
            {
                string oldGroup = item.Group ?? "پیش‌فرض";
                string newGroup = group.GroupName;
                if (oldGroup == newGroup) return;
                item.Group = newGroup;
                manager.SaveDownloads();

                // همگام‌سازی با groups.json
                var groupsFile = "groups.json";
                List<GroupManagerWindow.DownloadGroup> groups = new();
                if (File.Exists(groupsFile))
                {
                    var json = File.ReadAllText(groupsFile);
                    groups = System.Text.Json.JsonSerializer.Deserialize<List<GroupManagerWindow.DownloadGroup>>(json) ?? new();
                }
                // حذف از گروه قبلی
                var oldGroupObj = groups.FirstOrDefault(g => g.Name == oldGroup);
                oldGroupObj?.Downloads.RemoveAll(d => d.Url == item.Url);
                // افزودن به گروه جدید
                var newGroupObj = groups.FirstOrDefault(g => g.Name == newGroup);
                if (newGroupObj == null)
                {
                    newGroupObj = new GroupManagerWindow.DownloadGroup { Name = newGroup };
                    groups.Add(newGroupObj);
                }
                if (newGroupObj.Downloads.All(d => d.Url != item.Url))
                    newGroupObj.Downloads.Add(item);
                File.WriteAllText(groupsFile, System.Text.Json.JsonSerializer.Serialize(groups));

                // به‌روزرسانی UI
                dgDownloads.Items.Refresh();
            }
        }

        private void MenuDetails_Click(object sender, RoutedEventArgs e)
        {
            if (dgDownloads.SelectedItem is DownloadItem item)
            {
                ShowDownloadDetailsWindowDialog(item);
            }
        }
        private void MenuOpenFolder_Click(object sender, RoutedEventArgs e)
        {
            if (dgDownloads.SelectedItem is DownloadItem item)
            {
                if (!string.IsNullOrWhiteSpace(item.SavePath) && Directory.Exists(item.SavePath))
                    System.Diagnostics.Process.Start("explorer.exe", item.SavePath);
            }
        }

        private void MenuOpenPlayer_Click(object sender, RoutedEventArgs e)
        {
            if(dgDownloads.SelectedItem is DownloadItem item && !MediaPlayerHandoff.TryOpen(item,out var message))
                CustomMessageBox.Show(message,"پخش‌کنندهٔ H",CustomMessageBoxType.OK);
        }

        private void MenuOpenFile_Click(object sender, RoutedEventArgs e)
        {
            if (dgDownloads.SelectedItem is DownloadItem item)
            {
                var file = System.IO.Path.Combine(item.SavePath, item.FileName);
                if (System.IO.File.Exists(file))
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = true });
            }
        }
        private void MenuOpenWith_Click(object sender, RoutedEventArgs e)
        {
            if (dgDownloads.SelectedItem is DownloadItem item)
            {
                var file = System.IO.Path.Combine(item.SavePath, item.FileName);
                if (System.IO.File.Exists(file))
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("rundll32.exe", $"shell32.dll,OpenAs_RunDLL {file}") { UseShellExecute = true });
            }
        }

        private async void MenuRetry_Click(object sender, RoutedEventArgs e)
        {
            if (dgDownloads.SelectedItem is DownloadItem item)
            {
                if (item.Status != DownloadStatus.Failed && item.Status != DownloadStatus.Completed)
                {
                    CustomMessageBox.Show("این گزینه فقط برای دانلودهای ناموفق یا تکمیل شده کاربرد دارد.", "دانلود مجدد", CustomMessageBoxType.OK);
                    return;
                }

                var result = CustomMessageBox.Show($"آیا می‌خواهید دانلود \"{item.FileName}\" را مجدداً شروع کنید؟", "دانلود مجدد", CustomMessageBoxType.YesNo);
                if (result != CustomMessageBoxResult.Yes) return;

                // ریست کردن وضعیت دانلود
                item.Progress = 0;
                item.DownloadedBytes = 0;
                item.Speed = "";
                item.RetryCount = 0;
                item.LastRetryTime = null;
                item.Status = DownloadStatus.Pending;

                // شروع مجدد دانلود
                var win = new DownloadDetailsWindow(item);
                win.Show();
                var success = await manager.StartDownloadAsync(item);
                dgDownloads.Items.Refresh();
                OnPropertyChanged(nameof(AverageSpeed));
            }
        }

        private void MenuExit_Click(object sender, RoutedEventArgs e)
        {
            var result = CustomMessageBox.Show("آیا مطمئن هستید که می‌خواهید برنامه را ببندید؟", "خروج", CustomMessageBoxType.OKCancel);
            if (result == CustomMessageBoxResult.OK)
            {
                Application.Current.Shutdown();
            }
        }

        /// <summary>
        /// مقداردهی اولیه Native Messaging Host
        /// </summary>
        private async void InitializeNativeMessaging()
        {
            try
            {
                var logger = DownloadManagerH.Models.Logging.LoggerFactory.GetDefaultLogger();
                
                // ایجاد Native Messaging Host
                var host = new NativeMessagingHost(manager, logger);
                
                // ثبت event handlers
                host.MessageReceived += OnNativeMessageReceived;
                host.ConnectionStateChanged += OnNativeMessagingConnectionStateChanged;
                host.ErrorOccurred += OnNativeMessagingError;
                
                // شروع Native Messaging Host
                await host.StartAsync();
                
                // ذخیره reference برای استفاده بعدی
                this.nativeMessagingHost = host;
                
                logger.LogInfo("Native Messaging Host initialized and started in MainWindow");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"خطا در راه‌اندازی Native Messaging Host: {ex.Message}");
                // در صورت خطا، برنامه همچنان کار می‌کند
            }
        }

        /// <summary>
        /// مدیریت پیام‌های دریافتی از Native Messaging
        /// </summary>
        private void OnNativeMessageReceived(object? sender, NativeMessageEventArgs e)
        {
            try
            {
                var logger = DownloadManagerH.Models.Logging.LoggerFactory.GetDefaultLogger();
                logger.LogInfo($"Native message received: {e.Message.Type} from {e.Browser}");
                
                // نمایش اعلان در UI thread
                Dispatcher.Invoke(() =>
                {
                    try
                    {
                        switch (e.Message.Type?.ToLower())
                        {
                            case "adddownload":
                                ShowNotification("دانلود منجر حامد", $"درخواست دانلود جدید از {e.Browser}", false);
                                RefreshList(); // بروزرسانی لیست دانلودها
                                break;
                                
                            case "interceptdownload":
                                ShowNotification("دانلود منجر حامد", $"دانلود هدایت شده از {e.Browser}", false);
                                RefreshList();
                                break;
                        }
                    }
                    catch (Exception ex)
                    {
                        logger.LogError("Error handling native message in UI", ex);
                    }
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"خطا در پردازش پیام Native Messaging: {ex.Message}");
            }
        }

        /// <summary>
        /// مدیریت تغییر وضعیت اتصال Native Messaging
        /// </summary>
        private void OnNativeMessagingConnectionStateChanged(object? sender, ConnectionStateEventArgs e)
        {
            try
            {
                var logger = DownloadManagerH.Models.Logging.LoggerFactory.GetDefaultLogger();
                logger.LogInfo($"Native Messaging connection state changed: {e.IsConnected} ({e.Browser}) - {e.Message}");
                
                Dispatcher.Invoke(() =>
                {
                    if (e.IsConnected)
                    {
                        ShowNotification("Native Messaging", $"اتصال برقرار شد با {e.Browser}", false);
                    }
                    else
                    {
                        ShowNotification("Native Messaging", $"اتصال قطع شد از {e.Browser}", true);
                    }
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"خطا در مدیریت تغییر وضعیت اتصال: {ex.Message}");
            }
        }

        /// <summary>
        /// مدیریت خطاهای Native Messaging
        /// </summary>
        private void OnNativeMessagingError(object? sender, NativeMessagingErrorEventArgs e)
        {
            try
            {
                var logger = DownloadManagerH.Models.Logging.LoggerFactory.GetDefaultLogger();
                logger.LogError($"Native Messaging error ({e.ErrorType}): {e.Message}", e.Exception);
                
                Dispatcher.Invoke(() =>
                {
                    ShowNotification("خطای Native Messaging", e.Message, true);
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"خطا در مدیریت خطای Native Messaging: {ex.Message}");
            }
        }

        /// <summary>
        /// نمایش اعلان به کاربر
        /// </summary>
        private void ShowNotification(string title, string message, bool isError)
        {
            try
            {
                CustomMessageBox.Show(message, title, isError ? CustomMessageBoxType.Error : CustomMessageBoxType.Success);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"خطا در نمایش اعلان: {ex.Message}");
            }
        }

        protected override void OnClosed(System.EventArgs e)
        {
            try
            {
                // توقف Native Messaging Host
                nativeMessagingHost?.StopAsync().Wait(5000);
                nativeMessagingHost?.Dispose();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"خطا در توقف Native Messaging Host: {ex.Message}");
            }
            
            StopBrowserBridge();
            clipboardMonitor?.Stop();
            manager.SaveDownloads();
            manager.Dispose(); // Proper disposal of resources
            statusPublisher?.Dispose();
            base.OnClosed(e);
        }

        private void ClipboardMonitor_NewUrlFound(string text)
        {
            Dispatcher.Invoke(() =>
            {
                var known = manager.Downloads.Select(item => item.Url).ToHashSet(StringComparer.Ordinal);
                var urls = text.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
                    .Where(url => !known.Contains(url)).ToList();
                if (urls.Count == 0) return;
                
                if (urls.Count == 1)
                {
                    //برسی وجود لینک در لیست دانلود
                    if (manager == null) return;
                    if (manager.Downloads.FindIndex(i => i.Url==urls[0])!=-1)
                    {
                        //MessageBox.Show("خطا : فایل وجود دارد");
                        return;
                    }
                    if (Settings.AddDownloadsDirectly)
                    {
                        var item = new DownloadItem
                        {
                            Url = urls[0],
                            FileName = System.IO.Path.GetFileName(new Uri(urls[0]).AbsolutePath),
                            SavePath = Settings.DefaultDownloadPath,
                            Status = DownloadStatus.Pending,
                            Speed = "-",
                            ParallelParts=Settings.ParallelParts
                        };
                        AddDownloadWithGroupSync(item);
                        CustomMessageBox.Show("لینک جدید از کلیپ‌بورد به لیست دانلودها اضافه شد!", "افزودن دانلود", CustomMessageBoxType.Success);
                    }
                    else
                    {
                        var dialog = new Windows.Dialog.InputDialog(suggestClipboard: false);
                        dialog.txtUrl.Text = urls[0];
                        dialog.txtFileName.Text = System.IO.Path.GetFileName(new Uri(urls[0]).AbsolutePath);
                        dialog.txtSavePath.Text = Settings.DefaultDownloadPath;
                        if (dialog.ShowDialog() == true)
                        {
                            var item = new DownloadItem
                            {
                                Url = dialog.Url,
                                FileName = dialog.FileName,
                                SavePath = dialog.SavePath,
                                Group = dialog.Group, ScheduledTime = dialog.ScheduledTime,
                                ExpectedSha256 = dialog.ExpectedSha256,
                                Status = DownloadStatus.Pending,
                                Speed = "-",
                                ParallelParts=Settings.ParallelParts
                            };
                            AddDownloadWithGroupSync(item); if(dialog.ShouldStartDownload) _ = manager.StartDownloadAsync(item);
                            CustomMessageBox.Show("دانلود جدید از کلیپ‌بورد اضافه شد!", "افزودن دانلود", CustomMessageBoxType.Success);
                        }
                    }
                }
                else if (urls.Count > 1)
                {
                    var groups = manager.GetGroups().ToList();
                    if (!groups.Contains("پیش‌فرض")) groups.Insert(0, "پیش‌فرض");
                    var dialog = new BulkAddDialog(urls, groups, Settings.DefaultDownloadPath);
                    if (dialog.ShowDialog() == true)
                    {
                        var selected = dialog.GetSelectedLinks();
                        foreach (var link in selected)
                        {
                            var item = new DownloadItem
                            {
                                Url = link.Url,
                                FileName = System.IO.Path.GetFileName(new Uri(link.Url).AbsolutePath),
                                SavePath = dialog.SavePath,
                                Group = dialog.SelectedGroup,
                                Status = DownloadStatus.Pending,
                                Speed = "-",
                                ParallelParts=Settings.ParallelParts
                            };
                            AddDownloadWithGroupSync(item); if(dialog.ShouldStartDownloads) _ = manager.StartDownloadAsync(item);
                        }
                        CustomMessageBox.Show($"{selected.Count} دانلود جدید از کلیپ‌بورد اضافه شد!", "افزودن گروهی", CustomMessageBoxType.Success);
                    }
                }
                else
                {
                    CustomMessageBox.Show("هیچ لینک معتبری در کلیپ‌بورد یافت نشد!", "خطا", CustomMessageBoxType.Error);
                }
                if (urls.Count>0)
                    RefreshList();
            });
        }

        /// <summary>
        /// افزودن دانلود جدید به لیست اصلی و گروه مربوطه (در groups.json)
        /// </summary>
        private void AddDownloadWithGroupSync(DownloadItem item)
        {
            
            
            // افزودن به لیست اصلی
            manager.AddDownload(item); // Manager_DownloadAdded updates downloadList.
            manager.SaveDownloads();
            OnPropertyChanged(nameof(DownloadCount));
            OnPropertyChanged(nameof(AverageSpeed));

            // افزودن به گروه مربوطه در groups.json
            var groupsFile = "groups.json";
            List<GroupManagerWindow.DownloadGroup> groups = new();
            if (File.Exists(groupsFile))
            {
                var json = File.ReadAllText(groupsFile);
                groups = System.Text.Json.JsonSerializer.Deserialize<List<GroupManagerWindow.DownloadGroup>>(json) ?? new();
            }
            var group = groups.FirstOrDefault(g => g.Name == (item.Group ?? "پیش‌فرض"));
            if (group == null)
            {
                group = new GroupManagerWindow.DownloadGroup { Name = item.Group ?? "پیش‌فرض" };
                groups.Add(group);
            }
            if (group.Downloads.All(d => d.Url != item.Url))
                group.Downloads.Add(item);
            File.WriteAllText(groupsFile, System.Text.Json.JsonSerializer.Serialize(groups));
        }

        public void EnableClipboardMonitor(bool enable)
        {
            clipboardMonitor.IsEnabled = enable;
            if (enable)
                clipboardMonitor.Start();
            else
                clipboardMonitor.Stop();
        }
        internal static MainWindow? Me;
        public Models.DownloadManager DownloadManager => manager;
        private void Manager_DownloadAdded(object? sender, DownloadItem item)
        {
            Dispatcher.Invoke(() =>
            {
                if (!downloadList.Contains(item))
                    downloadList.Add(item);
                OnPropertyChanged(nameof(DownloadCount));
                OnPropertyChanged(nameof(AverageSpeed));
                RefreshGroupMenuItems();
            });
        }

        private void Manager_DownloadRemoved(object? sender, DownloadItem item)
        {
            Dispatcher.Invoke(() =>
            {
                downloadList.Remove(item);
                OnPropertyChanged(nameof(DownloadCount));
                OnPropertyChanged(nameof(AverageSpeed));
                RefreshGroupMenuItems();
            });
        }

        private void Manager_DownloadUpdated(object? sender, DownloadItem item)
        {
            Dispatcher.Invoke(() =>
            {
                var index = downloadList.IndexOf(item);
                if (index >= 0)
                {
                    downloadList[index] = item;
                }
                OnPropertyChanged(nameof(AverageSpeed));
                RefreshGroupMenuItems();
            });
        }

        internal void RefreshList()
        {
            Dispatcher.Invoke(() =>
            {
                downloadList.Clear();
                foreach (var item in manager.Downloads)
                {
                    downloadList.Add(item);
                }
                OnPropertyChanged(nameof(DownloadCount));
                OnPropertyChanged(nameof(AverageSpeed));
                RefreshGroupMenuItems();
            });
        }
    }

    
}

