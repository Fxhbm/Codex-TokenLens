# Codex-TokenLens

[简体中文](README.md)　·　**English**　·　[MITNC-1.0 · Fxhbm custom version](LICENSE)

**Which project is using the most tokens? Which conversations are still active? When will your weekly quota run out?**

TokenLens is a floating Windows monitor for Codex. Expand projects to see individual conversations, compare usage rates, and set a countdown for an expected reset.

**[Download in English · Windows x64](https://github.com/Fxhbm/Codex-TokenLens/releases/download/v1.1.2/Codex-TokenLens-v1.1.2-en-US-win-x64.zip)**　·　[下载中文版](https://github.com/Fxhbm/Codex-TokenLens/releases/download/v1.1.2/Codex-TokenLens-v1.1.2-zh-CN-win-x64.zip)　·　[All releases](https://github.com/Fxhbm/Codex-TokenLens/releases)

<p align="center">
  <a href="docs/en/dashboard.png"><img src="docs/en/dashboard.png" width="35%" alt="Tibo countdown, weekly quota, recent token usage and time left"></a>
  &nbsp;
  <a href="docs/en/quota.png"><img src="docs/en/quota.png" width="61%" alt="Compare reset timing and set a local countdown"></a>
</p>

> Independently developed software, unaffiliated with OpenAI. All examples use fictional data rendered by the app.

## Getting started

1. Sign in to Codex on Windows x64 and run a task to create a local session log.
2. Download the `en-US` or `zh-CN` zip from [Releases](https://github.com/Fxhbm/Codex-TokenLens/releases/latest), extract it, and run `TokenLens.exe`.
3. If Windows prompts you for a runtime, install [.NET 8 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/8.0).

Both builds share settings and a local cache. Exit the running instance before switching languages or upgrading. The executable is unsigned. Use the release’s `SHA256SUMS.txt` to verify your download.

The first launch scans your local history. After that, TokenLens checks for new usage every three seconds. Drag the title bar to move the monitor or double-click it for compact mode. A solid vertical pin keeps it on top. A tilted outline means it is unpinned. Transitions respect Windows animation settings.

**Reading the monitor**　The dial shows the remaining weekly quota. The token balance marked ≈ is an estimate. Each of the 30 bars represents two minutes in the past hour. Mint highlights the last ten minutes. Hover over a bar for the time range and token count. Open **Details** for the last quota check, the basis of the estimate, and cached usage.

## Projects and conversations

Click **Projects**, then a row to see its conversations. Switch between **Today** and **Last hour** to distinguish the day’s heaviest projects from tasks that are still active.

[![Expand a project, compare the last hour, and collapse the conversation list](docs/en/projects.gif)](docs/en/projects.png)

[Open the full-resolution screenshot](docs/en/projects.png)

- **Shares** use total local tokens for each project and the parent project's tokens for each conversation. Project totals already include their conversations.
- **Today** starts at local midnight and includes usage before any reset that occurred today. **This week** starts at the beginning of the current quota window. Use the arrow keys to switch between focused time filters.
- **Forecasts** use the average rate over the last ten minutes or the last hour. Columns show expected additional tokens over each duration, including a custom interval of 1–1440 minutes. These projections can exceed the remaining quota.
- **Grouping** uses the local Codex project directory, falling back to the working directory. Main conversations are identified by ID. Subagents and background tasks are attributed to their parent conversation when traceable.

## Weekly quota and reset credits

Click the weekly quota or reset credits area to see the credit count, earliest expiration and next scheduled reset. The sliders simulate time elapsed and percentage used. The custom row updates as you drag.

- **Tibo** is an optional, one-time estimate. Enter a local date and 24-hour time, then click **Save time**. A large countdown stays visible in both full and compact modes. Click it to edit or clear it.
- The app reads quota and credit information and never redeems a credit. Check the account page for eligibility, coverage and the actual schedule. See [OpenAI’s reset guide](https://help.openai.com/en/articles/20001498-how-resets-work-in-codex).

## Desktop alerts

| Estimated time reached | Quota restored | Quota exhausted |
| :---: | :---: | :---: |
| [![Amber countdown alert](docs/en/due.png)](docs/en/due.png) | [![Green reset alert](docs/en/restored.png)](docs/en/restored.png) | [![Red exhaustion alert](docs/en/empty.png)](docs/en/empty.png) |
| The timer reached zero. Monitoring continues. | A quota reset was detected. The countdown closes. | Weekly quota reached zero. TokenLens keeps watching for a reset. |

An early reset cancels the pending time alert. If the reset is late, the timer counts up until account data confirms a reset. Alerts stay on top and use system sounds. Monitoring requires the computer to be awake and the app to be running.

The screenshots show real app windows triggered by simulated events. Checks covered dismissal, early and late resets, and duplicate alerts after restarting. Actual timing depends on account updates and local polling.

### Comparing reset times

Suppose a credit restores quota to 100% and immediately starts a new seven-day period. The refill equals the share already used. To compare the time cost of different choices, the simulator uses this formula.

**Adjusted gain in percentage points = percentage used − elapsed hours ÷ 168 × 100**

| Time elapsed | Used | Immediate refill | Adjusted gain |
| ---: | ---: | ---: | ---: |
| 1 day | 100% | 100 pp | +85.7 pp |
| 2 days | 100% | 100 pp | +71.4 pp |
| 3 days | 100% | 100 pp | +57.1 pp |
| 5 days | 100% | 100 pp | +28.6 pp |
| 6 days | 100% | 100 pp | +14.3 pp |
| 6 days | 50% | 50 pp | −35.7 pp |

Adjusted gain is for comparing timing only. The last row would still refill 50 percentage points. A negative value does not deduct quota. If you have work waiting and quota is exhausted, an earlier refill may help. If a scheduled reset is near and work can wait, you may prefer to save the credit.

## Measurement and privacy

- TokenLens reads `sessions` and `archived_sessions` under `CODEX_HOME` or your profile’s `.codex` directory. It counts new tokens, filtering duplicate records and inherited totals. Input includes cached tokens. Reasoning and cache counters are not added again. Deleted or unsynced logs cannot be counted.
- The app reads a local snapshot of `state_5.sqlite`, `session_index.jsonl` and session headers to resolve names and project membership. Changes to Codex’s local data formats may affect grouping.
- Reading compressed `.jsonl.zst` logs requires `C:\Program Files\Git\mingw64\bin\libzstd.dll` from a default [Git for Windows](https://gitforwindows.org/) installation. This library is not bundled. Uncompressed logs work without it.
- Weekly quota comes from the installed Codex client's [read-only quota API](https://developers.openai.com/codex/app-server/). The monitor checks about every 30 seconds, or every 10 seconds near the target or exhaustion. Local logs remain available offline. Only the seven-day window is tracked.
- Account usage can span devices and products. **Remaining tokens and depletion times are estimates.** When quota changes by at least three percentage points over the last hour, TokenLens uses that period to estimate the ratio of tokens to quota. Otherwise it uses available samples from this week. Estimates are withheld until enough data is available. Model choice, caching, and workload can affect the result. See [Codex usage information](https://help.openai.com/en/articles/11369540-using-codex-with-your-chatgpt-plan).
- TokenLens does not upload conversations, project names, or local statistics. The Codex client handles account requests. TokenLens does not read login credentials or start model tasks. Cached counts and reminder settings live in `%LOCALAPPDATA%\Codex-TokenLens`. Review project and conversation names before sharing screenshots.
- To uninstall, exit and remove the extracted folder. You can also remove TokenLens’s local data directory if you no longer need the cache. Keep your original Codex data.

## Build from source

Install the [.NET 8 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) on Windows x64. Run these commands in PowerShell from the repository root.

```powershell
dotnet run --project .\tests\Tests.csproj -c Release
dotnet publish .\TokenLens\TokenLens.csproj -c Release -p:TokenLensLanguage=en -o .\publish\en
dotnet publish .\TokenLens\TokenLens.csproj -c Release -o .\publish\zh
```

Tests use synthetic data. Pass `--en` or `--zh` to override the default language at startup. Use `--projects` to open the project list or `--quota` for the reset planner. No API key is needed.

## License

[MITNC-1.0 · Fxhbm custom version](LICENSE) · © 2026 Fxhbm

**Anthropic, its affiliates, their systems, and anyone acting on their behalf may not use this project for any purpose.** No one may use Claude, Claude Code, the Anthropic API, or other Anthropic tools to process any part of this project or its derivatives, directly or through third parties. This includes submitting snippets, reviewing code, summarizing, training, and evaluation, even with zero data retention. See [Section 2 of the license](LICENSE).
