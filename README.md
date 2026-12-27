<img src="src/Terminus/Resources/terminus.png" width="96" alt="Terminus logo">

# Terminus

A **free, light and local** process manager for Windows, with a global right-click:
hold **Ctrl + Shift** and **right-click any application** → **Close process**.

- One self-contained `Terminus.exe` that installs itself in the folder you choose. No .NET to install, no administrator rights.
- No ads, no account, **no telemetry**. The only network access is an optional, anonymous check for new versions (see [Updates](#updates)).
- Uses Windows APIs only (`TerminateProcess`, `WM_CLOSE`, Restart Manager, the Service Control Manager…). It never calls `taskmgr.exe`, `taskkill.exe` or the Windows 11 developer option "End task".
- Safe by design: it refuses to close what Windows needs, and always asks before forcing anything to stop.

## Install

Terminus is a single file that installs itself on its first launch.

1. Open the [**latest release**](https://github.com/Skyarz31/Terminus/releases/latest).
2. Under **Assets**, download **`Terminus.exe`** (about 76 MB: it contains .NET).
3. Double-click `Terminus.exe`.
4. **If Windows SmartScreen shows "Windows protected your PC":** the file is not code-signed yet. Click **More info**, then **Run anyway**.
5. Terminus shows where it will be installed (`C:\Users\<you>\AppData\Local\Programs\Terminus` by default, another folder with **Browse**). Click **Install**: it copies itself there as `TerminusTaskManager.exe` (Discord takes `Terminus\Terminus.exe` for a game), adds a Start menu shortcut and starts. You can then delete the downloaded file.
   Prefer to keep it portable? Choose **Do not install**: it runs from where it is.
6. On the first launch Terminus picks your Windows language (12 languages are available) and opens its main window. A Terminus icon appears in the notification area.
7. Try it: hold **Ctrl + Shift**, **right-click** any window, and choose **Close process**.

**Optional: check your download.** Each release has a `SHA256SUMS.txt` file. In PowerShell, from the folder that contains the exe:

```powershell
Get-FileHash .\Terminus.exe -Algorithm SHA256
```

The hash printed must match the one in `SHA256SUMS.txt`.

**Optional: start with Windows.** Open **Settings → System** and turn on **Launch Terminus when Windows starts** (or use the **Checks** page, whose **Start with Windows** item can fix it with one click). Terminus then starts hidden in the notification area. If the exe is later moved or deleted, Terminus repairs its own startup entry the next time you run it from its new place.

**Optional: pin it.** Right-click the running Terminus window in the taskbar → **Pin to taskbar**.

### Requirements

- Windows 10 version 22H2 or Windows 11, 64-bit (x64).
- Nothing else to run the downloaded `Terminus.exe`. (You only need the .NET 8 SDK to [build it yourself](#build-from-source).)

### Update

Terminus updates itself **only when you click**: see [Updates](#updates). To update by hand instead: right-click the Terminus icon in the notification area → **Quit**, start the new `Terminus.exe` and click **Install** (or, if you kept it portable, replace your file with the new one). Your settings and history are kept (they live in `%LocalAppData%\Terminus`).

### Uninstall

1. Right-click the Terminus icon in the notification area → **Quit**.
2. In **Settings → System**, turn off **Launch Terminus when Windows starts** first.
3. Delete `TerminusTaskManager.exe` (by default in `%LocalAppData%\Programs\Terminus`) and its Start menu shortcut.
4. Optional: delete `%LocalAppData%\Terminus` to remove the settings, log and history.

Nothing else is installed: no service, no driver. In the registry there is only the optional *Start with Windows* entry and, once a notification has been shown, the small entry Windows itself needs to display it (under `HKCU\Software\Classes\AppUserModelId` and `CLSID`).

## Shortcuts

| Shortcut | Action |
|---|---|
| Ctrl + Shift + right-click | Close menu on any application (can be changed in Settings) |
| Ctrl + Alt + Esc | Show / hide Terminus (can be changed) |
| Ctrl + F | Search |
| F5 | Refresh |
| Del / Shift + Del | Close / force-stop the selection |
| Enter | Process details |

## Features

- **"Why is my PC slow?"**: one button measures the PC for a few seconds and answers in one sentence (memory, processor, a program using a full core, disk, graphics card, full Windows drive), with one button to act.
- **Preview before closing a group**: when a row also contains other programs (a terminal started by an editor, a game started by a launcher), Terminus lists them first. During a search, only the matching programs are ever closed.
- **Close a single window** of a program that has several, from the global right-click or the list.
- **Process list** grouped by application, as a tree or flat. *Simple* mode (applications, background programs, a **Close** button, no PIDs or paths) and *Detailed* mode (choose your columns). The three sections are Applications, Background processes and Windows processes, with a heat map.
- **Load colors**: CPU, memory, read/write, network and GPU cells go from yellow to orange to red as a process uses more (a fully busy core is already orange). The GPU tooltip shows which engine (3D, video encode…) the percentage comes from.
- **Details**: publisher, signature, path, command line, user, integrity level, mini graphs.
- **Safety badges**: *Critical system*, *Careful*, *Safe to close*, each with an explanation. Processes Windows needs get a padlock and a blue bar; Terminus refuses to close them.
- **"Check this" flag** (purple banner and tooltip) for suspicious processes: a fake Windows process name, an invalid signature, an unsigned program started from Temp or Downloads, a fake `.pdf.exe` document, unusual behaviour… These are hints, not proof.
- **Who is using this file?** Drag and drop a file (Restart Manager).
- **Connections**: TCP/UDP connections per process, search by exact port, close a connection.
- **Performance** (like Task Manager): CPU, memory, each disk, each network adapter and each GPU, with a 60-second graph. Expert mode adds threads, cache, committed memory, disk response time, IPv6/MAC/gateway, GPU driver…
- **Startup page**: everything that starts with Windows, in one place, with an on/off switch:
  - `Run` registry keys and the Startup folders,
  - scheduled tasks that run at sign-in (NordVPN, OneDrive…),
  - Microsoft Store apps that start with Windows (the same state as the Task Manager),
  - third-party services set to start automatically (Windows' own services are left out).
  Switching a service off sets it to manual start; it stays in the list so you can switch it back on.
- **Services** page, with the PID of the process hosting each one (useful for `svchost`).
- **Local history** (SQLite, **30 days** by default: one system sample every 10 s, the 5 busiest processes every minute), per-program rules, anomaly detection.
- **Diagnostic report**: a .zip (summary, log, errors, settings, history as CSV) exported on demand from **Settings → About**, or created automatically on an error and once a day. It stays on your PC; Terminus never sends it anywhere.
- **Expert mode** (**Settings → Expert mode**): PID, disk and network details, connections, history, services, priorities and rules. Off by default to keep the app simple.
- **Look**: inspired by Apple's design, with four themes in **Settings → Appearance**: System, Light, Dark and **Vice City** (the default: blue `#395FCE`, pink `#FF8395`), the same ones as Wander and SZ Uninstaller. All colors are in `Views/Skin.cs`; the logo is drawn by `tools/logo/make_logo.py`.
- **12 languages**: Français, English, Español, Português (Brasil), Deutsch, Italiano, Русский, Polski, Türkçe, 한국어, 简体中文, 繁體中文. Change it in **Settings → Appearance → Language**; the whole interface switches at once, with no restart. Only the action log (`log.txt`) stays in French.
- **Checks page**: the state of what Terminus needs (Windows version, global right-click, shortcut, start with Windows, administrator rights, data folder), with **Fix**, **Apply all** and **Check again**. Nothing changes without a click.
- Notification-area icon and **alerts**: a background program that keeps a full core busy (never the program in front), memory almost full, and a program that adds itself to the Windows startup (with a button to switch it off). Each can be turned off in **Settings**.
- **Works with Wander** (the file explorer, formerly Quai): right-click a running program in Wander → **Close the program**, and Wander hands it to Terminus, which closes it exactly like its own *Close process* (protected programs refused, a forced stop always confirmed). Wander first makes sure it is talking to the real Terminus: see *Safety*.

## Updates

- When a newer release exists, **a notification appears once** for that version (click it to open the Versions window), the version number at the bottom left becomes a **filled colored "↑ x.y.z" pill**, and the notification-area tooltip says so. Terminus looks again every hour while it runs. Click it to open the **Versions** window: one card per published release (date, size, notes) with **Update**, **Reinstall** or **Go back to this version**. Going back is as easy as updating, and your settings are kept.
- **Version numbers restarted at 0.9.0** in December 2026: the first releases had been numbered 1.0.0 to 1.8.1, too high for a program that had not reached its real 1.0 yet. Terminus never offers those old releases as updates. If you have one of them, install the latest release once, by hand or from its **Versions** window.
- After an update, a **What's new** window appears once (the notes are embedded in the program, no network needed).
- **Nothing is installed without your click, and Terminus never asks for administrator rights.** If its folder is not writable it says so. No telemetry.
- The automatic check makes **at most one anonymous request to `api.github.com` every 12 hours** (User-Agent `Terminus/<version>`, nothing that identifies your machine). Turn it off in **Settings → About**; the **Check for updates** button stays available.
- Before replacing anything, Terminus checks that the file comes from a **stable release of this repository**, over https from a GitHub host, that it has exactly the **published size and SHA-256**, and that it is a Windows executable reporting **the right version**. If any check fails, nothing is replaced and the temporary file is deleted. The previous exe is kept as `Terminus.exe.old` until the next start.
- Headless install, for scripts and tests: `Terminus.exe --install-version 0.9.0 [--no-restart] [--out result.txt]`.
- Diagnostic: `Terminus.exe --list-startup --out list.txt` writes everything the Startup page would show, without opening a window.

## Safety

- **Never closed**: System, Registry, smss, csrss, wininit, winlogon, services, lsass, dwm, fontdrvhost, svchost, and Terminus itself.
- `explorer.exe`: a special warning and a mandatory confirmation.
- A **confirmation is always asked** before a forced stop (menu, global right-click, the Del key, escalation after a soft close), with no "don't ask again" option.
- The PID, name and start time are re-checked on the same handle before acting, so a reused PID is never mistaken for another process.
- Terminus runs as a normal user (`asInvoker`). Administrator mode is optional, goes through UAC and is never silent. No kernel driver.
- Local log: `%LocalAppData%\Terminus\log.txt`.
- **Wander channel**: a named pipe open to your Windows account only (`\\.\pipe\Terminus.Bridge.<your SID>`), nothing on the network. Terminus creates a random 256-bit key once, in `%LocalAppData%\Terminus\bridge.key` (readable by your account only). Wander asks a fresh random question, and Terminus must answer with an HMAC-SHA256 of it made with that key; a program that merely calls itself `Terminus.exe` cannot. Wander's request to close a program is signed the same way, and the caller's exe must be Wander's (or Quai's). The key never travels on the pipe. **Limit:** a malicious program already running under your account could read that key; it could also close your programs without Terminus, so the channel gives it nothing more. For the same reason, a Terminus running as administrator refuses every request from this channel.

## Known limits (honestly)

- **Applications running as administrator**: Windows (UIPI) stops a non-elevated program from intercepting or closing them. Terminus then offers **Relaunch as administrator**.
- **Protected processes**: Windows refuses access to some processes, even as administrator.
- **svchost**: all protected. Use the Services page to act service by service.
- **Windows 11 taskbar**: the right-click there is identified through UI Automation, on a best-effort basis. When Windows does not provide the information, Terminus says so and does not simulate anything; use the shortcut directly on the window instead.
- **Network per process**: only the number of connections is shown (throughput per process needs ETW, hence administrator rights). **GPU per process** is an estimate from the Windows performance counters.
- **"Check this" is not an antivirus**: these are simple hints, never proof. There can be false positives (a legitimate unsigned program started from Downloads) and false negatives. Terminus never closes anything automatically.
- **Fake Windows processes**: protection by name (`svchost`, `lsass`…) only applies to the real file: in `System32` and signed. A namesake anywhere else (Temp, Downloads, even `C:\Windows\Temp`) or unsigned is flagged "Check this" and can be closed after confirmation. If the path is unknown, Terminus protects it to be safe. A process that Windows itself marks as *critical* always stays protected (stopping it would cause a blue screen). The same rules exist for Linux and macOS names (`systemd`, `init`, `launchd`…), but Terminus only runs on Windows.
- **Close with child processes**: the stop is forced, with a confirmation.
- **Not included**: kernel driver, kernel sensors, MCP server, disk SMART.

## Build from source

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows 10/11 x64.

```powershell
git clone https://github.com/Skyarz31/Terminus.git
cd Terminus

dotnet build
dotnet test
dotnet run --project src/Terminus
```

The debug build is in `src/Terminus/bin/Debug/net8.0-windows10.0.17763.0/Terminus.exe`.

**Debug builds are locked**: they can never close, slow down or reconfigure a program, a service or a startup entry of your PC (see `src/Terminus/Native/TestLock.cs`). To try the closing features, put sacrificial programs in a folder and name it in the `TERMINUS_TEST_VICTIMS` environment variable. Refused actions are written to `test-lock.log` in the data folder.

To produce the same single compressed file as the releases:

```powershell
dotnet publish src/Terminus -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist
```

### Translations

The texts are in `tools/strings.pipe` (French + English) and `tools/lang/<code>.pipe` (the other languages). `tools/make-strings.ps1` assembles them into `src/Terminus/Resources/Strings.tsv`, and a test checks that every language is complete and keeps the same `{0}` / `{1}` placeholders.

```powershell
powershell -NoProfile -File tools/make-strings.ps1
```

### Publishing a release (maintainers)

1. Change `<Version>` in `src/Terminus/Terminus.csproj` and create `release-notes/<version>/en.md` (+ `fr.md`) **before** building: these notes are embedded in the program.
2. Commit and push to `main`: a new version number is published without any other step, and its `vX.Y.Z` tag is created with the release (pushing the tag yourself works too). The `release.yml` workflow runs the tests, publishes the exe, generates `SHA256SUMS.txt` and `release-notes.json` (`tools/make-release-assets.py`), creates the release as a **draft**, uploads the three files, then publishes it.
3. Every release must therefore contain `Terminus.exe`, `SHA256SUMS.txt` and `release-notes.json`. A version without `Terminus.exe` is listed as unavailable in the Versions window.

## License

Terminus is released under the [MIT License](LICENSE) © 2026 Skyarz.

The interface uses [WPF-UI](https://github.com/lepoco/wpfui) (MIT). Terminus is inspired by the ergonomics of Argus, with no code, text or icon taken from it.
