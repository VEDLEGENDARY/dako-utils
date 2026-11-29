# Dako

Windows tray utilities inspired by [Vorssaint](https://github.com/vorssaint/vorssaint-utils).
Requires Windows 11 or Windows 10 22H2. Enable modules in **Settings → Features**.
Build with the .NET 8 SDK using `dotnet build Dako.sln -c Release`.
Open Settings with `dotnet run --project src/Dako -- --settings`.
To use read-only shared settings, set `DAKO_SHARED_SETTINGS` to an absolute JSON file path before starting Dako. Include only the top-level fields to enforce, for example `{"Compact":true}`.
For recording/media conversion, use **Settings → Recording support** to locate FFmpeg. Dako also checks its local tools folder, the app folder and PATH; `DAKO_FFMPEG` overrides these choices. Windows builds are linked from [FFmpeg](https://ffmpeg.org/download.html#build-windows).
For optional update checks, set `DAKO_UPDATE_FEED` to an HTTPS JSON feed with `version` (major.minor.patch) and `releasePage` (HTTPS), then open **Settings → Check for updates**.

To enable screenshot sharing, set `DAKO_SHARE_ENDPOINT` to your provider's HTTPS upload URL before starting Dako. Choose **Create expiring link…** in the screenshot editor to confirm the upload. The provider must accept a PNG via POST with the `X-Dako-Expires-In` header in seconds and return JSON with an HTTPS `url` and an ISO 8601 `expiresAt`. The provider enforces expiry.
Install WiX 5.0.2 and run `./packaging/Build-Release.ps1` to build x64 and ARM64 MSI installers in `artifacts/release`.
The release script writes SHA-256 checksums, supports Authenticode signing and WinGet manifests, and can generate an update feed with `-ReleasePageUrl`.
For WinGet, pass `-ManifestBaseUrl` with the HTTPS directory hosting the MSIs and `-PackageLicense` with the package license. The version, installer, and default locale manifests are written to `artifacts/release/winget/<version>`.
To build the optional MSIX for Island notification access, first build the release binaries, then run `./packaging/Build-NotificationPackage.ps1 -Publisher 'CN=Your Publisher' -Architecture x64` with Windows SDK MakeAppx on PATH. Use the exact subject of your signing certificate as `-Publisher`. Pass `-SignTool`, `-CertificateThumbprint`, and `-TimestampUrl` to sign and verify the MSIX before it is written to the release directory. Install the signed MSIX in place of the MSI and grant notification consent in Windows.
The [UI reference gallery](UI/README.md) indexes screenshots and short motion clips from the baseline used for the overhaul.
The [UI overhaul blueprint](UI_OVERHAUL.md) describes the shared theme, motion, and surface design.
The [UI and motion roadmap](ROADMAP.md) tracks the macOS desktop and Vorssaint work for Windows 11. Dako omits the floating app Dock. Use Search to launch apps and Alt+Tab to switch windows.
The [coverage matrix](PARITY.md) maps every pinned Vorssaint feature to a Windows entry point or an open gap.
