using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using DownloadManagerH.Models;

namespace DownloadManagerH.Windows.Dialog;

public partial class VideoDownloadDialog : Window
{
    public DownloadItem? Item { get; private set; }
    public bool ShouldStartDownload { get; private set; }
    private bool ready;
    private readonly int parallelParts;
    private string? lastSuggested;

    public VideoDownloadDialog(IEnumerable<string> groups, string path, int parallelParts, bool bridgeActive)
    {
        this.parallelParts = parallelParts;
        InitializeComponent();
        H.UI.Glass.Attach(this, false);
        videoGroup.ItemsSource = new[] { "ویدیوها" }.Concat(groups)
            .Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().ToList();
        videoGroup.SelectedIndex = 0;
        saveFolder.Text = path;
        ready = true;
        RefreshForm();
        if (bridgeActive)
            studioButton.ToolTip = "دریافت رسمی در مرورگر؛ پیوندهای مستقیمِ قابل واگذاری با افزونهٔ فعال مدیریت می‌شوند.";
    }

    private void VideoUrl_Changed(object sender, RoutedEventArgs e)
    {
        if (!ready) return;
        if (VideoDownloadSource.TryGetDirectFile(videoUrl.Text, out _, out var suggested, out _) &&
            (string.IsNullOrWhiteSpace(videoName.Text) || videoName.Text == lastSuggested))
        {
            lastSuggested = suggested;
            videoName.Text = suggested;
        }
        RefreshForm();
    }

    private void Form_Changed(object sender, RoutedEventArgs e) { if (ready) RefreshForm(); }
    private void Tab_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (ready && e.Source == videoTabs) RefreshForm();
    }

    private bool Build(out DownloadItem? item, out string error) =>
        VideoDownloadSource.TryBuildItem(videoUrl.Text, videoName.Text, saveFolder.Text,
            videoGroup.SelectedItem?.ToString() ?? "ویدیوها", parallelParts, permission.IsChecked == true,
            out item, out error);

    private void RefreshForm()
    {
        bool direct = videoTabs.SelectedIndex == 1;
        queueButton.Visibility = startButton.Visibility = direct ? Visibility.Visible : Visibility.Collapsed;
        bool valid = Build(out _, out var error);
        queueButton.IsEnabled = startButton.IsEnabled = valid && direct;
        if (!direct)
            feedback.Text = "دریافت رسمی را از طریق مرورگر ادامه دهید.";
        else if (string.IsNullOrWhiteSpace(videoUrl.Text))
            feedback.Text = "نشانی مستقیم فایل ویدیویی را وارد کنید.";
        else
            feedback.Text = valid ? "آمادهٔ افزودن به صف دانلود." : error;
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "انتخاب پوشهٔ ذخیرهٔ ویدیو" };
        if (Directory.Exists(saveFolder.Text)) dialog.InitialDirectory = saveFolder.Text;
        if (dialog.ShowDialog(this) == true) saveFolder.Text = dialog.FolderName;
    }

    private void Queue_Click(object sender, RoutedEventArgs e) => Accept(false);
    private void Start_Click(object sender, RoutedEventArgs e) => Accept(true);
    private void Accept(bool start)
    {
        if (!Build(out var item, out var error))
        {
            feedback.Text = error;
            return;
        }
        Item = item;
        ShouldStartDownload = start;
        DialogResult = true;
    }

    private void OpenStudio_Click(object sender, RoutedEventArgs e) => OpenOfficial(VideoDownloadSource.StudioUrl);
    private void OpenTakeout_Click(object sender, RoutedEventArgs e) => OpenOfficial(VideoDownloadSource.TakeoutUrl);
    private void OpenHelp_Click(object sender, RoutedEventArgs e) => OpenOfficial(VideoDownloadSource.HelpUrl);
    private void OpenOfficial(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            feedback.Text = "صفحهٔ رسمی در مرورگر باز شد. پس از ورود، دریافت را در همان صفحه انجام دهید.";
        }
        catch (Exception)
        {
            feedback.Text = "مرورگر باز نشد. از نشانی رسمی در مرورگر خود استفاده کنید.";
        }
    }
}
