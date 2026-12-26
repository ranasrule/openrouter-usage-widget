# Setup guide

![OpenRouter Usage Widget](docs/screenshot.png)

This walks you through getting the OpenRouter Usage Widget running on your own Windows PC, from a fresh clone to a desktop-pinned chart in about five minutes.

---

## 1. What you need

- Windows 10 or 11 (64-bit)
- .NET Framework 4.x — already installed on every Windows 10/11 machine. Nothing to download.
- An **OpenRouter Management key** (NOT a normal API key — see step 2)
- Either:
  - the prebuilt `OpenRouterUsageWidget.exe` (if a release is published), or
  - the source in this repo + `build.bat` (the C# compiler ships with Windows)

---

## 2. Get an OpenRouter Management key

The analytics endpoint this widget uses only accepts Management keys.

1. Sign in at <https://openrouter.ai>
2. Go to **Settings → API keys → Management keys** (direct link: <https://openrouter.ai/settings/management-keys>)
3. **Create key**, give it a name like "Usage Widget", and make sure it has read access to analytics/activity
4. Copy the key (it starts with `sk-or-…`) — you'll paste it into the widget on first run

> A regular `sk-or-v1-…` inference key will return `403 Access denied` on the analytics endpoint. If you see that error, it's the wrong kind of key.

You can also test your key quickly with curl:

```bat
curl -s -H "Authorization: Bearer sk-or-YOUR-KEY" https://openrouter.ai/api/v1/credits
```

If that prints `{"data":{"total_credits":…,"total_usage":…}}` the key works.

---

## 3. Download or build

### Option A — download the release

Grab `OpenRouterUsageWidget.exe` from the repository's **Releases** page and put it in its own folder, e.g. `D:\Tools\OpenRouterWidget\`.

### Option B — build from source

```bat
git clone https://github.com/ranasrule/openrouter-usage-widget.git
cd openrouter-usage-widget
build.bat
```

`build.bat` calls the C# compiler bundled with the .NET Framework and produces `OpenRouterUsageWidget.exe` in the same folder. No Visual Studio, no SDK, no NuGet.

> Keep the `.exe` in its own folder — the widget stores its settings in `settings.json` **next to the exe**.

---

## 4. First run

1. Double-click `OpenRouterUsageWidget.exe`.
2. A small dialog asks for the Management key — paste it and click **Save**.
3. After a second or two the chart appears. The key is encrypted with Windows DPAPI (current user) and written to `settings.json` next to the exe.

The widget also puts an icon in the notification area (system tray — click the `^` chevron if you don't see it).

---

## 5. Using the widget

| Action | Result |
| --- | --- |
| Left-click the tray icon | Show / hide the widget |
| Right-click the tray icon | Menu: Refresh now, Range, Update every, Transparency, Background transparency only, Settings…, Pin to desktop, Start with Windows, Set API key…, Open OpenRouter dashboard, Exit |
| Hover a bar | Tooltip with date, total spend, tokens and requests, and the per-model breakdown |
| Click a bar | Pin that tooltip; click it again (or click elsewhere) to dismiss |
| Hover `Explore ›` and click | Opens openrouter.ai/activity in your browser |
| Drag the window (unpinned) | Move it |
| Drag the window edges / bottom-right corner | Resize it (text, bars and labels scale with the window) |

### Pin it to the desktop

Right-click the tray icon → **Pin to desktop** (or leave *Pin to desktop* checked in Settings).

While pinned the widget sits at the very bottom of the z-order (behind all windows, on the desktop wallpaper), never steals focus and is **click-through** — clicks pass straight to desktop icons or whatever is underneath. Its own right-click menu, tooltips and Explore link are therefore only available while **unpinned**; use the tray icon's menu when pinned.

Move the widget where you want it first (while unpinned), then pin it. Position and size are remembered across restarts.

### Transparency

- **Settings… → Whole-window transparency** fades the entire widget.
- **Settings… → Background-only transparency** fades only the dark panel; text and bars stay solid and keep their full colour. This is the one to use over a light wallpaper.
  - The two modes are mutually exclusive.
  - While background-only transparency is active the widget is drawn as a layered window; a `Win+D` (Show Desktop) may leave it hidden until you left-click the tray icon to toggle it.

If the text is hard to read on a bright wallpaper, keep **Enable text outline** on and set its colour in **Colours** (black for light backgrounds, white for dark ones).

### Colours

**Settings… → Colours** lets you change:

- Background, Title text, Axis / label text, Footer text, Grid lines, Accent (dashed border + Explore link), Balance text, Text outline colour
- **Model series colours** — the 12 colours used for the stacked bars and tooltip swatches, in order of model spend

**Reset colours** restores the defaults. Colours are applied on **OK** and saved to `settings.json`.

### Start with Windows

Right-click the tray icon → **Start with Windows** (or tick the checkbox in Settings). This adds a value to `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` so the widget launches at sign-in.

### Range and refresh interval

- Range: **Today (by hour)** — 24 hourly bars for your local day; hours that haven't occurred yet are shown as $0 so the full 24-hour axis is always visible; **Last 7 days**, **Last 30 days**, **Last 12 months** (monthly bars)
  - Daily ranges are built from hourly UTC data re-bucketed into your **local** calendar days, so the right-most bar is your local "today".
- Refresh: every 1, 5, 15, 30 or 60 minutes. **Refresh now** forces an update.

### Balance, burn rate and runway

The header shows, for example, `Balance $30.84 · ~$14.08/day · ~2.2 d left`:

- **Balance** = `total_credits − total_usage` from `/api/v1/credits`
- **~$/day** = average spend over the last 7 completed days (or the previous month for the 12-month view)
- **d left** = balance ÷ daily burn

If the balance drops below $2, or you have less than ~1 day of credit left, the figure turns red and the tray shows a one-time **"OpenRouter balance low"** balloon. It re-arms once the balance is back above $3.

The footer shows last update time, range, `Today $x (avg $y/day)` and `This month $z`.

---

## 6. Where settings are stored

`settings.json` sits **next to the exe**. It is plain JSON with the API key DPAPI-encrypted:

```json
{
  "key": "AQAAANCMnd8BFdERjHoAwE/Cl+sBAAAA…",
  "left": 1279, "top": -503, "width": 1831, "height": 491,
  "pinned": false, "hasPosition": true,
  "range": "30d", "refresh": 5,
  "opacity": 1, "bgOpacity": 0.4,
  "outline": true,
  "colors": { "bg": "#0D0F12", "palette": "#FA6E32,#F7B500,…" }
}
```

Because the key is DPAPI-encrypted for the current Windows user, `settings.json` is not portable to another machine/account — just paste the key again there.

---

## 7. Command-line options (for testing)

```bat
OpenRouterUsageWidget.exe --render out.png 7d
```

Fetches data and renders the widget to a PNG without showing a window (`1d`, `7d`, `30d` or `12m`). Handy for checking a build or making screenshots.

```bat
OpenRouterUsageWidget.exe --render-demo out.png 30d
```

Renders the same chart with **synthetic demo data** (no API key or network needed) — handy for docs/screenshots.

```bat
OpenRouterUsageWidget.exe --settings-check
```

Writes `settings_check.txt` next to the exe reporting any overlapping or clipped controls in the Settings dialog — useful when editing the layout.

---

## 8. Troubleshooting

| Symptom | Cause / fix |
| --- | --- |
| `Access denied (403)` / "analytics needs a Management key" | You pasted a normal inference key. Create a **Management key** (step 2). |
| `Invalid or expired API key (401)` | Key was revoked or copied wrong. Tray → **Set API key…** |
| Nothing on screen after pinning | It is pinned to the desktop bottom with click-through — look at the wallpaper, or left-click the tray icon to toggle visibility. `Win+D` (Show Desktop) is not supported while background-only transparency is on. |
| Widget invisible after PC sleep / `Win+D` | Left-click the tray icon to bring it back. |
| No balance shown | `/api/v1/credits` failed (network/proxy). The chart still works; balance returns on the next refresh. |
| Chart says `Loading usage data…` forever | No network or invalid key — check the footer message. If pinned, unpin and re-check, or tray → **Refresh now**. |
| Widget vanished after move to another monitor | It may be off-screen. Right-click tray → **Settings…** → untick **Pin to desktop**, or delete `settings.json` while the app is closed to reset position. |
| Settings dialog opens behind other windows | It is shown top-most; if another top-most window covers it, alt-tab to it. |

---

## 9. Uninstall

1. Tray icon → **Exit**
2. Untick **Start with Windows** (or delete `OpenRouterUsageWidget` from `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`)
3. Delete the folder with the exe and `settings.json`
4. Optionally revoke the Management key at <https://openrouter.ai/settings/management-keys>
