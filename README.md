<p align="center">
  <img src="src/FilePoint.Desktop/Assets/FilePoint.png" alt="FilePoint Desktop" width="96" height="96">
</p>
<h1 align="center">FilePoint Desktop</h1>
<p align="center"><strong>Your PC and your FilePoint server. One familiar Windows app.</strong></p>
<p align="center">A native file browser with the glass styling and icons of FilePoint Web.<br>Browse local files offline, then connect directly to your server when you need it.</p>
<p align="center">
  <a href="https://github.com/JNathan34/FilePoint-App/releases/latest"><strong>Download for Windows</strong></a> ·
  <a href="docs/USER-GUIDE.md">User guide</a> ·
  <a href="https://github.com/JNathan34/FilePoint-App/issues">Report an issue</a>
</p>
<p align="center">
  <a href="https://github.com/JNathan34/FilePoint-App/actions/workflows/windows.yml"><img src="https://github.com/JNathan34/FilePoint-App/actions/workflows/windows.yml/badge.svg" alt="Windows build"></a>
  <img src="https://img.shields.io/badge/Windows-x64%20%7C%20ARM64-2196f3" alt="Windows x64 and ARM64">
  <img src="https://img.shields.io/badge/.NET-10-512BD4" alt=".NET 10">
</p>

![FilePoint Desktop browsing a sample workspace](docs/images/filepoint-desktop.png)

## Choose the right FilePoint app

| Icon | Product | Purpose |
| --- | --- | --- |
| <img src="https://raw.githubusercontent.com/JNathan34/FilePoint-Server/main/foldericons/assets/branding/FilePoint-Server.png" width="40" height="40" alt=""> | **[FilePoint Server](https://github.com/JNathan34/FilePoint-Server)** | Hosts and manages files on the server. |
| <img src="https://raw.githubusercontent.com/JNathan34/FilePoint-Server/main/foldericons/assets/branding/FilePoint-Web.png" width="40" height="40" alt=""> | **[FilePoint Web](https://github.com/JNathan34/FilePoint-Server#filepoint-web)** | Browser-based file management. |
| <img src="https://raw.githubusercontent.com/JNathan34/FilePoint-Server/main/foldericons/assets/branding/FilePoint-Lite.png" width="40" height="40" alt=""> | **[FilePoint Lite](https://github.com/JNathan34/FilePoint-Windows)** | Lightweight Windows File Explorer integration. |
| <img src="https://raw.githubusercontent.com/JNathan34/FilePoint-Server/main/foldericons/assets/branding/FilePoint-Desktop.png" width="40" height="40" alt=""> | **[FilePoint Desktop](https://github.com/JNathan34/FilePoint-App)** | Full standalone File Explorer replacement. |

## Made for your files

| | |
| --- | --- |
| **Local and server storage** | Browse PC drives, USB storage and network paths, or sign in to your FilePoint server. |
| **The FilePoint look** | Glass panels, mountain wallpaper, blue accents and the same file icons as the web app. |
| **A focused workspace** | Tabs, expandable navigation, breadcrumbs, sorting, folder search and image/text previews. |
| **Everyday file tools** | Copy, paste, drag and drop, create folders, rename and send items to the Recycle Bin. |
| **Assets stay local** | Icons, fonts, wallpaper and the .NET runtime ship with the app. Custom server icons are cached across restarts. |
| **Native Windows** | Built with WPF. No browser runtime, mounted drive or additional FilePoint client required. |

## Download and install

Choose your processor below. **x64** is the usual choice for Intel and AMD PCs; **ARM64** is for Windows on ARM.

| Windows | Installer | Portable |
| --- | --- | --- |
| **x64** | [Download MSI](https://github.com/JNathan34/FilePoint-App/releases/latest/download/FilePoint-Desktop-0.5.12-x64.msi) | [Download ZIP](https://github.com/JNathan34/FilePoint-App/releases/latest/download/FilePoint-Desktop-0.5.12-x64.zip) |
| **ARM64** | [Download MSI](https://github.com/JNathan34/FilePoint-App/releases/latest/download/FilePoint-Desktop-0.5.12-arm64.msi) | [Download ZIP](https://github.com/JNathan34/FilePoint-App/releases/latest/download/FilePoint-Desktop-0.5.12-arm64.zip) |

Run the MSI and open **FilePoint Desktop** from Start. For the portable version, extract the entire ZIP and run `FilePoint.Desktop.exe`; keep its `Assets` folder alongside it. No separate .NET installation is needed. SHA-256 checksums are included with the [release](https://github.com/JNathan34/FilePoint-App/releases/latest).

Local files are ready immediately. Open **More → Connect server** to sign in to your FilePoint server. Your server account determines which sources and operations are available.

<details>
<summary><strong>Preview pane</strong></summary>

![FilePoint Desktop showing a read-only Markdown preview](docs/images/filepoint-preview.png)

Screenshots show the running WPF interface with sample workspace files.

</details>

## Works offline where it matters

The interface, wallpaper, fonts, standard file icons and device artwork are bundled in the installer. Local browsing works without the internet. Custom folder artwork downloaded from your server is cached for 24 hours, separately for each server and account scope, with a 32 MB limit. Updated icon URLs fetch fresh artwork immediately.

Server sign-in, listings, previews and file transfers need a connection to your server.

## Before you start

- **Server files opened in another app are local copies.** Changes are not uploaded automatically; copy the edited file back yourself.
- **Copies protect existing files.** Existing destination names are never overwritten or merged. Cancelling removes the unfinished file; completed files and created folders remain.
- **Server writes need the native-files API.** Reads use the existing FileBrowser API. Your server still enforces permissions.
- **Recovery uses the relevant Recycle Bin.** Use Windows Recycle Bin for local files and FilePoint Web for server files.

Open the **Settings gear beside Search > Update and restart** to update the installed app. Automatic checks run at startup and every six hours and can be disabled in Settings. Portable copies use the ZIP download linked from Settings. Background synchronization is not included. See the [full guide](docs/USER-GUIDE.md) for transfer behaviour, appearance settings and current limits.

## Make Home your own

Open the **Settings** cog, then choose **Customise Home**.

- Create, rename, hide, collapse and reorder sections.
- Choose which drives and folders appear, rename cards, and move them between sections.
- Drag cards to arrange them; drag section headings to change their order. Right-click menus and editor buttons provide the same controls.
- Pin local folders with **Settings > Pin folder**, or right-click a local/server folder and choose **Pin folder to Home**. **More > Pin current folder to Home** pins the folder you are browsing.
- Choose card density and columns, show or hide details and capacity bars, and include disconnected drives.

Layouts save on this PC. Server pins appear only for the account they belong to. The editor has **Save changes**, **Cancel** and **Reset layout**; reset keeps pinned folders. Moving cards reorganises Home shortcuts.

## Keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| `Ctrl+T` / `Ctrl+W` | New tab / close tab |
| `Ctrl+L` / `Ctrl+F` | Address bar / search this folder |
| `Alt+Left` / `Alt+Right` / `Alt+Up` | Back / forward / parent folder |
| `F5` | Refresh |
| `Enter` / `F2` / `Delete` | Open / rename / Recycle Bin |
| `Ctrl+C` / `Ctrl+V` | Copy / paste |

## Build from source

Use the **.NET 10 SDK on Windows** and PowerShell 7 for packaging. There are no application NuGet dependencies.

```powershell
git clone https://github.com/JNathan34/FilePoint-App.git
cd FilePoint-App
dotnet build src/FilePoint.Desktop -c Release
dotnet run --project tests -c Release
pwsh -File installer/Build.ps1 -Architecture x64
pwsh -File installer/Build.ps1 -Architecture arm64
```

The Windows workflow tests the WPF app and builds both architectures. Tests cover file safety, simulated authenticated server transfers, persistent icon caching, all 188 icon sample filenames, previews, navigation, responsive layouts and a 10,000-file directory. Live server behaviour still needs separate verification.

| Folder | Contents |
| --- | --- |
| [`src/FilePoint.Desktop`](src/FilePoint.Desktop) | Native WPF app and bundled assets |
| [`tests`](tests) | File operations, server fixture, native UI and icon checks |
| [`installer`](installer) | WiX MSI definitions and packaging script |
| [`tools`](tools) | Optional icon asset preparation; not required to run the app |
| [`docs`](docs) | User guide, screenshots and asset credits |

## Credits

FilePoint Desktop follows the FilePoint Web design. Office artwork comes from [Icons8](https://icons8.com), language logos from [Devicon](https://devicon.dev), and interface symbols from [Google Material Symbols](https://fonts.google.com/icons). The mountain wallpaper is provided by Unsplash. Bundled third-party notices and source details are listed in [asset credits](docs/ASSETS.md).
