# Using Codex Usage on Windows

[Back to the project](../README.md) · [Latest release](https://github.com/nguyenducthinh7705-ux/codex-usage/releases/latest) · [How it works](How-it-works.md)

## Download and run

1. Use **Windows 11 x64** with **.NET Framework 4.8 or newer**. Run Codex Desktop, the Codex CLI, or Hermes Agent under the same Windows account as the overlay.
2. Download [Codex-Usage-Windows-x64.zip](https://github.com/nguyenducthinh7705-ux/codex-usage/releases/latest/download/Codex-Usage-Windows-x64.zip). The ZIP contains **Codex Usage.exe**, an English quick start, and the font license.
3. In File Explorer, right-click the ZIP and choose **Extract All**. For a permanent installation, put the extracted files in `%LOCALAPPDATA%\Programs\Codex Usage`. You can paste that path into the Explorer address bar after creating the folder.
4. Launch **Codex Usage.exe** from the extracted folder. The pink panel normally appears near the lower-right corner. If it is already running, launching it again brings it back.
5. Drag the center to move it. Drag any corner of the pink frame to resize it. The app remembers both settings.

The app runs without elevation. It creates no service, scheduled task, or startup entry. To start directly in the tray, launch `"Codex Usage.exe" --tray` with no existing instance running.

## Use Hermes Agent

1. Start Hermes normally. The overlay finds the Windows data folder at `%LOCALAPPDATA%\hermes`, including named folders under `profiles`. If you use a custom home, launch the overlay with the same absolute `HERMES_HOME` as Hermes. The overlay also recognizes `HERMES_DATA_DIR_SUFFIX` and the older `%USERPROFILE%\.hermes` location.
2. Complete a request in Hermes. Hover over **Total tokens** to see the exact combined count. A request can include several model calls. Each completed call can update the same three-row panel and tray preview.
3. Leave the overlay running or hide it in the tray. A session that continues across midnight contributes only its new activity to the next day when the records allow the reader to separate the days.

No setting, API key, or Python installation is needed for the overlay. If you use only Hermes, the two daily values still work. **Weekly remaining** needs a Codex account reading.

For a custom home, exit the current overlay first. In the folder containing the executable, run these commands in PowerShell, substituting your Hermes data folder.

```powershell
$env:HERMES_HOME = 'D:\My Hermes Data'
& '.\Codex Usage.exe'
```

## Verify a download

The Windows executable is unsigned. Download **SHA256SUMS.txt** from the **same release** as the ZIP. Open PowerShell in your Downloads folder and run the following command.

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath ".\Codex-Usage-Windows-x64.zip"
```

Compare the full hash with the ZIP entry in the checksum file. The letter case does not matter. If the hashes differ, stop and download the matching files again. After extraction, you can also compare the executable with its own entry.

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath ".\Codex Usage.exe"
```

A matching hash confirms that your copy matches the published artifact. If Windows or an organization policy prevents execution, follow the policy or review the source and build it locally.

## Add a Start menu shortcut

1. Keep the extracted application in its permanent folder.
2. Right-click **Codex Usage.exe**, choose **Show more options**, then **Create shortcut**.
3. Rename the shortcut **Codex Usage**.
4. Press **Win + R**, enter `shell:programs`, and press **Enter**.
5. Move the shortcut into that folder. Press **Win** and search for **Codex Usage**.

To start hidden, add a space followed by `--tray` after the closing quote in the shortcut’s **Target** box. Leave the regular shortcut unchanged if you prefer to see the panel immediately.

## Work from the tray

- Double-click the middle of the panel to hide it. Look under the **^** arrow if Windows keeps the kitten in the tray overflow.
- Hover over the tray kitten or hold the left button for 0.3 seconds. The preview stays open while the pointer remains over the icon and updates as new usage arrives. Release a long press to keep the overlay in its current state.
- A quick left-click toggles the panel. Right-click to show or hide it, or choose **Exit** to stop the reader and remove the icon.

## Troubleshooting

| Symptom | What to check |
| --- | --- |
| The usage number stays at zero | Finish a call. Codex needs matching `gpt-6.3-astra` usage records. Hermes needs a local `state.db` or `logs\agent.log` with usage data. Check the Windows user and the home folders. |
| Tokens and price show a dash | Check access to `CODEX_HOME` or `HERMES_HOME`. Exit and relaunch the overlay after changing an environment variable. |
| I see a + after a value | The number is partial. A database may be busy, a lifetime count may span two days, or some calls may lack a price or an individual context length. Hover over the value for details. |
| I see tokens but the price is a dash | No reliable dollar amount is available for these calls yet. The reader uses built-in model rates or reported Hermes amounts. |
| The weekly line shows a dash | A current seven-day allowance has not been reported. Sign in to Codex and use it normally. The local CLI integration looks for `%LOCALAPPDATA%\Programs\OpenAI\Codex\bin\codex.exe`. Other installations may rely on session records alone. |
| An in-progress answer does not change the total | Usage arrives after Codex or Hermes writes a completed record. Some providers delay or omit usage. |
| The estimate differs from a bill | Subscription-covered calls can still have a positive API value. Discounts, tool fees, and service tiers can also affect your bill. See [Calculation details](How-it-works.md#calculation-details). |
| The kitten does not animate | The app follows the Windows **Accessibility → Visual effects → Animation effects** setting. |
| I cannot see the panel | Launch the executable again. To reset its location and scale, choose **Exit**, rename `%LOCALAPPDATA%\CodexUsage\position.txt` to `position.backup.txt`, then reopen it. |
| I downloaded the source ZIP and cannot find an EXE | Get the named Windows ZIP from **Releases** or build the source using the commands below. |

## Update or reinstall

Use the [latest Windows ZIP](https://github.com/nguyenducthinh7705-ux/codex-usage/releases/latest/download/Codex-Usage-Windows-x64.zip) for the newest build. To get this exact version again, use [v1.3.0](https://github.com/nguyenducthinh7705-ux/codex-usage/releases/tag/v1.3.0).

1. Right-click the current tray icon and choose **Exit**.
2. Save a copy of the existing executable if you want to roll back.
3. Extract and verify the new release. Replace the files in the same application folder.
4. Launch the updated executable. Keeping the same filename and location preserves the shortcut. The window settings live in a separate folder.

To uninstall, exit the app and remove only its extracted files and shortcut. You may also remove `%LOCALAPPDATA%\CodexUsage\position.txt`. Leave the Codex and Hermes data folders intact.

## Build and test

Use the [source for v1.3.0](https://github.com/nguyenducthinh7705-ux/codex-usage/archive/refs/tags/v1.3.0.zip) or a local Git checkout. Open 64-bit PowerShell in the repository root. The scripts were tested with PowerShell 7 on Windows. They require .NET Framework 4.8, the 64-bit Framework compiler, WPF assemblies, and the Windows SQLite library. No NuGet restore, Visual Studio installation, or API key is needed.

If PowerShell reports that running scripts is disabled, use the portable Windows ZIP to run the app. For development, use a machine where your administrator allows local PowerShell scripts.

```powershell
.\Test.ps1
.\Build.ps1
& ".\bin\Codex Usage.exe"
```

A passing run prints `PASS 19`, a successful Hermes suite, and a window suite with exit code 0. The number of animation checks depends on the Windows motion preference. The fixtures in `work\` are synthetic. Tests cover concurrent appends, SQLite transactions, rotated logs, pricing, day changes, the weekly window, resizing, and the tray preview without driving your mouse.

To build a release, run `.\Package.ps1`. The script runs the tests, compiles the executable, and creates the ZIP and `SHA256SUMS.txt` in `dist\`. A fresh compilation can produce a different hash from the distributed binary. Use the release checksums only for the downloaded release files.

## Report an issue

Use [GitHub Issues](https://github.com/nguyenducthinh7705-ux/codex-usage/issues/new). Include the app version, Windows version, display scaling, expected behavior, and short reproduction steps. Remove personal information from screenshots. Please keep logs, session records, databases, authentication files, and account identifiers private.
