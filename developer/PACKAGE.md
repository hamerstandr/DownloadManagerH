# DownloadManagerH Statistics developer preview

This dependency-free .NET 10 library is compiled directly from the standalone project's existing `DownloadStatistics.cs`. It includes only the in-memory statistics types, not the Windows application, engine, plug-ins or authentication. Supported scenario: a developer supplies trusted, finite, nonnegative synthetic speed samples and inspects rolling averages (100 samples), recent speed (5 samples), peak speed, progress timing, and retry/pause/error counts. These metrics are not a security or billing validation mechanism; there is no persistence, collection or transmission of user data. Instances are not thread-safe.

```csharp
using DownloadManagerH.Models;
var stats = new DownloadStatistics();
stats.AddSpeedSample(1024);
stats.AddSpeedSample(2048);
Console.WriteLine(stats.GetCurrentSpeed()); // 1536 bytes/sec
```

Install via an authorized GitHub Packages NuGet source at `https://nuget.pkg.github.com/hamerstandr/index.json`, with package ID `hamerstandr.DownloadManagerH.Statistics` and exact preview version `2.0.0-preview.1`. The library is not the newer H-Suite 2.1.0 download app. It has no installation or executable entry point. Do not reference this library alongside the standalone app assembly, which already compiles the same types. Use the central H-Suite library packages separately when developing suite integration.

The standalone README previously described MIT; the repository has no separate LICENSE file to substantiate the scope. No new license or permissions are granted by this package. Registry access/visibility is governed by the package owner.
