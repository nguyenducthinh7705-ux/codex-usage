<p align="center">
  <img src="docs/images/codex-usage-banner.png" width="100%" alt="Codex Usage · Strawberry Kitten. A tiny Windows overlay for Codex.">
</p>

<p align="center">
  <strong><a href="https://github.com/nguyenducthinh7705-ux/codex-usage/releases/latest/download/Codex-Usage-Windows-x64.zip">Download for Windows x64</a></strong>
  &nbsp; · &nbsp; <a href="https://github.com/nguyenducthinh7705-ux/codex-usage/releases">All releases</a>
  &nbsp; · &nbsp; <a href="docs/Guide.md">Setup &amp; troubleshooting</a>
  &nbsp; · &nbsp; <a href="#build-from-source">Build from source</a>
</p>

Codex Usage puts today’s token total, estimated API value, and remaining weekly allowance in a small, always-on-top window. Double-click the panel to tuck it into the Windows system tray. The kitten keeps counting while you work.

**Compatibility** · Windows 11 x64, .NET Framework 4.8 or later, and local Codex Desktop or CLI session files. Version 1.2.0 counts `gpt-6.3-astra` usage records. The weekly percentage covers the Codex account.

## Get started

1. [Download Codex-Usage-Windows-x64.zip](https://github.com/nguyenducthinh7705-ux/codex-usage/releases/latest/download/Codex-Usage-Windows-x64.zip). On the release page, choose this named asset under **Assets**. The source archives are for building the app yourself.
2. Right-click the ZIP, choose **Extract All**, and keep the extracted folder somewhere permanent.
3. Open **Codex Usage.exe**. Use Codex as usual. The numbers update when Codex writes new usage records.

No administrator privileges, package manager, or separate API key are required. This build is unsigned. [Check its SHA-256 hash](docs/Guide.md#verify-a-download) before opening it, or build it from the source below.

<img src="docs/images/desktop-and-tray.png" width="100%" alt="The desktop widget and the matching tray preview showing sample values of 12.66M tokens, $7.72 estimated API value, and 80% left.">

## Make it yours

| To do this | Use this gesture |
| --- | --- |
| Move or resize | Drag the center or pull a corner of the pink frame. |
| See the exact token count | Hover over the token number. M means million and B means billion. |
| Pet the kitten | Hover over her face or click her forehead. She smiles and sends up a heart when Windows animations are enabled. |
| Hide the overlay | Double-click the center, or right-click and choose **Hide to tray**. |
| Peek at the numbers | Hover over the tray kitten or hold the left mouse button for at least 0.3 seconds. Move away to dismiss the card. |
| Show or hide the panel | Give the tray kitten a short left-click. |
| Stop tracking | Right-click the kitten or the overlay and choose **Exit**. |

To find the app through Windows Search, [add a Start menu shortcut](docs/Guide.md#add-a-start-menu-shortcut). Opening the executable again brings back the running instance.

## What the numbers mean

- **Total tokens** adds input and output tokens from matching local sessions since local midnight. Cached input and reasoning count once.
- **API value** is a dollar estimate using the rates built into this version. Your subscription, invoices, and tool charges may differ.
- **Weekly remaining** shows the available portion of the account’s seven-day Codex window. A dash means there is no current reading.

A response can be underway before Codex reports usage. The overlay cannot count records that have not reached the machine. [How it works](docs/How-it-works.md) explains timing, model coverage, pricing assumptions, and privacy.

## Build from source

Download the [v1.2.0 source archive](https://github.com/nguyenducthinh7705-ux/codex-usage/archive/refs/tags/v1.2.0.zip), extract it, and open 64-bit PowerShell in the folder containing `Build.ps1`. You can also clone the repository with Git.

```powershell
.\Test.ps1
.\Build.ps1
& ".\bin\Codex Usage.exe"
```

The scripts use the .NET Framework compiler included with the supported Windows setup. The tests use synthetic sessions and invisible windows. They do not need a Codex account. To build a portable ZIP and checksum file, run `.\Package.ps1`. See the [build guide](docs/Guide.md#build-and-test) for expected results.

## Project notes

- [Version history](CHANGELOG.md) · [Report a problem](https://github.com/nguyenducthinh7705-ux/codex-usage/issues/new)
- Please leave personal session logs, account details, and credentials out of public issues.
- The app bundles [Nunito](https://github.com/googlefonts/nunito) Bold and Black under the [SIL Open Font License](Fonts/OFL.txt). The kitten artwork is part of this project.
- Codex Usage is an independent community project. It is not affiliated with or endorsed by OpenAI.
