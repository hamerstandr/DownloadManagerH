# DownloadManagerH offscreen WPF visual QA
Run on Windows with .NET 10 desktop SDK from the repository root:

```powershell
dotnet run --project HSuite/Tests/DownloadVisualQA -c Release -- DownloadManagerH/DownloadManager "$env:TEMP\dmh-visual-results"
```

The harness loads the actual theme dictionaries and layout XAML from the app. It removes window-class and event-handler attributes so it never starts the real downloader, bridge, startup registration, or accesses browser profiles. Static window icons are resolved from the actual dictionary. It renders 15 windows (main, settings, single/bulk add, completion, details, groups, diagnostics, log viewer, about, input/message/conflict dialogs and color picker); Details and Groups tabs are individually tested, giving 72 layout states at minimum and expanded sizes in modern and dark themes. It supplies synthetic long filenames, group scheduling, log rows, selected ComboBox values and dates. It checks semantic action-label foreground contrast and layout geometry, including existing disabled actions, and selected ComboBox contrast. It writes PNGs, including scrolling the settings browser section.

This is an offscreen layout regression, not live UI automation. It also drives compiled single and batch submission, Persian number parsing and integrity checks using synthetic fixtures. Run it with a clean working directory. It does NOT validate actual native popup keyboard interaction, focus transitions, OS high contrast/backdrop, actual downloads or persisted data. Those require integrated application tests. All sample data is synthetic.
