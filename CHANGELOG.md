# Release notes

## 1.3.0 · Hermes Agent

[Windows ZIP](https://github.com/nguyenducthinh7705-ux/codex-usage/releases/download/v1.3.0/Codex-Usage-Windows-x64.zip) · [Source](https://github.com/nguyenducthinh7705-ux/codex-usage/archive/refs/tags/v1.3.0.zip) · [Setup guide](docs/Guide.md)

- Add Hermes Agent calls to the existing token and API value rows, including the tray preview.
- Combine live call logs with read-only SQLite counters for main sessions, subagents, and auxiliary work. Deduplicate shared response IDs, rotated logs, and overlapping counters.
- Apply cache rates and long-context thresholds per request when available. Mark partial figures with **+** if the records cannot establish a full amount.
- Refresh the existing Codex weekly reading after activity through that account. Other providers keep their own limits.

To upgrade, choose **Exit**, replace the extracted files in the same folder, and reopen **Codex Usage.exe**. Your shortcut, position, and scale carry over.

## 1.2.0 · Strawberry Kitten

[Windows ZIP](https://github.com/nguyenducthinh7705-ux/codex-usage/releases/download/v1.2.0/Codex-Usage-Windows-x64.zip) · [Source](https://github.com/nguyenducthinh7705-ux/codex-usage/archive/refs/tags/v1.2.0.zip) · [Setup guide](docs/Guide.md)

This first public package includes the Windows overlay, a matching tray preview, and the source needed to build and test both.

- Hover over the tray icon, or hold for 0.3 seconds, to read the latest values without reopening the panel.
- Short-click to toggle the overlay. Right-click for the visibility command and **Exit**.
- Drag to move, resize from a corner, and reopen with the same layout.
- Track matching local Codex Desktop and CLI sessions, including archived sessions and requests that cross midnight.
- Read current weekly allowance separately from daily usage. A dash marks an unavailable reading.

The token and cost fields cover `gpt-6.3-astra` only. The cost is an estimate. Usage arrives when Codex emits a record. The Windows binary is unsigned.
