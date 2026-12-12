# Using Codex Usage on Windows

[Back to the project](../README.md) · [Latest release](https://github.com/nguyenducthinh7705-ux/codex-usage/releases/latest) · [How it works](How-it-works.md)

## Download and run

1. Use **Windows 11 x64** with **.NET Framework 4.8 or newer**. Start Codex Desktop or the Codex CLI under the same Windows account. Complete a request using the supported model, `gpt-6.3-astra`, so Codex has a usage record to read.
2. Download [Codex-Usage-Windows-x64.zip](https://github.com/nguyenducthinh7705-ux/codex-usage/releases/latest/download/Codex-Usage-Windows-x64.zip). The ZIP contains **Codex Usage.exe**, an English quick start, and the font license.
3. In File Explorer, right-click the ZIP and choose **Extract All**. For a permanent installation, put the extracted files in `%LOCALAPPDATA%\Programs\Codex Usage`. You can paste that path into the Explorer address bar after creating the folder.
4. Launch **Codex Usage.exe** from the extracted folder. The pink panel normally appears near the lower-right corner. If it is already running, launching it again brings it back.
5. Drag the center to move it. Drag any corner of the pink frame to resize it. The app remembers both settings.

The app runs without elevation. It creates no service, scheduled task, or startup entry. To start directly in the tray, launch `"Codex Usage.exe" --tray` with no existing instance running.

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
| The usage number stays at zero | Version 1.2.0 counts local `gpt-6.3-astra` records. Finish a request and check that Codex is saving sessions under the same Windows user and Codex home. |
| Tokens and price show a dash | The local session folder or a file may be unavailable. Check `CODEX_HOME` and folder access. Relaunch the overlay if you change an environment variable. |
| The weekly line shows a dash | A current seven-day allowance has not been reported. Sign in to Codex and use it normally. The local CLI integration looks for `%LOCALAPPDATA%\Programs\OpenAI\Codex\bin\codex.exe`. Other installations may rely on session records alone. |
| An in-progress answer does not change the total | Updates follow completed usage records. There can be a delay before Codex emits one. |
| The estimate differs from a bill | The number uses fixed rates for model tokens. It excludes discounts, subscription charges, and tool fees. See [Calculation details](How-it-works.md#calculation-details). |
| The kitten does not animate | The app follows the Windows **Accessibility → Visual effects → Animation effects** setting. |
| I cannot see the panel | Launch the executable again. To reset its location and scale, choose **Exit**, rename `%LOCALAPPDATA%\CodexUsage\position.txt` to `position.backup.txt`, then reopen it. |
| I downloaded the source ZIP and cannot find an EXE | Get the named Windows ZIP from **Releases** or build the source using the commands below. |

## Update or reinstall

Use the [latest Windows ZIP](https://github.com/nguyenducthinh7705-ux/codex-usage/releases/latest/download/Codex-Usage-Windows-x64.zip) for the newest build. To get this exact version again, use [v1.2.0](https://github.com/nguyenducthinh7705-ux/codex-usage/releases/tag/v1.2.0).

1. Right-click the current tray icon and choose **Exit**.
2. Save a copy of the existing executable if you want to roll back.
3. Extract and verify the new release. Replace the files in the same application folder.
4. Launch the updated executable. Keeping the same filename and location preserves the shortcut. The window settings live in a separate folder.

To uninstall, exit the app and remove only its extracted files and shortcut. You may also remove `%LOCALAPPDATA%\CodexUsage\position.txt`. Leave the `.codex` folder intact. It belongs to Codex.

## Build and test

Use the [source for v1.2.0](https://github.com/nguyenducthinh7705-ux/codex-usage/archive/refs/tags/v1.2.0.zip) or a local Git checkout. Open 64-bit PowerShell in the repository root. The scripts were tested with PowerShell 7 on Windows. They require .NET Framework 4.8, including the 64-bit Framework compiler and WPF assemblies. No NuGet restore, Visual Studio installation, or API key is needed.

If PowerShell reports that running scripts is disabled, use the portable Windows ZIP to run the app. For development, use a machine where your administrator allows local PowerShell scripts.

```powershell
.\Test.ps1
.\Build.ps1
& ".\bin\Codex Usage.exe"
```

A passing 1.2.0 run prints `PASS 19` and a successful window suite with exit code 0. The number of animation checks depends on the Windows motion preference. The fixtures in `work\` are synthetic. Tests exercise local updates, the model filter, deduplication, the weekly window, resizing, and tray interactions without driving your mouse.

To build a release, run `.\Package.ps1`. The script runs the tests, compiles the executable, and creates the ZIP and `SHA256SUMS.txt` in `dist\`. A fresh compilation can produce a different hash from the distributed binary. Use the release checksums only for the downloaded release files.

## Report an issue

Use [GitHub Issues](https://github.com/nguyenducthinh7705-ux/codex-usage/issues/new). Include the app version, Windows version, display scaling, expected behavior, and short reproduction steps. If you share a screenshot, remove personal information first. Please do not upload raw Codex records, authentication files, or account identifiers.
