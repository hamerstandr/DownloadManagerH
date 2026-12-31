using System.Windows;
using DownloadManagerH.Models;
using DownloadManagerH.Windows;
using DownloadManagerH.Windows.Dialog;
using System.Diagnostics;
using System.IO;
using System.Windows.Controls;
using DownloadManagerH.Models.Logging;
using DownloadManagerH.Controls;

namespace DownloadManagerH.Windows
{
    public partial class SettingsWindow : Window
    {
        public SettingsWindow()
        {
            InitializeComponent();
            prefShowProgressWindow.IsChecked = Settings.ShowProgressWindow;
            prefCloseProgressOnFinish.IsChecked = Settings.CloseProgressOnFinish;
            prefShowFinishWindow.IsChecked = Settings.ShowFinishWindow;
            prefPlayFinishSound.IsChecked = Settings.PlayFinishSound;
            prefFinishTone.SelectedIndex = Settings.FinishTone;
            prefExpandDownloadOptions.IsChecked = Settings.ExpandDownloadOptions;
            prefBulkSelectAll.IsChecked = Settings.BulkSelectAll;
            prefBulkStartAfterConfirm.IsChecked = Settings.BulkStartAfterConfirm;
            prefPreferredBrowser.SelectedIndex = Settings.PreferredBrowser;
            txtParts.Value = Settings.ParallelParts;
            numMaxConcurrent.Value = Settings.MaxConcurrentDownloadsLimit;
            numConcurrentDownloads.Value = Settings.CountConctionDownloads;

            toggleStartup.IsChecked = Settings.EnableStartup;
            toggleClipboard.IsChecked = Settings.MonitorClipboard;
            txtDefaultPath.Text = Settings.DefaultDownloadPath;
            
            // بارگذاری رنگ تم
            string themeColor = Settings.ThemeColor;
            if (!string.IsNullOrEmpty(themeColor))
            {
                colorPickerTheme.SetHexColor(themeColor);
            }
            
            numSpeedLimit.Value = Settings.GlobalSpeedLimitKiB; toggleAddDirect.IsChecked = Settings.AddDownloadsDirectly;


            
            // بارگذاری تنظیمات زبان
            rtlLayout.IsChecked=Settings.RightToLeftLayout;
            LoadLanguageSettings();
            RefreshBrowserVisual();
        }

        /// <summary>
        /// بارگذاری تنظیمات زبان
        /// </summary>
        private void LoadLanguageSettings()
        {
            // انتخاب زبان فعلی در ComboBox
            string currentLanguage = Settings.Language.ToLower();
            foreach (var item in cmbLanguage.Items)
            {
                if (item is ComboBoxItem comboItem && comboItem.Tag+"".ToLower() == currentLanguage)
                {
                    cmbLanguage.SelectedItem = comboItem;
                    break;
                }
            }
            
            // اگر هیچ زبانی انتخاب نشده بود، پیش‌فرض فارسی باشد
            if (cmbLanguage.SelectedItem == null)
            {
                foreach (var item in cmbLanguage.Items)
                {
                    if (item is ComboBoxItem comboItem && comboItem.Tag?.ToString() == "fa")
                    {
                        cmbLanguage.SelectedItem = comboItem;
                        break;
                    }
                }
            }
        }
        
        /// <summary>
        /// رویداد تغییر زبان
        /// </summary>
        private void CmbLanguage_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (cmbLanguage.SelectedItem is ComboBoxItem selectedLanguage)
            {
                string languageCode = selectedLanguage.Tag?.ToString() ?? "fa";
                Settings.Language = languageCode;
                
                // اعمال جهت متن بر اساس زبان
                this.FlowDirection = Settings.GetFlowDirection();
                
                // ذخیره فرهنگ برای کل برنامه
                var culture = Settings.GetCultureInfo();
                System.Threading.Thread.CurrentThread.CurrentCulture = culture;
                System.Threading.Thread.CurrentThread.CurrentUICulture = culture;
            }
        }

        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {

            Settings.ShowProgressWindow = prefShowProgressWindow.IsChecked == true;
            Settings.CloseProgressOnFinish = prefCloseProgressOnFinish.IsChecked == true;
            Settings.ShowFinishWindow = prefShowFinishWindow.IsChecked == true;
            Settings.PlayFinishSound = prefPlayFinishSound.IsChecked == true;
            Settings.FinishTone = Math.Clamp(prefFinishTone.SelectedIndex, 0, 2);
            Settings.ExpandDownloadOptions = prefExpandDownloadOptions.IsChecked == true;
            Settings.BulkSelectAll = prefBulkSelectAll.IsChecked == true;
            Settings.BulkStartAfterConfirm = prefBulkStartAfterConfirm.IsChecked == true;
            Settings.PreferredBrowser = Math.Clamp(prefPreferredBrowser.SelectedIndex, 0, 2);
            Settings.ParallelParts = txtParts.Value;
            Settings.MaxConcurrentDownloadsLimit = numMaxConcurrent.Value;
            Settings.CountConctionDownloads = numConcurrentDownloads.Value; Settings.GlobalSpeedLimitKiB = numSpeedLimit.Value;
            Settings.EnableStartup = toggleStartup.IsChecked == true;
            Settings.MonitorClipboard = toggleClipboard.IsChecked == true;
            Settings.DefaultDownloadPath = txtDefaultPath.Text;
            Settings.ThemeColor = colorPickerTheme.GetHexColor();
            Settings.AddDownloadsDirectly = toggleAddDirect.IsChecked == true;
            Settings.RightToLeftLayout=rtlLayout.IsChecked==true;
            Settings.Save();
            foreach(Window window in Application.Current.Windows)window.FlowDirection=Settings.GetFlowDirection();
            MainWindow.Me?.EnableClipboardMonitor(Settings.MonitorClipboard);
            DialogResult = true;
            StartupManager.SetStartup(Settings.EnableStartup);
            Close();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void PreviewTone_Click(object sender, RoutedEventArgs e) => CompletionFeedback.Play(prefFinishTone.SelectedIndex);
        private void RefreshExtension_Click(object sender, RoutedEventArgs e) => RefreshBrowserVisual();
        private void PreferredBrowser_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (browserWizard != null && prefPreferredBrowser.SelectedIndex >= 0)
                browserWizard.SelectedIndex = prefPreferredBrowser.SelectedIndex;
        }

        private void SettingsSearch_Changed(object sender, TextChangedEventArgs e)
        {
            if(SettingsDownload==null || SettingsAppearance==null || SettingsBrowser==null || SettingsTraffic==null || SettingsWindows==null || SettingsFinish==null || SettingsBulk==null || noSettingsResults==null) return;
            static string Normalize(string value) => value.Replace('ي','ی').Replace('ك','ک')
                .Replace("‌", "").Replace(" ", "").Trim();
            var query = Normalize(settingsSearch.Text);
            if (query.Length > 0) settingsNav.SelectedIndex = -1;
            bool found = false;
            void Filter(FrameworkElement section, string words)
            {
                bool match = query.Length == 0 || Normalize(words).Contains(query, StringComparison.OrdinalIgnoreCase);
                section.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
                found |= match;
            }
            Filter(SettingsDownload,"دانلود و سرعت تعداد بخش اتصال همزمان سقف مسیر ذخیره افزودن مستقیم پیش‌فرض محدودیت");
            Filter(SettingsWindows,"پنجره‌های دانلود جزئیات بستن خودکار پیشرفته افزودن نشانی شروع دستی");
            Filter(SettingsFinish,"تکمیل دانلود پنجره پایان اعلان پخش صدا آزمایش صوتی بوق ویندوز");
            Filter(SettingsBulk,"دانلود دسته‌ای گروهی انتخاب همه پیوندها تأیید شروع فوری صف");
            Filter(SettingsAppearance,"رفتار و ظاهر رنگ رابط کاربری زبان برنامه پایش کلیپ‌بورد جهت پنجره از راست به چپ اجرا هنگام راه‌اندازی ویندوز RTL LTR تم");
            Filter(SettingsBrowser,"مرورگر پیش‌فرض مرورگرها افزونه‌ها اتصال استاندارد کروم فایرفوکس اج Chrome Edge Firefox ثبت میزبان بومی شناسه پوشه نصب مجوز");
            Filter(SettingsTraffic,"پایش ترافیک پورت API TrafficWatch");
            if (query.Length > 0)
            {
                if (query.Contains("Firefox", StringComparison.OrdinalIgnoreCase) || query.Contains("فایرفوکس")) browserWizard.SelectedIndex = 2;
                else if (query.Contains("Edge", StringComparison.OrdinalIgnoreCase) || query == "اج") browserWizard.SelectedIndex = 1;
                else if (query.Contains("Chrome", StringComparison.OrdinalIgnoreCase) || query.Contains("کروم")) browserWizard.SelectedIndex = 0;
            }
            noSettingsResults.Visibility = found ? Visibility.Collapsed : Visibility.Visible;
            settingsScroll.ScrollToTop();
        }
        private void SettingsNav_Changed(object sender, SelectionChangedEventArgs e)
        {
            if(settingsScroll==null || settingsNav.SelectedItem is not ListBoxItem item) return;
            if(settingsSearch!=null && settingsSearch.Text.Length>0) settingsSearch.Clear();
            FrameworkElement? target=(item.Tag as string) switch { "download"=>SettingsDownload,"windows"=>SettingsWindows,"finish"=>SettingsFinish,"bulk"=>SettingsBulk,"appearance"=>SettingsAppearance,"browser"=>SettingsBrowser,"traffic"=>SettingsTraffic,_=>null };
            if(target==null)return;
            settingsScroll.UpdateLayout();
            var position=target.TranslatePoint(new Point(0,0),settingsScroll);
            settingsScroll.ScrollToVerticalOffset(Math.Max(0,settingsScroll.VerticalOffset+position.Y));
        }
        private void RefreshBrowserVisual()
        {
            if(BrowserState==null)return;
            BrowserState.Text=MainWindow.Me?.BrowserBridgeActive==true?"اتصال محلی فعال است":"اتصال محلی غیرفعال است";
            void Status(TextBlock label,string key)
            {
                try {label.Text=NativeBrowserRegistration.GetId(key)!=null?"میزبان ثبت شده":"ثبت نشده";}
                catch {label.Text="وضعیت نامشخص";}
            }
            Status(Browser_chrome,"chrome");Status(Browser_edge,"edge");Status(Browser_firefox,"firefox");
        }
        private void OpenConnectorFolder(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: string browser } || browser is not ("Chrome" or "Edge" or "Firefox")) return;
            var path = Path.Combine(AppContext.BaseDirectory, "Extensions", browser);
            if (!File.Exists(Path.Combine(path, "manifest.json")) || !File.Exists(Path.Combine(path, "bridge.js")))
            {
                CustomMessageBox.Show("فایل‌های افزونه کامل نیستند. پوشهٔ نصب برنامه را بررسی کنید.", "افزونهٔ مرورگر", CustomMessageBoxType.OK);
                return;
            }
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
            {
                CustomMessageBox.Show("پوشهٔ افزونه باز نشد. مسیر نصب و دسترسی خواندن را بررسی کنید.", "افزونهٔ مرورگر", CustomMessageBoxType.Warning);
            }
        }

        /// <summary>
        /// بررسی و نصب Native Messaging برای مرورگرها
        /// </summary>
        private async void BtnCheckNativeMessaging_Click(object sender, RoutedEventArgs e)
        {
            if (MainWindow.Me is not MainWindow mw) return;
            try
            {
                if (mw.BrowserBridgeActive)
                {
                    mw.StopBrowserBridge(true);
                    CustomMessageBox.Show("ارتباط افزونه متوقف شد.", "H Suite", CustomMessageBoxType.OK);
                }
                else
                {
                    await mw.StartBrowserBridgeAsync();
                    CustomMessageBox.Show("ارتباط محلی روی 127.0.0.1:24680 فعال شد. کلید را فقط در افزونهٔ H Suite وارد کنید.", "H Suite", CustomMessageBoxType.OK);
                }
            }
            catch (Exception ex) { CustomMessageBox.Show("اتصال محلی شروع نشد: " + ex.Message, "H Suite", CustomMessageBoxType.Error); }
            finally { RefreshBrowserVisual(); }
        }
        private async void BtnRegisterNativeBrowser_Click(object sender,RoutedEventArgs e)
        {
            if(sender is not Button { Tag: string browser } || MainWindow.Me is not MainWindow mw)return;
            try
            {
                string? previous=NativeBrowserRegistration.GetId(browser);
                if(previous!=null && CustomMessageBox.Show("اتصال استاندارد این مرورگر قبلاً ثبت شده است. می‌خواهید آن را قطع کنید؟","قطع اتصال",CustomMessageBoxType.YesNo)==CustomMessageBoxResult.Yes)
                {
                    NativeBrowserRegistration.Unregister(browser);
                    CustomMessageBox.Show("اتصال Native Messaging این مرورگر قطع شد.","مدیر دانلود",CustomMessageBoxType.Success);
                    return;
                }
                string id=browser=="firefox"?NativeBrowserRegistration.FirefoxId:CustomInputBox.Show(
                    "شناسهٔ ۳۲ حرفی همان افزونهٔ مدیر دانلود را از صفحهٔ مدیریت افزونه‌های مرورگر کپی کنید. فقط این شناسه اجازهٔ اتصال خواهد داشت.",
                    "شناسهٔ افزونه",previous??"").Trim();
                if(string.IsNullOrEmpty(id))return;
                if(!NativeBrowserRegistration.ValidId(browser,id)){CustomMessageBox.Show("شناسهٔ افزونه معتبر نیست.","مدیر دانلود",CustomMessageBoxType.Warning);return;}
                if(CustomMessageBox.Show($"اتصال استاندارد {browser} فقط برای شناسهٔ زیر ثبت شود؟\n{id}\nمجوز ارتباط بومی را در خود افزونه تأیید کنید. کوکی، تاریخچه و اطلاعات ورود منتقل نمی‌شوند.","ثبت اتصال استاندارد",CustomMessageBoxType.YesNo)!=CustomMessageBoxResult.Yes)return;
                NativeBrowserRegistration.Register(browser,id);
                if(!mw.BrowserBridgeActive)await mw.StartBrowserBridgeAsync();
                CustomMessageBox.Show("ثبت میزبان موفق بود. در پنل افزونه «اتصال استاندارد» را فعال و وضعیت اتصال را بررسی کنید.","مدیر دانلود",CustomMessageBoxType.Success);
            }catch(Exception ex)
            {
                CustomMessageBox.Show("ثبت اتصال انجام نشد. بسته کامل و شناسه افزونه را بررسی کنید.", "مدیر دانلود",CustomMessageBoxType.Error,ex.GetType().Name);
            }
            finally { RefreshBrowserVisual(); }
        }

        private void BtnCopyBrowserToken_Click(object sender, RoutedEventArgs e)
        {
            if (MainWindow.Me?.BrowserBridgeActive != true)
            {
                CustomMessageBox.Show("ابتدا ارتباط محلی را فعال کنید.", "H Suite", CustomMessageBoxType.OK);
                return;
            }
            Clipboard.SetText(Settings.PluginApiToken);
            CustomMessageBox.Show("کلید فقط در کلیپ‌بورد قرار گرفت؛ آن را فقط در تنظیمات افزونه وارد کنید.", "H Suite", CustomMessageBoxType.OK);
        }

        private void SettingsWindow_Loaded(object sender, RoutedEventArgs e)
        {
            // بارگذاری تنظیمات TrafficWatch
            chkTrafficWatch.IsChecked = Settings.EnableTrafficWatchIntegration;
            txtTrafficWatchPort.Text = Settings.TrafficWatchPort.ToString();
        }
    }
} 