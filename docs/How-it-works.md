# How the meter works

[Project](../README.md) · [Windows guide](Guide.md)

## Coverage

**Codex Desktop and CLI** write session files in `sessions` and `archived_sessions`. The reader uses an absolute `CODEX_HOME` if configured, otherwise the current user’s `.codex` folder. It counts `token_usage_record` entries for `gpt-6.3-astra`, including matching subagent usage. The reader selects the active Codex account when available and falls back to the most recently active local account offline.

**Hermes Agent** stores local usage in `state.db` and writes completed calls to `logs/agent.log`. Version 1.3.0 includes local Hermes profiles and models, even if you run Hermes without Codex. The [setup guide](Guide.md#use-hermes-agent) lists the supported folders. Hermes activity covers the local data in those folders. It may include providers or accounts other than the signed-in Codex account.

## Counting a call once

1. The reader checks complete log lines, including numbered rotations. Codex and Hermes records with the same response ID contribute once. If a provider omits the ID, the reader uses the Codex thread and position or the Hermes timestamp, session, model, sequence, and counts. A missing ID limits cross-app matching.
2. The Windows SQLite library opens Hermes in read-only mode. One transaction captures committed counters, including changes in the write-ahead log. The reader prefers `session_model_usage` and falls back to the main `sessions` counters when detailed main-loop rows are absent. Auxiliary work such as titles and compression has its own counters.
3. For each session and model, logged calls cover the matching database counters. Only an uncovered increase contributes additional tokens. This lets a completed log call appear while a database update is pending. A matching response already counted by Codex also covers its Hermes database entry.
4. The day runs from one local midnight to the next. When the reader stays open, it remembers the previous totals for sessions that span midnight. After a restart it uses retained dated calls where possible. If a lifetime total cannot be split, only confirmed activity contributes and a **+** marks the partial total.

Remote activity without local records cannot be included. Removed logs and sessions can limit what a fresh launch can reconstruct.

## Calculation details

**Total tokens** adds input and output. The Hermes log’s `in` field and Codex input already include cache hits. The Hermes database stores fresh input, cache reads, and cache writes separately, so the reader adds those three fields before adding output. Reasoning is included in output.

**API value** estimates what the tokens are worth in US dollars at standard API rates. The following [GPT-6.3 Astra rates](https://developers.openai.com/api/docs/models/gpt-6.3-astra) apply to both apps. The figures are dollars per million tokens.

| Input count for one request | New input | Cached input | Explicit cache writes | Output |
| --- | ---: | ---: | ---: | ---: |
| At most 272,000 | $8.00 | $0.40 | $10.00 | $40.00 |
| Above 272,000 | $16.00 | $0.80 | $20.00 | $60.00 |

The reader subtracts cached input and explicit cache writes before pricing the remaining input. The threshold applies separately to each request. For example, 90,000 new input tokens, 10,000 cached input tokens, and 1,000 output tokens produce an estimate of $0.764 before rounding.

Hermes sometimes records a subscription-covered call at $0. The overlay still estimates its API value when it knows the model’s rates. The other built-in Hermes rates below are for short requests in USD per million tokens.

| Model | New input | Cached input | Cache writes | Output |
| --- | ---: | ---: | ---: | ---: |
| [GPT-6.2 Astra](https://developers.openai.com/api/docs/models/gpt-6.2-astra) | $8.00 | $0.40 | $10.00 | $40.00 |
| [GPT-6.2 Sol](https://developers.openai.com/api/docs/models/gpt-6.2-sol) | $2.00 | $0.10 | $2.50 | $10.00 |
| [GPT-6.1 Terra](https://developers.openai.com/api/docs/models/gpt-6.1-terra) | $1.00 | $0.05 | $1.25 | $5.00 |
| [GPT-6 Luna](https://developers.openai.com/api/docs/models/gpt-6-luna) | $0.10 | $0.01 | $0.125 | $0.50 |
| [GPT-5.5](https://developers.openai.com/api/docs/models/gpt-5.5) | $5.00 | $0.50 | Reported only | $30.00 |

Above 272,000 input tokens, the reader doubles input and cache rates and multiplies output by 1.5. Cache writes assume 30-minute retention when the record omits the duration. If only database counters are available, the reader can price a single new call from the change in counters. When only a large multi-call total is available, the reader uses the short-request rate as a minimum and adds **+**. It cannot infer individual context sizes from the aggregate.

For models without a built-in rate, the reader uses Hermes’s reported USD cost, then its estimate. If a price is missing, tokens still count. A **+** marks a partial dollar amount and a dash means no price is available. Rates are bundled with the release. Subscription fees, discounts, service tiers, and tool charges can make an invoice differ from the estimate.

**Weekly remaining** is 100 minus the used percentage of the account-wide Codex window lasting 10,080 minutes. The number stays between 0% and 100%. The five-hour window is ignored. The overlay never subtracts local tokens from this percentage. The service accounts for calls made through the same account, including requests routed through Hermes. When a reading expires, the overlay shows a dash until a fresh reading arrives.

## Update timing

- The app listens for file changes, batches bursts for about 45 ms, and checks for missed changes during its polling loop.
- Only complete usage records contribute. The reader checks open logs roughly every 450 ms between notifications and rechecks the database about every three seconds. A running request may appear later, when the client or provider reports usage.
- The reader continues when the panel is hidden. **Exit** stops it. The next launch reconstructs the current day from local records.
- The weekly reading can come from recent session metadata or from a short-lived process running the installed Codex CLI with `app-server --stdio`. The app requests `account/rateLimits/read` on startup, about every two minutes, and after a reset. New Hermes calls routed through Codex can bring the next check forward, with at least 30 seconds between activity-driven checks. If the supported CLI path is missing, only session data is available.

## Data and privacy

Session files and logs are opened for shared reading. The SQLite queries select usage counters, costs, model names, session identifiers, and timing fields. They never query the Hermes messages table. The overlay keeps matching records in memory and does not save conversations, copy session files, collect API keys, or upload logs. The installed Codex CLI may contact the Codex service to refresh the signed-in account’s limits.

The overlay saves position and scale in `%LOCALAPPDATA%\CodexUsage\position.txt`. Fonts and kitten artwork are bundled. No analytics service, automatic updater, or background service is installed.

## Source map

| File | Purpose |
| --- | --- |
| [Meter.cs](../Meter.cs) | Usage parsing, model filter, pricing, and number formatting |
| [Source.cs](../Source.cs) | Local file discovery, deduplication, and quota lookup |
| [HermesLog.cs](../HermesLog.cs) and [HermesDb.cs](../HermesDb.cs) | Incremental log reads and read-only SQLite snapshots |
| [HermesSource.cs](../HermesSource.cs) and [HermesUsage.cs](../HermesUsage.cs) | Profile discovery, duplicate matching, day boundaries, and pricing |
| [LiveMeter.cs](../LiveMeter.cs) | File notifications, refresh loop, and shutdown |
| [Panel.xaml](../Panel.xaml) and [Dashboard.cs](../Dashboard.cs) | Three-row panel, typography, and kitten expressions |
| [Overlay.cs](../Overlay.cs) | Window sizing, placement, single-instance behavior, and menu |
| [StrawberryTray.cs](../StrawberryTray.cs), [TrayPreview.cs](../TrayPreview.cs), [TrayCard.cs](../TrayCard.cs) | Windows notification icon, hover gestures, and the live preview |
| [Tests](../Tests) | Isolated meter and window tests with synthetic data |
