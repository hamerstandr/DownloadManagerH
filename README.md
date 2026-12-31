# دانلود منجر حامد (DownloadManagerH)

مدیر دانلود ویندوز ۱۰/۱۱ با .NET 10 و WPF. مرجع توسعهٔ یکپارچه: [H-Suite main](https://github.com/hamerstandr/H-Suite/tree/main/apps/DownloadManagerH). این شاخهٔ مستقل با سورس یکپارچهٔ 2.1.0 هماهنگ شده است؛ مسیرهای پروژه برای ساخت مستقل تنظیم شده‌اند.

## تغییرات مهم

- رابط شیشه‌ای روشن و تیره، زبان فارسی و انتخاب مستقل جهت LTR/RTL؛ آیکن‌های رنگی و کنترل پخش LTR.
- مرتب‌سازی صف با کلیک روی عنوان ستون: نام فایل، پیشرفت، گروه، وضعیت، حجم و تاریخ افزودن. کلیک مجدد جهت مرتب‌سازی را تغییر می‌دهد.
- افزودن تکی/گروهی لینک مجاز، مکث و ادامهٔ موارد قابل ادامه، محدودیت سرعت، زمان‌بندی و مدیریت صف، بررسی اطلاعات لینک.
- افزونهٔ واحد 3.4.0 با سه خروجی Chrome، Edge و Firefox؛ Native Messaging استاندارد با میزبان `ir.hamed.downloadmanager`؛ تنظیمات اتصال جداگانه برای هر مرورگر و حذف رابط اتصال قدیمی از تنظیمات جاری.
- واگذاری اختیاری تنها پس از تأیید همان URL در پنجرهٔ رایانه؛ پیش‌فرض دانلود مرورگر دست‌نخورده می‌ماند. فقط لینک‌های منتخب زبانه و لینک‌های عمومی HTTPS واجد شرایط هستند.
- برای ویدیو، گزینهٔ دانلود رسمی ناشر را باز کنید و لینک/کیفیت مجاز را انتخاب کنید. برای YouTube فقط مسیرهای رسمی Studio/Takeout/Premium و Help ارائه می‌شوند؛ استخراج جریان محافظت‌شده یا دریافت کوکی و اعتبارنامه انجام نمی‌شود.
- در مجموعهٔ H-Suite، ارتباط با H Studio، TrafficWatch، پخش‌کننده و برنامهٔ Android با جفت‌سازی و رضایت صریح فراهم است. این قابلیت‌ها به نصب و راه‌اندازی مرکزی نیاز دارند.

## نصب، ساخت و آزمون

تگ تاریخی [v2.0.0-source.1](https://github.com/hamerstandr/DownloadManagerH/releases/tag/v2.0.0-source.1) نسخهٔ سورس پیشین است و تغییر نمی‌کند. [Releases](https://github.com/hamerstandr/DownloadManagerH/releases) · [Packages](https://github.com/users/hamerstandr/packages?repo_name=DownloadManagerH) · [CI ویندوز](https://github.com/hamerstandr/DownloadManagerH/actions/workflows/h-suite.yml). بستهٔ توسعهٔ [Statistics 2.0.0-preview.1](developer/PACKAGE.md) فقط کتابخانهٔ آمار است، نه مدیر دانلود یا نصب‌کنندهٔ ویندوز.

برای ساخت تازه، با Git کلون کنید؛ آرشیو تاریخی ممکن است دارایی‌های گرافیکی لازم برای ساخت را نداشته باشد. Windows و [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) را آماده کنید.

```powershell
git clone https://github.com/hamerstandr/DownloadManagerH.git
cd DownloadManagerH
dotnet build DownloadManagerH/DownloadManager/DownloadManager.csproj -c Release
dotnet run --project HSuite/DownloadEngineTests -c Release
dotnet run --project HSuite/BrowserHostTests -c Release
./HSuite/Test.ps1
dotnet publish DownloadManagerH/DownloadManager/DownloadManager.csproj -c Release -o package
dotnet publish HSuite/BrowserHost/H.BrowserHost.csproj -c Release -r win-x64 --self-contained false -o package/NativeHost
```

خروجی محلی در `package` است. برای نصب عمومی مجموعه، فقط [انتشار معتبر H Suite](https://github.com/hamerstandr/H-Suite/releases) را دنبال کنید. پیش از اجرا هش رسمی و وضعیت Authenticode را بررسی کنید. خروجی CI یا ساخت محلی به‌معنای نصب‌کنندهٔ عمومی امضاشده نیست.

### اتصال مرورگر

1. راهنمای [افزونه‌ها](docs/EXTENSIONS_GUIDE.md) و [میزبان بومی](HSuite/BrowserHost/README.md) را بخوانید.
2. برای آزمون توسعه‌ای، پوشهٔ تولیدشدهٔ `package/Extensions/Chrome` یا Edge را در صفحهٔ مدیریت افزونه‌ها بارگذاری کنید. Firefox در حالت توسعه‌ای از `package/Extensions/Firefox/manifest.json` استفاده می‌کند؛ نسخهٔ دائمی نیازمند امضای رسمی Mozilla است.
3. در تنظیمات مدیر دانلود، ثبت/قطع مرورگر را با شناسهٔ دقیق افزونه انجام دهید. گزینهٔ «اتصال استاندارد» و مجوز Native Messaging را در همان افزونه تأیید کنید.
4. یک فایل کوچک با لینک مستقیم عمومی را در پنجرهٔ دانلود بررسی کنید. تاریخچه و فایل‌های کامل مرورگر حذف نمی‌شوند.

## تصاویر رابط یکپارچه

رندرهای آزمونی تاریخی از کنترل‌های WPF در [کامیت 4e8706fc](https://github.com/hamerstandr/H-Suite/commit/4e8706fc4a4173dac96b1ba68827c1c5a626b4d8)؛ نمونهٔ دادهٔ آزمایشی، نه ادعای عکس نسخهٔ جدید یا نصب فیزیکی.

| تم تیره | تم روشن |
| --- | --- |
| ![مدیر دانلود تیره](https://raw.githubusercontent.com/hamerstandr/H-Suite/42b7bc0ce5b3c37e6703ba1ebd8966858289d3f7/docs/screenshots/download-main.png) | ![مدیر دانلود روشن](https://raw.githubusercontent.com/hamerstandr/H-Suite/42b7bc0ce5b3c37e6703ba1ebd8966858289d3f7/docs/screenshots/download-light.png) |

![پنجره افزودن دانلود](https://raw.githubusercontent.com/hamerstandr/H-Suite/42b7bc0ce5b3c37e6703ba1ebd8966858289d3f7/docs/screenshots/download-add.png)

## مستندات توسعه
- [قابلیت‌های کاربردی](docs/PRACTICAL_FEATURES_20261229.fa.md)
- [آزمون بصری ویندوز](HSuite/Tests/DownloadVisualQA/README.md)
- [ارتباط با TrafficWatch](docs/TRAFFIC_WATCH_INTEGRATION.md)
- [مستندات کل مجموعه](https://github.com/hamerstandr/H-Suite/blob/main/docs/PRODUCT-STATUS.fa.md)
