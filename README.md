# Claude Usage Widget

A lightweight Windows taskbar widget that shows your current **Claude subscription usage** (Pro/Max) at a glance: a live progress ring for the 5-hour usage block in the notification area, with a full breakdown — including the countdown to the next reset — one click away.

Works on **Windows 10 and Windows 11**.

## What it looks like

- **Tray icon** — a progress ring for the 5-hour block, colored by severity:
  - 🟠 Terracotta — normal usage
  - 🟡 Amber — usage ≥ 75%
  - 🔴 Red — usage ≥ 90% (also used when data can't be fetched)
  - A thin outer arc indicates the 7-day rolling window when its severity differs from the 5-hour one.
- **Tooltip (hover)** — `Claude 60% · resets in 1h 7m`, updated every second.
- **Popup (left-click)** — a large ring with the exact percentage, the 5-hour reset countdown, weekly usage with its reset time, and a *Refresh now* button. Styled to match Claude desktop's usage indicator, with rounded corners on Windows 11.
- **Block reset notifications** — a Windows notification when the 5-hour block resets, and when a new block starts (with its reset time). Clicking it opens the popup. Toggle with *Notify on block reset* in the context menu.
- **Context menu (right-click)** — *Refresh now* / *Notify on block reset* / *Exit*.

## How it works

The widget reuses the credentials stored by **Claude Code** — there is no separate login. On each poll it:

1. Reads `~/.claude/.credentials.json` (the `claudeAiOauth` section) fresh from disk.
2. Refreshes the OAuth access token via `POST https://api.anthropic.com/v1/oauth/token` when it is within ~10 minutes of expiry, using Claude Code's public OAuth client id. Refresh tokens are **single-use and rotate on every refresh**, so the rotated token is persisted back to the credentials file *atomically* (temp file + `File.Replace`, preserving all other sections such as `mcpOAuth`) before anything else can fail.
3. Fetches usage from `GET https://api.anthropic.com/api/oauth/usage?skip_spend=1` — the same endpoint Claude Code itself uses — which returns the 5-hour and 7-day utilization plus reset timestamps.
4. Re-renders the tray icon and tooltip. Polling runs every 5 minutes with a 1-second local countdown tick (no extra API calls), immediate re-poll on wake from sleep, and exponential-ish backoff on errors.

If you run Claude Code concurrently, don't worry: both applications re-read the credentials file before refreshing, so a token rotated by one is picked up by the other within one poll cycle.

### Data & privacy

- No telemetry, no third-party services. The only network calls are to `api.anthropic.com` with your own OAuth token.
- Credentials are never copied anywhere; the widget reads and updates them in place.

## Prerequisites

- Windows 10 (1809+) or Windows 11
- .NET 10.0 runtime (or build a self-contained executable — see below)
- **Claude Code installed and logged in** (`claude` → complete sign-in once). The widget requires the `~/.claude/.credentials.json` file this produces.

## Getting the executable

### Option A: build it yourself

```powershell
git clone <your-fork-url>
cd ClaudeUsageWidget

# Framework-dependent build (needs the .NET 10 runtime installed)
dotnet publish -c Release -r win-x64 --self-contained false /p:PublishSingleFile=true
# Output: bin\Release\net10.0-windows\win-x64\publish\ClaudeUsageWidget.exe
```

### Option B: self-contained single file (no runtime needed, ~70 MB)

```powershell
dotnet publish -c Release -r win-x64 --self-contained true /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true
```

### Option C: CI build

Push to GitHub — the included workflow (`.github/workflows/build.yml`) builds a self-contained executable on every push to `main` and uploads it as an artifact; pushing a tag like `v1.0.0` creates a GitHub Release with the packaged `.zip`.

### Run at login

Either of:

- Press <kbd>Win</kbd>+<kbd>R</kbd>, type `shell:startup`, and place a shortcut to `ClaudeUsageWidget.exe` there.
- Or run once from a shortcut: `powershell -c "New-Item -ItemType SymbolicLink -Path ($env:APPDATA + '\Microsoft\Windows\Start Menu\Programs\Startup\ClaudeUsageWidget.lnk')"`

## Usage

| Action | Result |
|---|---|
| Launch `ClaudeUsageWidget.exe` | Tray icon appears and fetches immediately |
| Hover | Percentage + time until reset |
| Left-click | Popup with ring, countdowns, refresh button |
| Right-click | Menu: Refresh now / Notify on block reset / Exit |
| Block resets / new block starts | Windows notification (click to open the popup) |
| `ClaudeUsageWidget.exe --probe` | Console mode: fetch once and print raw + parsed usage (for debugging) |

## Project structure

| File | Responsibility |
|---|---|
| `Program.cs` | Entry point, single-instance mutex, `--probe` mode |
| `CredentialsStore.cs` | Reads `~/.claude/.credentials.json`; atomic, section-preserving token rotation writes |
| `ClaudeAuthService.cs` | OAuth token refresh, 401-retry semantics, safe refresh-token persistence |
| `ClaudeUsageClient.cs` | Usage endpoint client and snapshot model |
| `WidgetContext.cs` | Tray icon lifecycle, polling, timers, system events, notifications |
| `BlockTransitionTracker.cs` | Detects 5-hour block end / new block transitions (deduplicated) |
| `WidgetSettings.cs` | User preferences in `%APPDATA%\ClaudeUsageWidget\settings.json` |
| `IconFactory.cs` | Dynamic ring icon rendering (GDI+), icon handle cleanup |
| `UsagePopupForm.cs` | The flyout window, Claude-desktop-styled, Win10/11 compatible |

## Troubleshooting

- **"Credentials file not found" / auth error** — run `claude` and log in once; then start the widget. If the widget reports `CRITICAL: refresh token was rotated but could not be persisted`, re-login with `claude` to mint fresh credentials.
- **Icon shows a red ✕** — the usage fetch failed (network or auth). Hover the icon; the popup shows the detailed message. The widget retries automatically with backoff.
- **Percentages seem stale** — usage updates when Claude's backend recomputes it; the widget polls every 5 minutes, and the *Refresh now* button forces an immediate poll.

## License

MIT (add a `LICENSE` file as you prefer).
