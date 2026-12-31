using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Linq;
using System.Text.Json;
using System.IO;
using System;
using DownloadManagerH.Models;
using DownloadManagerH.Windows;
using DownloadManagerH.Windows.Dialog;
using System.Windows.Controls.Primitives;

namespace DownloadManagerH.Windows
{
    public partial class GroupManagerWindow : Window
    {
        public class DownloadGroup
        {
            public string Name { get; set; } = "نام گروه";
            public string Color { get; set; } = "#000000";
            public int Concurrent { get; set; } = 1;
            public string ScheduleType { get; set; } = "زمان"; // "زمان"، "هفتگی"، "تاریخ و زمان"
            public string ScheduleTime { get; set; } = "00:00";// HH:mm
            public List<string> WeeklyDays { get; set; } = []; // e.g. ["ش", "ی", ...]
            public string WeeklyTime { get; set; } = "00:00"; // HH:mm
            public DateTime? ScheduleDate { get; set; }
            public string ScheduleDateTimeTime { get; set; } = "00:00";// HH:mm
            public List<DownloadItem> Downloads { get; set; } = new List<DownloadItem>();
        }
        private List<DownloadGroup> groups = new List<DownloadGroup>();
        private const string GroupsFile = "groups.json";
        private Models.DownloadManager manager;

        public GroupManagerWindow()
        {
            InitializeComponent();
            //var m=MainWindow.Me.manager;
            manager = ((MainWindow)Application.Current.MainWindow).manager;
            manager.DownloadAdded += Manager_DownloadAdded;
            manager.DownloadRemoved += Manager_DownloadRemoved;
            manager.DownloadUpdated += Manager_DownloadUpdated;
            LoadGroups();
        }

        private void Manager_DownloadAdded(object? sender, DownloadItem item)
        {
            Dispatcher.Invoke(() =>
            {
                {
                    var group = groups.FirstOrDefault(g => g.Name == DownloadSchedule.GroupKey(item.Group));
                    if (group != null && !group.Downloads.Contains(item))
                    {
                        group.Downloads.Add(item);
                        SaveGroups();
                        RefreshGroupList();
                    }
                }
            });
        }

        private void Manager_DownloadRemoved(object? sender, DownloadItem item)
        {
            Dispatcher.Invoke(() =>
            {
                var group = groups.FirstOrDefault(g => g.Downloads.Contains(item));
                if (group != null)
                {
                    group.Downloads.Remove(item);
                    SaveGroups();
                    RefreshGroupList();
                }
            });
        }

        private void Manager_DownloadUpdated(object? sender, DownloadItem item)
        {
            Dispatcher.Invoke(() =>
            {
                RefreshGroupList();
            });
        }

        private void RefreshGroupList()
        {
            if (lstGroups.SelectedItem is DownloadGroup group)
            {
                lstGroupDownloads.ItemsSource = null;
                lstGroupDownloads.ItemsSource = group.Downloads;
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            // حذف event handlers
            manager.DownloadAdded -= Manager_DownloadAdded;
            manager.DownloadRemoved -= Manager_DownloadRemoved;
            manager.DownloadUpdated -= Manager_DownloadUpdated;
        }
        private void SaveGroups()
        {
            var json = JsonSerializer.Serialize(groups);
            File.WriteAllText(GroupsFile, json);
        }
        private void LoadGroups()
        {
            if (File.Exists(GroupsFile))
            {
                var json = File.ReadAllText(GroupsFile);
                var loadedGroups = JsonSerializer.Deserialize<List<DownloadGroup>>(json) ?? new List<DownloadGroup>();
                // همسان‌سازی رفرنس DownloadItemها با لیست اصلی
                groups = loadedGroups;
            }
            else
            {
                groups = new List<DownloadGroup> {
                    new DownloadGroup { Name = "پیش‌فرض", Color = "#333", Concurrent = 2, ScheduleType = "زمان" }
                };
            }
            // The canonical queue owns current item membership. Keep only the persisted ordering
            // of actual members and include native/browser downloads missing from legacy group snapshots.
            foreach(var key in manager.Downloads.Select(d=>DownloadSchedule.GroupKey(d.Group)).Append("پیش‌فرض").Distinct())
                if(!groups.Any(g=>g.Name==key))groups.Add(new DownloadGroup{Name=key,Concurrent=1});
            foreach(var group in groups)
            {
                var actual=manager.Downloads.Where(d=>DownloadSchedule.GroupKey(d.Group)==group.Name).ToList();
                var ordered=new List<DownloadItem>();
                foreach(var saved in group.Downloads??new List<DownloadItem>())
                {
                    var item=actual.FirstOrDefault(d=>!ordered.Contains(d) &&
                        ((saved.TransferId!=Guid.Empty && d.TransferId==saved.TransferId) ||
                         (d.Url==saved.Url && d.FileName==saved.FileName && d.SavePath==saved.SavePath)));
                    if(item!=null)ordered.Add(item);
                }
                group.Downloads=ordered.Concat(actual.Where(d=>!ordered.Contains(d))).ToList();
            }
            lstGroups.ItemsSource = groups;
            lstGroups.SelectedIndex = 0;
        }
        private void ScheduleType_Checked(object sender, RoutedEventArgs e)
        {
            if (panelTime == null || panelWeekly == null || panelDateTime == null) return;
            if (rbScheduleTime.IsChecked == true)
            {
                panelTime.Visibility = Visibility.Visible;
                panelWeekly.Visibility = Visibility.Collapsed;
                panelDateTime.Visibility = Visibility.Collapsed;
            }
            else if (rbScheduleWeekly.IsChecked == true)
            {
                panelTime.Visibility = Visibility.Collapsed;
                panelWeekly.Visibility = Visibility.Visible;
                panelDateTime.Visibility = Visibility.Collapsed;
            }
            else if (rbScheduleDateTime.IsChecked == true)
            {
                panelTime.Visibility = Visibility.Collapsed;
                panelWeekly.Visibility = Visibility.Collapsed;
                panelDateTime.Visibility = Visibility.Visible;
            }
            else { panelTime.Visibility=Visibility.Collapsed; panelWeekly.Visibility=Visibility.Collapsed; panelDateTime.Visibility=Visibility.Collapsed; }
        }
        private void LstGroups_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (lstGroups.SelectedItem is DownloadGroup group)
            {
                // Update color picker
                colorPickerGroup.SetHexColor(group.Color);
                numGroupConcurrent.Value = group.Concurrent;
                txtGroupName.Text = group.Name;
                // Disable name editing for default group
                txtGroupName.IsEnabled = group.Name != "پیش‌فرض";
                // The default group may schedule its queue; only its protected name is fixed.
                panelGroupSettings.IsEnabled = true;
                // Schedule type
                if (group.ScheduleType == "زمان") rbScheduleTime.IsChecked = true;
                else if (group.ScheduleType == "هفتگی") rbScheduleWeekly.IsChecked = true;
                else if (group.ScheduleType == "تاریخ و زمان") rbScheduleDateTime.IsChecked = true;
                else rbNoSchedule.IsChecked=true;
                // Schedule values
                txtTime.Text = group.ScheduleTime;
                txtWeeklyTime.Text = group.WeeklyTime;
                dpDate.SelectedDate = group.ScheduleDate;
                txtDateTimeTime.Text = group.ScheduleDateTimeTime;
                // Set weekly days toggle state
                if (panelWeekly.Visibility == Visibility.Visible || group.WeeklyDays != null)
                {
                    var stackPanel = (StackPanel)panelWeekly.Children[1];
                    foreach (var child in stackPanel.Children)
                    {
                        if (child is ToggleButton btn)
                        {
                            var dayName = btn.Content?.ToString();
                            btn.IsChecked = !string.IsNullOrEmpty(dayName) && (group.WeeklyDays?.Contains(dayName) ?? false);
                        }
                    }
                }
                lstGroupDownloads.ItemsSource = group.Downloads;
                if(txtScheduleOutcome!=null)
                {
                    int count=manager.Downloads.Count(d=>DownloadSchedule.GroupKey(d.Group)==group.Name && d.Status==DownloadStatus.Pending && d.ScheduledBatchId.HasValue);
                    txtScheduleOutcome.Text=count==0?"هیچ نوبت گروهی ثبت نشده است.":$"{count} فایل منتظر دارای زمان‌بندی گروهی است.";
                }
                ApplyScheduleUI(group);
            }
        }
        private void ApplyScheduleUI(DownloadGroup group)
        {
            if (group.ScheduleType == "زمان")
            {
                panelTime.Visibility = Visibility.Visible;
                panelWeekly.Visibility = Visibility.Collapsed;
                panelDateTime.Visibility = Visibility.Collapsed;
            }
            else if (group.ScheduleType == "هفتگی")
            {
                panelTime.Visibility = Visibility.Collapsed;
                panelWeekly.Visibility = Visibility.Visible;
                panelDateTime.Visibility = Visibility.Collapsed;
            }
            else if (group.ScheduleType == "تاریخ و زمان")
            {
                panelTime.Visibility = Visibility.Collapsed;
                panelWeekly.Visibility = Visibility.Collapsed;
                panelDateTime.Visibility = Visibility.Visible;
            }
        }
        private void BtnAddGroup_Click(object sender, RoutedEventArgs e)
        {
            var input = CustomInputBox.ShowInputBox("نام گروه جدید را وارد کنید:", "افزودن گروه جدید");
            if (!string.IsNullOrWhiteSpace(input) && !groups.Any(g => g.Name == input))
            {
                var g = new DownloadGroup { Name = input };
                groups.Add(g);
                lstGroups.ItemsSource = null;
                lstGroups.ItemsSource = groups;
                lstGroups.SelectedItem = g;
                SaveGroups();
            }
        }
        private void BtnRenameGroup_Click(object sender, RoutedEventArgs e)
        {
            if (lstGroups.SelectedItem is DownloadGroup group)
            {
                var input = CustomInputBox.ShowInputBox("نام جدید گروه را وارد کنید:", "تغییر نام گروه", group.Name);
                if (!string.IsNullOrWhiteSpace(input) && !groups.Any(g => g.Name == input))
                {
                    if(group.Name=="پیش‌فرض"||!TryRenameGroup(group,input))return;
                    lstGroups.ItemsSource = null;
                    lstGroups.ItemsSource = groups;
                    lstGroups.SelectedItem = group;
                    SaveGroups();
                }
            }
        }
        private void BtnDeleteGroup_Click(object sender, RoutedEventArgs e)
        {
            if (lstGroups.SelectedItem is DownloadGroup group && group.Name != "پیش‌فرض")
            {
                var result = CustomMessageBox.ShowMessageBox($"آیا از حذف گروه '{group.Name}' مطمئن هستید؟", "حذف گروه", CustomMessageBoxType.YesNo);
                if (result == CustomMessageBoxResult.Yes)
                {
                    if(!TryMoveGroupMembers(manager.Downloads.Where(d=>DownloadSchedule.GroupKey(d.Group)==group.Name),"پیش‌فرض"))return;
                    var defaultGroup=groups.FirstOrDefault(g=>g.Name=="پیش‌فرض");
                    if(defaultGroup!=null)defaultGroup.Downloads=manager.Downloads.Where(d=>DownloadSchedule.GroupKey(d.Group)=="پیش‌فرض").ToList();
                    groups.Remove(group);
                    lstGroups.ItemsSource = null;
                    lstGroups.ItemsSource = groups;
                    lstGroups.SelectedIndex = 0;
                    SaveGroups();
                }
            }
        }
        private void BtnSaveGroupSettings_Click(object sender, RoutedEventArgs e)
        {
            if (lstGroups.SelectedItem is DownloadGroup group)
            {
                if(!TryRenameGroup(group,txtGroupName.Text))return;
                // Save color from color picker
                group.Color = colorPickerGroup.GetHexColor();
                group.Concurrent = numGroupConcurrent.Value;
                // Schedule type
                if (rbScheduleTime.IsChecked == true) group.ScheduleType = "زمان";
                else if (rbScheduleWeekly.IsChecked == true) group.ScheduleType = "هفتگی";
                else if (rbScheduleDateTime.IsChecked == true) group.ScheduleType = "تاریخ و زمان";
                else group.ScheduleType = "بدون زمان‌بندی";
                // Schedule values
                group.ScheduleTime = txtTime.Text;
                group.WeeklyTime = txtWeeklyTime.Text;
                group.ScheduleDate = dpDate.SelectedDate;
                group.ScheduleDateTimeTime = txtDateTimeTime.Text;
                // Get weekly days toggle state
                if (panelWeekly.Visibility == Visibility.Visible)
                {
                    var days = new List<string>();
                    foreach (var child in ((StackPanel)panelWeekly.Children[1]).Children)
                    {
                        if (child is ToggleButton btn && btn.IsChecked == true)
                        {
                            var c = btn.Content.ToString()+ "";
                            days.Add(c);
                        }
                    }
                    group.WeeklyDays = days;
                }
                CustomMessageBox.ShowMessageBox("تنظیمات گروه ذخیره شد.", "ذخیره", CustomMessageBoxType.OK);
                SaveGroups();
            }
        }
        private void BtnUpPriority_Click(object sender, RoutedEventArgs e)
        {
            if (lstGroups.SelectedItem is DownloadGroup group && lstGroupDownloads.SelectedItem is DownloadItem item)
            {
                int idx = group.Downloads.IndexOf(item);
                if (idx > 0)
                {
                    group.Downloads.RemoveAt(idx);
                    group.Downloads.Insert(idx - 1, item);
                    lstGroupDownloads.ItemsSource = null;
                    lstGroupDownloads.ItemsSource = group.Downloads;
                    lstGroupDownloads.SelectedItem = item;
                    SaveGroups();
                }
            }
        }
        private void BtnDownPriority_Click(object sender, RoutedEventArgs e)
        {
            if (lstGroups.SelectedItem is DownloadGroup group && lstGroupDownloads.SelectedItem is DownloadItem item)
            {
                int idx = group.Downloads.IndexOf(item);
                if (idx < group.Downloads.Count - 1)
                {
                    group.Downloads.RemoveAt(idx);
                    group.Downloads.Insert(idx + 1, item);
                    lstGroupDownloads.ItemsSource = null;
                    lstGroupDownloads.ItemsSource = group.Downloads;
                    lstGroupDownloads.SelectedItem = item;
                    SaveGroups();
                }
            }
        }
        private void BtnRemoveDownload_Click(object sender, RoutedEventArgs e)
        {
            if (lstGroups.SelectedItem is DownloadGroup group && lstGroupDownloads.SelectedItem is DownloadItem item)
            {
                if(group.Name=="پیش‌فرض")return;
                if(!TryMoveGroupMembers(new[]{item},"پیش‌فرض"))return;
                group.Downloads.Remove(item);
                var defaultGroup=groups.FirstOrDefault(g=>g.Name=="پیش‌فرض");
                if(defaultGroup!=null&&!defaultGroup.Downloads.Contains(item))defaultGroup.Downloads.Add(item);
                lstGroupDownloads.ItemsSource = null;
                lstGroupDownloads.ItemsSource = group.Downloads;
                SaveGroups();
            }
        }
        // Changing a group must also change the canonical queue; otherwise a file removed
        // from the visible group could unexpectedly be scheduled from stale membership.
        private bool TryRenameGroup(DownloadGroup group,string name)
        {
            name=name.Trim();
            if(group.Name==name)return true;
            if(group.Name=="پیش‌فرض"||string.IsNullOrWhiteSpace(name)||groups.Any(g=>g.Name==name))
            {
                CustomMessageBox.ShowMessageBox("نام گروه معتبر یا یکتا نیست.","نام گروه",CustomMessageBoxType.OK);
                return false;
            }
            if(!TryMoveGroupMembers(manager.Downloads.Where(d=>DownloadSchedule.GroupKey(d.Group)==group.Name),name))return false;
            group.Name=name;
            return true;
        }

        private bool TryMoveGroupMembers(IEnumerable<DownloadItem> source,string group)
        {
            var members=source.Where(manager.Downloads.Contains).Distinct().Select(d=>(Item:d,Old:d.Group)).ToArray();
            foreach(var pair in members)pair.Item.Group=group;
            try { manager.SaveDownloads();return true; }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
            {
                foreach(var pair in members)pair.Item.Group=pair.Old;
                CustomMessageBox.ShowMessageBox("تغییر گروه ذخیره نشد؛ عضویت قبلی حفظ شد.","گروه دانلود",CustomMessageBoxType.OK);
                return false;
            }
        }

        private void BtnApplySchedule_Click(object sender, RoutedEventArgs e)
        {
            if (lstGroups.SelectedItem is not DownloadGroup group) return;
            string type = rbScheduleTime.IsChecked == true ? "زمان" :
                rbScheduleWeekly.IsChecked == true ? "هفتگی" :
                rbScheduleDateTime.IsChecked == true ? "تاریخ و زمان" : "";
            string time=type=="زمان"?txtTime.Text:type=="هفتگی"?txtWeeklyTime.Text:txtDateTimeTime.Text;
            var days=((StackPanel)panelWeekly.Children[1]).Children.OfType<ToggleButton>()
                .Where(b=>b.IsChecked==true).Select(b=>b.Content?.ToString()??"").ToArray();
            if(!DownloadSchedule.TryNextGroupRun(type,time,dpDate.SelectedDate,days,DateTime.Now,out var due))
            {
                txtScheduleOutcome.Text="روز یا تاریخ و ساعت معتبر آینده را انتخاب کنید (HH:mm).";
                return;
            }
            var candidates=manager.PreviewGroupSchedule(group.Name,group.Downloads);
            if(candidates.Count==0)
            {
                txtScheduleOutcome.Text="فایل منتظر و بدون زمان‌بندی برای این گروه وجود ندارد.";
                return;
            }
            int cap=Math.Clamp(numGroupConcurrent.Value,1,32);
            var confirm=CustomMessageBox.ShowMessageBox(
                $"برای {candidates.Count} فایل منتظر، نوبت {due:g} (حداکثر {cap} دانلود همزمان) ثبت شود؟ فایل‌های فعال، متوقف‌شده و برنامه‌ریزی‌شده تغییر نمی‌کنند.",
                "زمان‌بندی صف",CustomMessageBoxType.YesNo);
            if(confirm!=CustomMessageBoxResult.Yes) return;
            try
            {
                int count=manager.ScheduleGroupBatch(group.Name,candidates,due,cap);
                txtScheduleOutcome.Text=count==0?"نوبت معتبر نیست یا صف تغییر کرده است.":$"نوبت {due:g} برای {count} فایل ثبت شد.";
                RefreshGroupList();
            }
            catch(IOException) { txtScheduleOutcome.Text="ثبت زمان‌بندی ممکن نبود؛ برنامه‌ریزی قبلی حفظ شد."; }
            catch(UnauthorizedAccessException) { txtScheduleOutcome.Text="دسترسی ذخیرهٔ زمان‌بندی وجود ندارد."; }
        }

        private void BtnCancelSchedule_Click(object sender, RoutedEventArgs e)
        {
            if(lstGroups.SelectedItem is not DownloadGroup group) return;
            if(CustomMessageBox.ShowMessageBox("فقط نوبت‌های زمان‌بندی‌شدهٔ گروه که هنوز شروع نشده‌اند لغو شوند؟ فایل‌ها حذف نمی‌شوند.",
                "لغو نوبت صف",CustomMessageBoxType.YesNo)!=CustomMessageBoxResult.Yes) return;
            try
            {
                int count=manager.CancelGroupBatchSchedules(group.Name);
                txtScheduleOutcome.Text=$"زمان‌بندی {count} فایل منتظر لغو شد.";
                RefreshGroupList();
            }
            catch(IOException) { txtScheduleOutcome.Text="لغو زمان‌بندی ممکن نبود؛ برنامه‌ریزی قبلی حفظ شد."; }
            catch(UnauthorizedAccessException) { txtScheduleOutcome.Text="دسترسی ذخیرهٔ تغییر وجود ندارد."; }
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
        private void BtnStartQueue_Click(object sender, RoutedEventArgs e)
        {
            // شروع صف دانلود گروه
            if (lstGroups.SelectedItem is DownloadGroup activeGroup)
            {
                foreach (var download in activeGroup.Downloads.Where(d => d.Status == DownloadStatus.Paused || d.Status == DownloadStatus.Stopped))
                {
                    _ = manager.StartDownloadAsync(download);
                }
                CustomMessageBox.ShowMessageBox($"شروع دانلودهای گروه '{activeGroup.Name}'", "شروع صف", CustomMessageBoxType.OK);
            }
        }
        
        private void BtnPauseQueue_Click(object sender, RoutedEventArgs e)
        {
            // توقف صف دانلود گروه
            if (lstGroups.SelectedItem is DownloadGroup activeGroup)
            {
                foreach (var download in activeGroup.Downloads.Where(d => d.Status == DownloadStatus.Downloading))
                {
                    manager.PauseDownload(download);
                }
                CustomMessageBox.ShowMessageBox($"توقف دانلودهای گروه '{activeGroup.Name}'", "توقف صف", CustomMessageBoxType.OK);
            }
        }
    }
} 