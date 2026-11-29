# FilePoint Desktop guide

A separate native Windows file browser for files on your PC and your FilePoint server. Built with WPF and .NET 10. It connects directly to the FilePoint API and does not require a mounted drive, Dokan, the existing Windows client, or a browser runtime.

## Use

Install the matching MSI, then open **FilePoint Desktop** from Start. Alternatively, extract the portable ZIP and run `FilePoint.Desktop.exe`, keeping the `Assets` directory beside it. The packages include the .NET runtime.

Local files work immediately, including local drives, USB storage and UNC network paths. Select **Connect server** to sign in with your FilePoint account and optional authenticator code. The server controls which storage sources and operations you can access. “Keep me signed in” stores only your session token, encrypted for your Windows account, in a separate FilePoint Desktop data directory. Use the account button to disconnect and forget it.

The desktop follows FilePoint Web's Explorer layout: a 60px address/search row, a 50px command row, an expandable Navigation tree, blue folders and a full-width details table. It bundles the same mountain wallpaper and Material Symbols artwork, with the web app's glass colours. Home displays drive capacities, local folders, network locations and your server sources. Tabs appear when more than one is open.

Icons are bundled for offline use: Office paper-and-app badges, language logos, file-type symbols, original device artwork and Material location icons. The toolbar and menus use one Material vector icon set. The file mapping covers 152 extensions plus special names such as `Dockerfile`, `package.json` and `.env`. All 188 sample filenames from the supplied icon test archive are checked against the web mapping. Server-provided folder icons still take precedence. Custom folder artwork is cached locally for 24 hours across app restarts, separately for each server/account scope, with a 32 MB / 256 icon limit. Updated icon URLs are fetched immediately. The interface, wallpaper, fonts and standard artwork require no web downloads; only server data and custom artwork use the authenticated server connection. Icon credits are available in the More menu: Office badges from [Icons8](https://icons8.com), development logos from [Devicon](https://devicon.dev) (MIT), device artwork from FilePoint Web and symbols from Google Material Symbols (Apache-2.0).

Click a breadcrumb to open a parent folder, click the address bar's empty area (or press Ctrl+L) to enter a path, and use the breadcrumb overflow menu for hidden ancestors. The View menu contains compact rows, hidden items and the preview pane. The More menu contains server sign-in, navigation pins, transparency and background choices. These appearance settings stay local to FilePoint Desktop. Hidden items includes Windows hidden/system attributes and dot-prefixed names.

- Open folders in tabs, navigate Back/Forward/Up, sort columns and search names in the current folder.
- Preview supported images and text using the Preview button. Text previews read at most 64 KB; images at most 12 MB.
- Copy and paste files or folders between locations, including between your PC and server. Windows Explorer file copies and incoming drops are supported. Drag local files out to Explorer, or drag local/server items into another FilePoint tab's folder view.
- Create folders, rename items and move deleted items to the local Windows Recycle Bin or server Recycle Bin. Server recovery uses the FilePoint web app; local recovery uses Windows Recycle Bin.
- File copies never overwrite or merge existing destination names. Cancellation discards the unfinished file; files already completed and newly created folders remain. Linked files/folders are not followed during recursive copies.

**Opening server files downloads a separate local copy. Edits to that copy are not uploaded automatically.** Copy the edited file back after renaming it or removing the old server file. Server writes require FilePoint's native-files API; reads work with the existing FileBrowser API. Downloads opened in Windows apps are retained under `%LOCALAPPDATA%\FilePoint Desktop\Opened files` so they remain available to the external app.

## Keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| Ctrl+T / Ctrl+W | New tab / close tab |
| Ctrl+L / Ctrl+F | Address / search this folder |
| Alt+Left / Right / Up | Back / forward / parent |
| F5 | Refresh |
| Enter / F2 / Delete | Open / rename / Recycle Bin |
| Ctrl+C / Ctrl+V | Copy / paste |

## Build and verify

Requires the .NET 10 SDK on Windows. There are no application NuGet dependencies.

```powershell
dotnet build src/FilePoint.Desktop -c Release
dotnet run --project tests -c Release
pwsh -File installer/Build.ps1 -Architecture x64
pwsh -File installer/Build.ps1 -Architecture arm64
```

The prepared icon assets are checked in; normal builds require no icon downloads or Node runtime. To regenerate the artwork from the captured web mapping, run `npm ci --ignore-scripts` followed by `npm run icons` in `tools`. SVG logos are rasterized during this optional preparation step, and the asset manifest records their sources and SHA-256 hashes.

The tests exercise temporary local files, overwrite and recursion protection, cancelled transfers, a simulated authenticated server, and the actual WPF window with 10,000 files, text preview, search, filesystem updates and 720/1180/1440px geometry. They never use saved credentials from another FilePoint app. An authenticated connection to a real server still needs separate live verification.

The file list uses directory enumeration metadata, batched background loading and recycled row visuals. Navigation folders load when expanded; ordinary refreshes retain existing branches. Server folder artwork uses the same authenticated manifest as the web app and falls back to blue folders when unavailable. Preview decoding and transfers run away from the UI thread. This version does not include background synchronization, content indexing, cloud placeholders, or automatic upload of files edited in other apps. Web account appearance settings are not automatically synchronized.


## Settings and updates

Click the **gear beside Search**, or **More > Settings and updates**. The window shows the installed FilePoint Desktop version, last successful check and automatic-check preference. Choose **Update and restart** when an update is available. FilePoint Desktop verifies the matching MSI before installing, then reopens automatically. Finish or cancel transfers first. Portable copies use the ZIP linked through Release notes.

**FilePoint Desktop** is the full file manager. **FilePoint Lite** adds server folders to Windows File Explorer. **FilePoint Server** hosts the files and web interface.


## Customising Home

Open the **Settings** cog and choose **Customise Home**. Select a section on the left, then tick the cards you want to show. Click a card's label to select it; use the arrows to reorder it or **Move to section** to place it elsewhere. You can select several cards with Ctrl or Shift. Create and rename sections with the section buttons. Removing a section keeps its cards in another section.

Use **Settings > Pin folder** to choose local folders and a destination section, or right-click a local/server folder in the file list and choose **Pin folder to Home**. The More menu also offers **Pin current folder to Home**. Choose the destination section when asked. Right-click Home cards for rename, visibility and ordering controls. Drag cards within or between sections, and drag section headings to reorder sections. Click a section heading to collapse or expand it.

The editor also controls columns, compact cards, details, capacity bars and disconnected drives. Click **Save changes** to apply edits or **Cancel** to discard them. **Reset layout** restores the default sections and keeps your pins. Home saves locally with a previous-version backup; server pins stay separate for each signed-in account. Appearance settings, including blur, are stored separately.

### Staying signed in

Keep me signed in is enabled by default when connecting to FilePoint. Your remembered sign-in is protected by Windows encryption for your user account. Desktop renews the server session at startup, every 30 minutes and before updating. Temporary server/network outages retain the saved connection and retry automatically. Use **Disconnect and forget sign-in** to remove it. If the server requires a new verification code, reconnect to complete verification.
