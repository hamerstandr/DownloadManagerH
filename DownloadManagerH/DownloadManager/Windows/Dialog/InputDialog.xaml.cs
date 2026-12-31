using System.Windows;
using Microsoft.Win32;
using System.Globalization;
using System.Net.Http;
using System.Linq;
using System.Windows.Controls;
using System.IO;
using System.Collections.Generic;
using System;
using DownloadManagerH.Windows.Dialog;
using DownloadManagerH.Models;

namespace DownloadManagerH.Windows.Dialog
{
    public partial class InputDialog : Window
    {
        public string Url => txtUrl.Text;
        public string FileName => txtFileName.Text;
        public string SavePath => txtSavePath.Text;
        public string Group => cmbGroup.SelectedItem?.ToString() ?? "پیش‌فرض";
        public DateTime? ScheduledTime { get; private set; }
        public string ExpectedSha256 { get; private set; } = "";
        public bool ShouldStartDownload { get; private set; } = false;
        private List<string> groups = new List<string>();
        
        public InputDialog() : this(true) { }

        internal InputDialog(bool suggestClipboard)
        {
            InitializeComponent();
            advancedDownloadOptions.IsExpanded = Settings.ExpandDownloadOptions;
            txtUrl.TextChanged += (_, _) =>
            {
                inspection?.Cancel();
                LinkInfo.Visibility = Visibility.Collapsed;
            };
            Closed += (_, _) => inspection?.Cancel();
            var suggested=DateTime.Now.AddHours(1);
            scheduleDate.SelectedDate=suggested.Date;
            scheduleTime.Text=suggested.ToString("HH:mm",CultureInfo.InvariantCulture);
            this.Loaded+=(s, e) => { txtUrl.Focus();txtUrl.SelectAll(); };
            // مقداردهی گروه‌ها
            groups = LoadGroups();
            if (!groups.Contains("پیش‌فرض")) groups.Insert(0, "پیش‌فرض");
            cmbGroup.ItemsSource = groups;
            cmbGroup.SelectedIndex = 0;
            // مقداردهی مسیر پیش‌فرض
            txtSavePath.Text = Settings.DefaultDownloadPath;
            // بررسی کلیپ‌بورد
            string clipboard = "";
            if (suggestClipboard && Settings.MonitorClipboard)
            {
                try { clipboard = System.Windows.Clipboard.GetText(); }
                catch (System.Runtime.InteropServices.ExternalException) { /* Clipboard in use. */ }
            }
            if (!string.IsNullOrWhiteSpace(clipboard) && (clipboard.StartsWith("http://") || clipboard.StartsWith("https://")))
            {
                txtUrl.Text = clipboard;
                SetFileNameFromUrl(clipboard);
            }
            // رویداد تغییر آدرس برای مقداردهی نام فایل
            txtUrl.LostFocus += (s, e) =>
            {
                if (string.IsNullOrWhiteSpace(txtFileName.Text))
                    SetFileNameFromUrl(txtUrl.Text);
            };
        }
        
        private CancellationTokenSource? inspection;

        private async void InspectLink_Click(object sender, RoutedEventArgs e)
        {
            var url = Url.Trim();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            inspection = timeout;
            InspectLink.IsEnabled = false;
            LinkInfo.Visibility = Visibility.Visible;
            LinkInfo.Text = "در حال بررسی پاسخ سرور…";
            try
            {
                var info = await FileLinkInfo.InspectAsync(url, timeout.Token);
                if (Url.Trim() != url || LinkInfo.Visibility != Visibility.Visible) return;
                timeout.Token.ThrowIfCancellationRequested();
                var length = info.Bytes is long bytes ? $"{bytes:N0} بایت" : "حجم نامشخص";
                var support = info.Ranges ? "پشتیبانی از دریافت بخشی" : "دریافت یک‌جا";
                var host = info.Redirected ? "مقصد نهایی" : "میزبان";
                var name = string.IsNullOrEmpty(info.Name) ? "نام فایل نامشخص" : info.Name;
                LinkInfo.Text = $"{name} • {length}\n{host}: \u2066{info.Host}\u2069 • {support}";
                if ((string.IsNullOrWhiteSpace(FileName) || FileName is "file" or "download") && info.Name.Length > 0)
                    txtFileName.Text = MakeUniqueFileName(info.Name, SavePath);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or ArgumentException)
            {
                if (Url.Trim() != url || LinkInfo.Visibility != Visibility.Visible) return;
                LinkInfo.Text = "اطلاعات فایل در دسترس نیست. پیوند عمومی و زمان اعتبار آن را بررسی کنید.";
            }
            finally
            {
                inspection = null;
                InspectLink.IsEnabled = true;
            }
        }

        private void SetFileNameFromUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            
            try
            {
                if (!Uri.TryCreate(url, UriKind.Absolute, out Uri uri))
                {
                    txtFileName.Text = "file";
                    return;
                }
                
                var name = FileLinkInfo.EpisodeName(url) ?? Path.GetFileName(uri.AbsolutePath);
                var decoded = Uri.UnescapeDataString(name);
                if (H.Core.ManagedDownloadPipe.ValidName(decoded)) name = decoded;
                if (string.IsNullOrWhiteSpace(name)) name = "file";
                name = MakeUniqueFileName(name, txtSavePath.Text);
                txtFileName.Text = name;
            }
            catch
            {
                txtFileName.Text = "file";
            }
        }
        
        private string MakeUniqueFileName(string name, string folder)
        {
            if (string.IsNullOrWhiteSpace(folder)) folder = Settings.DefaultDownloadPath;
            var path = Path.Combine(folder, name);
            var ext = Path.GetExtension(name);
            var fileNameOnly = Path.GetFileNameWithoutExtension(name);
            int i = 1;
            while (File.Exists(path))
            {
                name = $"{fileNameOnly}({i}){ext}";
                path = Path.Combine(folder, name);
                i++;
            }
            return name;
        }
        
        private List<string> LoadGroups()
        {
            // Populate groups already defined in the manager without copying item metadata.
            var result = new HashSet<string>(StringComparer.Ordinal) { "پیش‌فرض" };
            if (MainWindow.Me?.manager is { } manager)
                foreach (var group in manager.GetGroups()) if (!string.IsNullOrWhiteSpace(group)) result.Add(group);
            try
            {
                if (File.Exists("groups.json"))
                {
                    using var document=System.Text.Json.JsonDocument.Parse(File.ReadAllText("groups.json"));
                    if(document.RootElement.ValueKind==System.Text.Json.JsonValueKind.Array)
                        foreach(var group in document.RootElement.EnumerateArray())
                            if(group.ValueKind==System.Text.Json.JsonValueKind.Object &&
                                group.TryGetProperty("Name",out var name) && name.ValueKind==System.Text.Json.JsonValueKind.String &&
                                !string.IsNullOrWhiteSpace(name.GetString()))result.Add(name.GetString()!);
                }
            }
            catch(IOException) { }
            catch(UnauthorizedAccessException) { }
            catch(System.Text.Json.JsonException) { }
            return result.ToList();
        }
        
        private void BtnStart_Click(object sender, RoutedEventArgs e)
        {
            if (ValidateInputs())
            {
                ShouldStartDownload = true;
                DialogResult = true;
                Close(); // بستن دیالوگ پس از تأیید
            }
        }
        
        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            if (ValidateInputs())
            {
                ShouldStartDownload = false;
                DialogResult = true;
                Close();
            }
        }
        
        private void BtnSchedule_Click(object sender,RoutedEventArgs e)
        {
            if(!DownloadSchedule.TryParseLocal(scheduleDate.SelectedDate,scheduleTime.Text,DateTime.Now,out var time))
            {
                CustomMessageBox.Show("تاریخ و ساعت آینده (مانند ۲۳:۳۰) را وارد کنید.", "زمان‌بندی", CustomMessageBoxType.OK);
                return;
            }
            if(!ValidateInputs())return;
            ScheduledTime=time;
            ShouldStartDownload=false;
            DialogResult=true;
            Close();
        }

        private bool ValidateInputs()
        {
            // اعتبارسنجی ورودی‌ها
            if (string.IsNullOrWhiteSpace(txtUrl.Text))
            {
                CustomMessageBox.Show("لطفاً آدرس دانلود را وارد کنید.", "خطا", CustomMessageBoxType.OK);
                txtUrl.Focus();
                return false;
            }
            
            if (!Uri.TryCreate(txtUrl.Text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            {
                CustomMessageBox.Show("آدرس وارد شده معتبر نیست. لطفاً یک آدرس کامل وارد کنید.", "خطا", CustomMessageBoxType.OK);
                txtUrl.Focus();
                return false;
            }
            
            if (string.IsNullOrWhiteSpace(txtFileName.Text))
            {
                CustomMessageBox.Show("لطفاً نام فایل را وارد کنید.", "خطا", CustomMessageBoxType.OK);
                txtFileName.Focus();
                return false;
            }
            
            if (string.IsNullOrWhiteSpace(txtSavePath.Text) || !Path.IsPathFullyQualified(txtSavePath.Text))
            {
                CustomMessageBox.Show("لطفاً مسیر ذخیره را انتخاب کنید.", "خطا", CustomMessageBoxType.OK);
                return false;
            }
            
            if (!FileIntegrity.TryNormalize(txtExpectedSha256.Text, out var expected))
            {
                CustomMessageBox.Show("هش مرجع SHA-256 باید دقیقاً ۶۴ رقم هگزادسیمال (۰–۹ و A–F) باشد یا خالی بماند.", "صحت فایل", CustomMessageBoxType.OK);
                txtExpectedSha256.Focus();
                return false;
            }
            ExpectedSha256 = expected;
            return true;
        }
        
        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
        
        private void BtnBrowse_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog();
            if (dialog.ShowDialog() == true)
            {
                txtSavePath.Text = Path.GetDirectoryName(dialog.FileName);
                if (string.IsNullOrWhiteSpace(txtFileName.Text))
                    txtFileName.Text = Path.GetFileName(dialog.FileName);
            }
        }
        
        private void BtnAddGroup_Click(object sender, RoutedEventArgs e)
        {
            var input = CustomInputBox.ShowInputBox("نام گروه جدید را وارد کنید:", "افزودن گروه جدید");
            if (!string.IsNullOrWhiteSpace(input) && !groups.Contains(input))
            {
                groups.Add(input);
                cmbGroup.ItemsSource = null;
                cmbGroup.ItemsSource = groups;
                cmbGroup.SelectedItem = input;
            }
        }
    }
} 