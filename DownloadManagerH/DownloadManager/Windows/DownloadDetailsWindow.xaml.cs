using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using System;
using DownloadManagerH.Windows;
using DownloadManagerH.Models;
using System.Diagnostics;
using DownloadManagerH.Windows.Dialog;

namespace DownloadManagerH.Windows
{
    public partial class DownloadDetailsWindow : Window
    {
        private readonly DownloadItem _item;
        private readonly DispatcherTimer _timer;
        private DispatcherTimer? _autoCloseTimer;
        public DownloadDetailsWindow(DownloadItem item)
        {
            InitializeComponent();
            closeOnCompletion.IsChecked = Settings.CloseProgressOnFinish;
            this.Title = $"جزئیات دانلود · {item.FileName}";
            _item = item;
            this.DataContext = _item; // برای data binding
            txtFileName.Text = item.FileName;
            txtUrl.Text = item.Url;
            UpdateFields();
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (s, e) => UpdateFields();
            _timer.Start();
            Closed += (_, _) => { _timer.Stop(); _autoCloseTimer?.Stop(); };
            dgParts.ItemsSource = new ObservableCollection<DownloadPart>(item.Parts);
            System.ComponentModel.PropertyChangedEventManager.AddHandler(item, StatusChanged, nameof(item.Status));
        }

        private void StatusChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (!IsLoaded) return;
                UpdateFields();
                if (closeOnCompletion.IsChecked != true || _item.Status != DownloadStatus.Completed || _autoCloseTimer != null) return;
                _autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                _autoCloseTimer.Tick += (_, _) => { _autoCloseTimer.Stop(); if (closeOnCompletion.IsChecked == true && _item.Status == DownloadStatus.Completed) Close(); };
                _autoCloseTimer.Start();
            });
        }
        private void UpdateFields()
        {
            //_item.Progress = _item.TotalBytes / _item.DownloadedBytes * 100;
            txtTotalSize.Text = _item.IsLengthUnknown ? "نامشخص" : FormatSize(_item.TotalBytes);
            txtDownloadedSize.Text = FormatSize(_item.DownloadedBytes);
            txtSpeed.Text = _item.Status == DownloadStatus.Downloading ? _item.Speed : "—";
            txtRemaining.Text = _item.RemainingTime;
            mainProgress.Value = _item.Progress;
            mainProgress.ShowPercentage = !_item.IsLengthUnknown;

            //txtMainProgress.Text = $"پیشرفت کلی: {_item.Progress:F2}%";
            mainProgress.ToolTip = _item.IsLengthUnknown ? "اندازه نهایی نامشخص است" : $"پیشرفت: {_item.Progress:F2}%";
            dgParts.ItemsSource = new ObservableCollection<DownloadPart>(_item.Parts);
            
            txtCanPause.Text = _item.CanResume ? "بله" : "خیر";
            txtCanPause.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty,
                _item.CanResume ? "DmSuccess" : "DmWarnText");
        }
        private static string FormatSize(long bytes)
        {
            if (bytes >= 1024 * 1024 * 1024) return $"{bytes / (1024 * 1024 * 1024.0):F2} گیگابایت";
            if (bytes >= 1024 * 1024) return $"{bytes / (1024 * 1024.0):F2} مگابایت";
            if (bytes >= 1024) return $"{bytes / 1024.0:F2} کیلوبایت";
            return $"{bytes} بایت";
        }
        private void BtnClose_Click(object sender,RoutedEventArgs e) => Close(); private void BtnOpenFile_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrWhiteSpace(_item.SavePath) && !string.IsNullOrWhiteSpace(_item.FileName))
            {
                var file = System.IO.Path.Combine(_item.SavePath, _item.FileName);
                if (System.IO.File.Exists(file))
                    Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
            }
        }
        private void BtnOpenWith_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrWhiteSpace(_item.SavePath) && !string.IsNullOrWhiteSpace(_item.FileName))
            {
                var file = System.IO.Path.Combine(_item.SavePath, _item.FileName);
                if (System.IO.File.Exists(file))
                    Process.Start(new ProcessStartInfo("rundll32.exe", $"shell32.dll,OpenAs_RunDLL {file}") { UseShellExecute = true });
            }
        }
        private void BtnOpenFolder_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrWhiteSpace(_item.SavePath) && System.IO.Directory.Exists(_item.SavePath))
                Process.Start("explorer.exe", _item.SavePath);
        }

        private async void BtnToggleDownload_Click(object sender, RoutedEventArgs e)
        {
            var manager = MainWindow.Me?.manager;
            if (manager == null) return;

            switch (_item.Status)
            {
                case DownloadStatus.Pending:
                case DownloadStatus.Stopped:
                    var success = await manager.StartDownloadAsync(_item);
                    break;
                    
                case DownloadStatus.Downloading:
                    if (!_item.CanResume)
                    {
                        var result = CustomMessageBox.Show("این دانلود قابل توقف نیست و در صورت توقف باید از ابتدا شروع شود. آیا مطمئن هستید؟", "توقف دانلود", CustomMessageBoxType.YesNo);
                        if (result != CustomMessageBoxResult.Yes) return;
                    }
                    manager.PauseDownload(_item);
                    manager.SaveDownloads();
                    break;
                    
                case DownloadStatus.Paused:
                    _=Models.DownloadManager.ResumeDownload(_item);
                    manager.SaveDownloads();
                    break;
                    
                case DownloadStatus.Failed:
                    var retrySuccess = await manager.StartDownloadAsync(_item);
                    break;
            }
        }
    }
} 