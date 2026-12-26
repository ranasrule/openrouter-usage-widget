# OpenRouter Usage Widget

[![Latest release](https://img.shields.io/github/v/release/ranasrule/openrouter-usage-widget?label=release)](https://github.com/ranasrule/openrouter-usage-widget/releases/latest)

A tiny Windows desktop widget (single C# file, no dependencies beyond the .NET Framework 4.x runtime that ships with Windows 10/11) that shows your OpenRouter **Usage by Model** as a stacked bar chart — right on your desktop or in the tray.

It polls OpenRouter's analytics API and the credits endpoint, so you can see at a glance what you are spending, which models are responsible, and how many days of credit you have left.

![OpenRouter Usage Widget](docs/screenshot.png)

> **New here?** Follow the step-by-step **[Setup guide](SETUP.md)** — from getting a Management key to a pinned desktop chart and troubleshooting.

## Features

- **Usage by Model** stacked bar chart
  - Ranges: **Today by hour** (24 hourly bars for your local day — hours that haven't happened yet show as $0), last 7 days, last 30 days (hourly data aggregated into *local* days, so "today" is really today), last 12 months (monthly bars)
- Hover a bar for a breakdown; **click a bar to pin its details**
  - Details include spend, tokens and request count per model, plus day totals
- **Balance, burn rate and runway** in the header: remaining credits (`/api/v1/credits`), recent average spend per day, and estimated days of credit left
  - Low-balance alert (tray balloon + red figure) when less than $2 remain or under ~1 day of credit is left
- **Footer**: last update time, current range, today's spend vs. average, month-to-date spend
- **Pin to desktop**: bottom-most, no-activate, click-through window pinned behind all other windows; or leave it unpinned to drag around and resize
- **Whole-window transparency** or **background-only transparency** (per-pixel alpha — the panel fades, text and bars stay solid)
- **Configurable text outline** (toggle + colour) so the chart stays readable over light or dark wallpapers
- **Colour customisation** for background, title, labels, footer, grid, accent, balance and the 12 model series colours
- **Tray icon**: left-click toggles the widget, right-click opens the menu, **Settings…** dialog for everything
- **Start with Windows** (HKCU Run key), configurable refresh interval (1/5/15/30/60 min)
- **Click-through when pinned** — it never steals clicks from the desktop
- Remembers window position, size, range, colours and transparency in `settings.json` next to the exe
- Trims its own working set after each refresh (~1 MB at rest)

### Today view (24 hourly bars, future hours shown as $0)

![Today by hour](docs/screenshot-today.png)

## Requirements

- Windows 10 or 11 (x64)
- An OpenRouter **Management key** with read access (`/api/v1/analytics/query` requires a management key; create it at openrouter.ai → Settings → API keys → Management keys). A normal API key will not work for analytics.

## Build

No Visual Studio or SDK needed — the C# compiler that ships with the .NET Framework is enough.

```bat
build.bat
```

or manually:

```bat
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe -nologo -target:winexe -optimize+ ^
  -out:OpenRouterUsageWidget.exe ^
  -r:System.Windows.Forms.dll -r:System.Drawing.dll ^
  -r:System.Web.Extensions.dll -r:System.Security.dll Program.cs
```

## Run

1. Download `OpenRouterUsageWidget.exe` from the [latest release](https://github.com/ranasrule/openrouter-usage-widget/releases/latest) — or build it yourself with `build.bat` (see above).
2. Run `OpenRouterUsageWidget.exe` — on first launch it asks for your OpenRouter Management key.
3. Right-click the tray icon → **Settings…** to change ranges, refresh interval, transparency, colours and text outline, or pin/unpin, or toggle **Start with Windows**.

The widget also accepts a CLI render mode for testing/CI:

```bat
OpenRouterUsageWidget.exe --render chart.png 7d           :: 1d | 7d | 30d | 12m
OpenRouterUsageWidget.exe --render-demo out.png 30d      :: same, but with synthetic demo data (used for the screenshots here)
OpenRouterUsageWidget.exe --settings-check               :: layout self-check of the settings dialog
```

## Settings

`settings.json` is stored next to the executable:

| Key | Meaning |
| --- | --- |
| `key` | API key, encrypted with Windows DPAPI (current user) |
| `left`, `top`, `width`, `height` | window position and size |
| `pinned` | pinned to the desktop (bottom-most, click-through) |
| `range` | `7d`, `30d` or `12m` |
| `refresh` | refresh interval in minutes |
| `opacity` | whole-window opacity (0.2–1.0) |
| `bgOpacity` | background-only opacity (0.2–1.0); 1.0 = solid |
| `colors` | element colours as `#RRGGBB` (`bg`, `title`, `text`, `footer`, `grid`, `accent`, `balance`, `outline`, `palette`) |
| `outline` | draw the dark text outline |

> **Privacy:** the API key never leaves your machine except to `openrouter.ai`. It is stored DPAPI-encrypted and is never included in this repository (see `.gitignore`).

## How it works

- `POST https://openrouter.ai/api/v1/analytics/query` — usage grouped by `model` with `total_usage`, `tokens_total` and `request_count` metrics, hourly granularity re-bucketed into local days.
- `GET https://openrouter.ai/api/v1/credits` — `total_credits − total_usage` = remaining balance.
- A second analytics query aggregates the current calendar month for the "This month" figure.
- Everything is drawn with GDI+ in a borderless WinForms window. Background-only transparency renders to an offscreen 32bpp ARGB bitmap and is pushed with `UpdateLayeredWindow`. Pinned mode uses `WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW` and keeps itself at the bottom of the z-order.

## Repository layout

```
Program.cs   the whole application (single file)
build.bat    one-line build using the bundled .NET Framework compiler
SETUP.md     step-by-step setup & usage guide + troubleshooting
README.md    this file
LICENSE      MIT
```

## License

MIT — see [LICENSE](LICENSE).
