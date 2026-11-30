<p align="center">
  <img src="branding/ricochet-1024.png" width="128" alt="Ricochet logo" />
</p>

<h1 align="center">Ricochet</h1>

<p align="center">
  A fast, open-source download manager for Windows, built with WinUI 3.<br />
  Segmented HTTP, torrents, video sites, FTP and SFTP, in one queue.
</p>

---

## What it does

- **Fast HTTP and HTTPS.** Each file is split across several connections, eight by default, written straight into place. A connection that finishes early takes over half of the slowest range's remaining work. If a server refuses extra connections (429 or 503), Ricochet drops to the number the server accepts and keeps going.
- **Pause and resume, even across restarts.** Each range's progress is saved. Quit in the middle and the download carries on from where it stopped.
- **Torrents.** Magnet links, `.torrent` files and `.torrent` URLs, through [MonoTorrent](https://github.com/alanmcgovern/monotorrent):
  - choose which files you want;
  - see peers and share ratio;
  - finished torrents seed until a ratio you set.
- **Video sites.** YouTube, Vimeo, Twitch and many more, through [yt-dlp](https://github.com/yt-dlp/yt-dlp), with a choice of quality or audio only.
  - The first time you need video, Ricochet fetches yt-dlp and ffmpeg from their official GitHub releases and checks them against the published SHA-256 sums.
- **FTP, FTPS and SFTP**, using [FluentFTP](https://github.com/robinrodricks/FluentFTP) and [SSH.NET](https://github.com/sshnet/SSH.NET). Passwords are sealed to your Windows account with DPAPI and are never stored in the saved link.
- **Queue and scheduler.**
  - Set how many downloads run at once.
  - Set a time window and days for downloads to run.
  - Optionally sleep or shut down when the queue empties.
- **Speed limits**: one global limit plus an optional limit per download.
- **Stays out of the way.**
  - It lives in the tray and runs as a single instance.
  - It can start with Windows.
  - It offers copied download links.
  - It notifies you when a download finishes or fails.
- **No account and no telemetry.** Everything stays on your PC.

## Getting links in

| Way | How |
|---|---|
| Add sheet | **Add** or **Ctrl+N**, then paste one or more links |
| Clipboard | Copy a download link anywhere; Ricochet offers to take it |
| Command line | `Ricochet.exe https://example.com/file.zip` (also magnets and `.torrent` paths) |
| `ricochet://` links | `ricochet://add?url=<url-encoded link>`, for web pages and scripts |
| Magnet links | Optional, in Settings → Integrations |

## Install

Download `Ricochet-win-Setup.exe` from [Releases](https://github.com/LuciRift/Ricochet-Download-Manager/releases).

- It installs per user, with no administrator prompt.
- It carries its own .NET and Windows App SDK runtimes.
- It updates itself from new releases.
- It is not code signed yet, so SmartScreen may warn the first time you run it.

## Building

You need Windows 10 1809 or later and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Visual Studio is not required.

```powershell
dotnet test tests/Ricochet.Core.Tests -c Release
dotnet build src/Ricochet.App -c Release -p:Platform=x64
dotnet run --project src/Ricochet.App -c Release -p:Platform=x64
```

A normal build uses the Windows App Runtime installed on the machine. To build the self-contained installer:

```powershell
dotnet tool install --global vpk
./build-installer.ps1 -Version 1.0.0
```

Pushing a `v*` tag runs `.github/workflows/release.yml`, which builds the installer and publishes a GitHub release with delta updates.

To re-render the logo after editing `branding/*.svg`:

```powershell
dotnet run --project tools/IconRender
```

## Layout

```
src/Ricochet.Core/        engines, queue, scheduler, settings (no UI, fully tested)
  Engines/                HttpEngine, TorrentEngine, VideoEngine, FtpEngine, SftpEngine, ToolManager
  DownloadManager.cs      the queue: concurrency, persistence, speed sampling, schedule
src/Ricochet.App/         WinUI 3 app (unpackaged, Velopack)
  Themes/                 the "Aurora glass" design tokens and control styles
  Views/                  Downloads (also used for Torrents and Video), Scheduler, Settings, Add sheet
  Services/               tray, notifications, clipboard, single instance, ricochet://, updates
tests/Ricochet.Core.Tests xunit, against a local Kestrel server that serves byte ranges
branding/                 the logo as SVG, and the 1024 px render
tools/IconRender/         SVG to PNG and ICO
```

## Where Ricochet keeps things

`%LOCALAPPDATA%\Ricochet` holds:

| File or folder | What it holds |
|---|---|
| `downloads.json` | the download list |
| `preferences.json` | settings |
| `logs\` | a week of logs |
| `tools\` | yt-dlp and ffmpeg |
| `torrents\` | torrent metadata and fast-resume data |

Downloads themselves go to `Downloads\Ricochet`, sorted into folders by type unless you turn that off.

## Licence

[MIT](LICENSE).

The bundled fonts (Archivo, Geist, Geist Mono) are under the SIL Open Font License; their licence texts are in `src/Ricochet.App/Assets/Fonts`. yt-dlp (Unlicense) and ffmpeg (GPL build) are not bundled. Ricochet downloads them on request, and they keep their own licences.

Please download only what you have the right to.
