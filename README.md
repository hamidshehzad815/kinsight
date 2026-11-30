<p align="center">
  <img src="assets/kinsight.png" width="96" alt="Kinsight logo" />
</p>

<h1 align="center">Kinsight</h1>

<p align="center">
  A simple, private activity monitor for family Windows PCs.<br/>
  See which apps and websites your kids use, including <b>Incognito / InPrivate</b> browsing, in a password-protected dashboard that looks and feels like part of Windows 11.
</p>

<p align="center">
  <a href="../../releases/latest"><b>⬇ Download for Windows</b></a> ·
  <a href="#install">Install guide</a> ·
  <a href="#faq--troubleshooting">FAQ</a>
</p>

![Kinsight overview](docs/screenshots/overview.png)

## Features

- **Websites:** full link, page title, time spent and visits for Chrome, Edge, Brave, Firefox, Opera and Vivaldi.
- **Private browsing:** pages opened in Incognito / InPrivate / Private windows are recorded too, and marked **Private**.
- **Block private browsing (optional):** one switch turns off Incognito / InPrivate in Chrome, Edge, Brave and Firefox.
- **Apps:** every program used, with time spent and window titles.
- **Real icons:** each program shows its own icon, and each website shows its own logo. If an icon can't be found, its first letter is shown instead.
- **Timeline:** everything in order, hour by hour.
- **Screen time:** totals per hour and per day. When the PC isn't used for a few minutes (you choose how long), that time is marked **Idle** and isn't counted.
- **Multiple children:** filter by Windows account.
- **Alerts:** you're warned if someone closes the tracker or enters a wrong dashboard password.
- **Password protected:** you set a password the first time you open Kinsight, and the dashboard locks itself when not in use.
- **Private by design:** no account and no cloud. Recorded activity never leaves the PC.
- **Native Windows 11 look:** follows your Windows light or dark setting.

| Websites, with every page visited | Timeline (dark mode) |
|---|---|
| ![Websites](docs/screenshots/websites.png) | ![Timeline](docs/screenshots/timeline.png) |

| Settings | First launch: create a password |
|---|---|
| ![Settings](docs/screenshots/settings.png) | ![Setup](docs/screenshots/setup.png) |

![Overview in dark mode](docs/screenshots/overview-dark.png)

## Install

**Requirements:** Windows 10 (version 1809 or newer) or Windows 11, 64-bit. Nothing else is needed. Everything Kinsight uses is either bundled with it or already part of Windows.

### 1. Download
Go to [**Releases**](../../releases/latest) and download `Kinsight-Setup-x.y.z.exe`.

### 2. Run the installer from a parent (administrator) account
- Double-click the installer.
- If Windows shows **"Windows protected your PC"**, click **More info → Run anyway**. This appears because the installer isn't code-signed.
- Click through the installer. It installs Kinsight to `C:\Program Files\Kinsight` and starts it right away.

### 3. Create your password
Kinsight opens when installation finishes. Choose a password (at least 6 characters). From now on, the dashboard opens only with this password.

> Keep the password safe. There's no reset option, because a reset would let anyone at the PC get in. If you forget it, uninstall Kinsight and choose to delete its data, then install it again.

### 4. Give your children standard accounts (important)
In **Windows Settings → Accounts → Family & other users**, make sure each child's account is a **Standard user**, not an Administrator.

With standard accounts, children **can't** stop Kinsight, uninstall it, or read or delete its data. If they close the tray icon from Task Manager, it restarts within seconds and you get an alert.

### 5. Optional: block private browsing
Open Kinsight → **Settings → Block Incognito / InPrivate windows**. Browsers that are already open need to be closed and reopened.

That's it. Kinsight starts with Windows and records activity for every account that signs in.

## Using Kinsight

- **Open the dashboard:** use the Start menu or desktop shortcut **Kinsight**, or double-click the eye icon in the system tray.
- **Pick a period:** Today, Yesterday, 7 days, 30 days, or a custom range (calendar button).
- **Pick an account:** the **All accounts** menu shows one child's activity.
- **Websites:** click a site to see every page visited. Use **Private browsing only** to see just Incognito / InPrivate activity.
- **Lock:** the **Lock** button in the sidebar locks the dashboard. It also locks itself after inactivity (change this in Settings).

## What is recorded

| Recorded | Not recorded |
|---|---|
| App name and window title, with time | Keystrokes or anything typed |
| Website link and page title, with time | Passwords or form contents |
| Whether the window was a private window | Screenshots or the camera |
| Idle time, lock, unlock, sign-out | Messages or file contents |

How websites are detected: Kinsight reads the address bar of the browser window in front using **Windows UI Automation**, the same accessibility technology screen readers use. That's why it also works in private windows, which don't keep any history of their own.

How idle is detected: if the keyboard and mouse aren't used for 5 minutes, that time counts as **idle**, not as app or website use. Idle time starts from the last input, so the 5 minutes of waiting are idle too. You can choose 2, 5, 10, 15 or 30 minutes in **Settings → Tracking**. If your kids watch films, turn on **Count watching videos as screen time**: browsers and video players then get up to an hour without input before counting as idle.

History is kept for 90 days by default; you can change this in **Settings**. Data is stored in `C:\ProgramData\Kinsight`, and only administrators can read it.

**Icons:**
- **App icons** are read from each program's own `.exe` file.
- **Website icons** are downloaded once from the website itself (never through Google or any other service) and saved on the PC. Kinsight never connects to addresses on your home network.
- Turn website icons off in **Settings → Show website icons** to keep Kinsight completely offline.

## FAQ & troubleshooting

<details>
<summary><b>"Kinsight service is not running"</b></summary>

Restart the PC. If it still appears, open **Services** (press Win+R and type `services.msc`). Find **Kinsight Activity Service** and click **Start**. Reinstalling Kinsight also fixes it.
</details>

<details>
<summary><b>A website or private window isn't showing up</b></summary>

- New activity can take up to about a minute to appear. Wait a moment and click the refresh button.
- Only the window **in front** is recorded. Tabs playing in the background aren't counted.
- For the "Private" badge in Chrome, Brave, Opera or Vivaldi, the window needs to show the Incognito/Private icon in its toolbar. Edge and Firefox are detected from the window title.
</details>

<details>
<summary><b>I turned on "Block private browsing" but Incognito still opens</b></summary>

Close **all** windows of that browser (check the system tray as well) and open it again. Browsers only read this setting when they start.
</details>

<details>
<summary><b>The dashboard window is blank or shows a WebView2 message</b></summary>

Install the free [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) ("Evergreen Bootstrapper"). It's already included in Windows 11 and up-to-date Windows 10.
</details>

<details>
<summary><b>Will my child know Kinsight is running?</b></summary>

Yes. Kinsight always shows an eye icon in the system tray that says activity is being recorded. It's designed for open, honest family monitoring, not hidden spying.
</details>

<details>
<summary><b>How do I uninstall?</b></summary>

From a parent (administrator) account, go to **Windows Settings → Apps → Installed apps → Kinsight → Uninstall**. You'll be asked whether to also delete all recorded activity. Uninstalling also removes the "block private browsing" setting.
</details>

## Responsible use

Kinsight is meant for **parents monitoring their own children's accounts** on a PC they own. Tell your family it's running. The tray icon is always visible for that reason. Recording other adults without their knowledge and consent is illegal in many countries. You're responsible for following the laws where you live.

## Build from source

The project is C# / .NET 10 with a plain HTML/CSS/JS dashboard.

```
src/
  Kinsight.Core/      shared models, IPC protocol, password hashing
  Kinsight.Service/   Windows service: database, password check, tracker watchdog, policies
  Kinsight.Agent/     per-user tracker with tray icon (windows, browser URLs, idle)
  Kinsight.App/       dashboard window (WPF + WebView2); UI lives in ui/
installer/            Inno Setup script
```

**How the parts talk:** the service runs as SYSTEM and owns the SQLite database. It starts the tracker in every signed-in user's session. The tracker and the dashboard talk to the service over a local named pipe, which can't be reached from the network.

**Build the installer on Windows:**
```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```
This installs the .NET 10 SDK and Inno Setup if they're missing, then writes `dist\Kinsight-Setup-<version>.exe`.

**Build with GitHub Actions:**
- Every push to `main` builds the installer; it appears as a workflow artifact.
- Pushing a tag like `v1.0.1` also publishes a GitHub Release with the installer attached.

**Work on the dashboard UI (any OS):** the UI runs in a normal browser with sample data from `ui/mock.js`:
```bash
python3 -m http.server 5178 --directory src/Kinsight.App/ui
```
Then open http://localhost:5178/?demo=overview, or http://localhost:5178 to see the password screen.

**Compile on macOS or Linux** (checks the code only; the apps run on Windows):
```bash
dotnet build Kinsight.slnx
```

## License

[MIT](LICENSE)
