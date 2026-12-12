# How the meter works

[Project](../README.md) · [Windows guide](Guide.md)

## Coverage

The overlay reads local session files written by Codex Desktop and the CLI. It uses an absolute `CODEX_HOME` if configured, otherwise the current user’s `.codex` folder. It scans both `sessions` and `archived_sessions`.

Version 1.2.0 counts `token_usage_record` entries whose model is `gpt-6.3-astra`. A record with a different model does not contribute to either daily number. Matching local subagent usage is included. Response identifiers are used to avoid counting the same response twice. If an identifier is missing, the reader falls back to the local thread and record position.

The reader uses account information from Codex when available. Offline, it falls back to the most recently active local account. Records without account metadata cannot always be attributed to a particular account. Remote sessions that never reach this computer are outside the local total.

## Calculation details

**Total tokens** is the sum of input and output tokens. Cached input is part of input and reasoning is part of output. Each is counted once. The day runs from local midnight to the next local midnight, including new work in sessions that started on an earlier day.

**API value** is an estimate in US dollars. These are the constants in [Meter.cs](../Meter.cs) for this version, in dollars per million tokens.

| Input count for one request | New input | Cached input | Explicit cache writes | Output |
| --- | ---: | ---: | ---: | ---: |
| At most 272,000 | $8.00 | $0.40 | $10.00 | $40.00 |
| Above 272,000 | $16.00 | $0.80 | $20.00 | $60.00 |

The reader subtracts cached input and explicit cache writes before pricing the remaining input. The threshold applies separately to each request. For example, 90,000 new input tokens, 10,000 cached input tokens, and 1,000 output tokens produce an estimate of $0.764 before rounding.

This estimate does not measure subscription charges or an invoice. It excludes tool fees, discounts, and speed multipliers. The built-in rates do not update automatically.

**Weekly remaining** is 100 minus the used percentage of the account-wide Codex window lasting 10,080 minutes. The number stays between 0% and 100%. The five-hour window is ignored. When a reading expires, the overlay shows a dash until a fresh reading arrives.

## Update timing

- The app listens for file changes, batches bursts for about 45 ms, and checks for missed changes during its polling loop.
- Only complete usage records contribute to the total. A running request may appear later, when Codex reports its usage. The overlay cannot display each token as it is generated.
- The reader continues when the panel is hidden. **Exit** stops it. The next launch reconstructs the current day from local records.
- The weekly reading can come from recent session metadata or from a short-lived process running the installed Codex CLI with `app-server --stdio`. The app requests `account/rateLimits/read` on startup, periodically, and after a reset. If the supported CLI path is missing, only session data is available.

## Data and privacy

Session files are opened for shared reading. The parser inspects session metadata and usage records. It does not save conversation text, copy session files, collect API keys, or send logs to the project author. The installed Codex CLI may contact the Codex service to refresh the signed-in account’s limits.

The overlay saves position and scale in `%LOCALAPPDATA%\CodexUsage\position.txt`. Fonts and kitten artwork are bundled. No analytics service, automatic updater, or background service is installed.

## Source map

| File | Purpose |
| --- | --- |
| [Meter.cs](../Meter.cs) | Usage parsing, model filter, pricing, and number formatting |
| [Source.cs](../Source.cs) | Local file discovery, deduplication, and quota lookup |
| [LiveMeter.cs](../LiveMeter.cs) | File notifications, refresh loop, and shutdown |
| [Panel.xaml](../Panel.xaml) and [Dashboard.cs](../Dashboard.cs) | Three-row panel, typography, and kitten expressions |
| [Overlay.cs](../Overlay.cs) | Window sizing, placement, single-instance behavior, and menu |
| [StrawberryTray.cs](../StrawberryTray.cs), [TrayPreview.cs](../TrayPreview.cs), [TrayCard.cs](../TrayCard.cs) | Windows notification icon, hover gestures, and the live preview |
| [Tests](../Tests) | Isolated meter and window tests with synthetic data |
