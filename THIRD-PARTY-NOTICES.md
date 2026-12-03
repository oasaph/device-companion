# Third-party notices

Copyright (C) 2026 Device Companion contributors.

Device Companion first-party code is licensed under AGPL-3.0-only; see [LICENSE](LICENSE). The
third-party components listed here remain under their own licenses and copyright holders. Their
licenses are not replaced by the project license.

Package versions are the ones resolved in `src/DeviceCompanion/packages.Windows.lock.json` and
`src/DeviceCompanion/packages.Linux.lock.json` for the release. The license file shipped inside each
package is authoritative if it disagrees with this summary.

## Runtime platform

| Component | Version | License | License text |
| --- | --- | --- | --- |
| .NET runtime and host (Microsoft) | 10.0 | MIT | https://github.com/dotnet/runtime/blob/main/LICENSE.TXT |

## UI framework and native rendering

| Component | Version | License | License text |
| --- | --- | --- | --- |
| Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent, Avalonia.BuildServices, Avalonia.FreeDesktop, Avalonia.FreeDesktop.AtSpi, Avalonia.HarfBuzz, Avalonia.Native, Avalonia.Remote.Protocol, Avalonia.Skia, Avalonia.Win32, Avalonia.X11 | 12.2.1 (BuildServices 12.0.0) | MIT | https://github.com/AvaloniaUI/Avalonia/blob/master/licence.md |
| Avalonia.Angle.Windows.Natives (ANGLE) | 2.1.27548.20260419 | BSD-3-Clause | https://chromium.googlesource.com/angle/angle/+/refs/heads/main/LICENSE |
| SkiaSharp, SkiaSharp.NativeAssets.Linux, SkiaSharp.NativeAssets.macOS, SkiaSharp.NativeAssets.WebAssembly, SkiaSharp.NativeAssets.Win32 | 3.119.4 | MIT | https://github.com/mono/SkiaSharp/blob/main/LICENSE.md |
| Skia (native library bundled by SkiaSharp) | 3.119.4 assets | BSD-3-Clause | https://skia.org/license/ |
| HarfBuzzSharp, HarfBuzzSharp.NativeAssets.Linux, HarfBuzzSharp.NativeAssets.macOS, HarfBuzzSharp.NativeAssets.WebAssembly, HarfBuzzSharp.NativeAssets.Win32 | 8.3.1.3 | MIT | https://github.com/mono/HarfBuzzSharp/blob/main/LICENSE.md |
| HarfBuzz (native library bundled by HarfBuzzSharp) | 8.3.1.3 assets | Old MIT | https://github.com/harfbuzz/harfbuzz/blob/main/COPYING |
| MicroCom.Runtime | 0.11.7 | MIT | https://github.com/kekekeks/MicroCom/blob/master/LICENSE |
| Tmds.DBus.Protocol | 0.94.1 | MIT | https://github.com/tmds/Tmds.DBus/blob/main/LICENSE |

## Shipping requirements

Each binary release is accompanied by this file, [LICENSE](LICENSE) and [SOURCE.md](SOURCE.md), and by
the complete corresponding source archive described in [SOURCE.md](SOURCE.md). Do not remove these
files from a redistributed package.
