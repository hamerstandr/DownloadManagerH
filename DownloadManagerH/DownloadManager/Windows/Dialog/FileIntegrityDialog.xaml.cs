using DownloadManagerH.Models;
using System;
using System.IO;
using System.Threading;
using System.Windows;

namespace DownloadManagerH.Windows.Dialog;

public partial class FileIntegrityDialog : Window
{
    private readonly DownloadItem item;
    private readonly CancellationTokenSource cancellation = new();
    private bool closed;
    private bool busy;
    public FileIntegrityDialog(DownloadItem item)
    {
        this.item = item;
        InitializeComponent();
        txtTarget.Text = item.FileName;
        txtReference.Text = item.ExpectedSha256 ?? "";
        txtResult.Text = !string.IsNullOrEmpty(item.VerifiedSha256)
            ? "هش هنگام پایان دانلود با مرجع تطابق داشت. برای بررسی وضعیت فعلی دوباره محاسبه کنید."
            : "برای آغاز، دکمهٔ محاسبه را بزنید.";
        Closed += (_, _) => { closed = true; cancellation.Cancel(); if (!busy) cancellation.Dispose(); };
    }

    private void ReferenceChanged(object sender, RoutedEventArgs e)
    {
        if (txtActual == null || txtResult == null || btnCopy == null) return;
        txtActual.Clear();
        btnCopy.IsEnabled = false;
        txtResult.Text = "برای بررسی این مرجع، دوباره محاسبه کنید.";
    }

    private async void Calculate_Click(object sender, RoutedEventArgs e)
    {
        if (closed || busy) return;
        if (!FileIntegrity.TryNormalize(txtReference.Text, out var expected))
        {
            txtResult.Text = "هش مرجع باید دقیقاً ۶۴ رقم هگزادسیمال باشد یا خالی بماند.";
            txtReference.Focus();
            return;
        }
        busy = true;
        txtActual.Clear();
        btnCopy.IsEnabled = false;
        txtReference.IsEnabled = false;
        btnCalculate.IsEnabled = false;
        checking.Visibility = Visibility.Visible;
        txtResult.Text = "در حال خواندن فایل…";
        try
        {
            if (item.Status != DownloadStatus.Completed || string.IsNullOrWhiteSpace(item.SavePath) ||
                string.IsNullOrWhiteSpace(item.FileName) || Path.GetFileName(item.FileName) != item.FileName ||
                item.FileName is "." or "..")
                throw new IOException("فایل تکمیل‌شدهٔ معتبری انتخاب نشده است.");
            var hash = await FileIntegrity.CalculateAsync(Path.Combine(item.SavePath, item.FileName), cancellation.Token);
            if (closed) return;
            txtActual.Text = hash;
            btnCopy.IsEnabled = true;
            txtResult.Text = expected.Length == 0
                ? "هش محاسبه شد؛ هنوز با مرجع معتبری مقایسه نشده است."
                : string.Equals(expected, hash, StringComparison.Ordinal)
                    ? "مطابق است: هش فایل فعلی با هش مرجع یکسان است."
                    : "عدم تطابق: از فایل استفاده نکنید تا مرجع و فایل را بررسی کنید.";
        }
        catch (OperationCanceledException) when (closed) { }
        catch (IOException) { if (!closed) txtResult.Text = "خواندن فایل ممکن نبود؛ مسیر یا وجود فایل را بررسی کنید."; }
        catch (UnauthorizedAccessException) { if (!closed) txtResult.Text = "دسترسی خواندن فایل وجود ندارد."; }
        catch (ArgumentException) { if (!closed) txtResult.Text = "مسیر فایل معتبر نیست."; }
        finally
        {
            busy = false;
            if (!closed)
            {
                txtReference.IsEnabled = true;
                btnCalculate.IsEnabled = true;
                checking.Visibility = Visibility.Collapsed;
            }
            else cancellation.Dispose();
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (txtActual.Text.Length != 64) return;
        try { Clipboard.SetText(txtActual.Text); }
        catch (System.Runtime.InteropServices.ExternalException) { MessageBox.Show(this, "حافظهٔ موقت در دسترس نیست؛ می‌توانید متن را انتخاب کنید.", "کپی هش"); }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
