# Monitors & info

A button can show live information. In the editor, open **Show on button** and pick an
**Information**. Tapping still runs the button's action, if it has one (a CPU button can open Task
Manager, for example).

## PC monitors

| Information | Shows |
|---|---|
| **CPU usage** | Total processor usage, as a ring or a bar. |
| **Memory usage** | RAM usage, with "used/total GB", as a ring or a bar. |
| **GPU usage** | 3D engine usage of the GPU, as a ring or a bar. |
| **CPU and memory** | CPU and RAM on the same button, one bar each (and the GPU, if you turn on **Show the GPU too**). With **Show the network too**, it gets two lines with download ↓ and upload ↑ speed. |
| **Disk space** | How much of a drive is used and how much is still free, or every drive, one bar each. |
| **Network** | Download ↓ and upload ↑ speed across all active network adapters (K = KB/s, M = MB/s). |

Gauges change colour with load: **green** up to 60 %, **orange** above 60 %, **red** above 85 %.

- **Ring or bar:** CPU, memory, GPU and a single chosen drive show a ring by default; with **Bar**
  they show the big number with a bar under it.
- **Tall button:** in **CPU and memory** and in **Disk space** with every drive, a button 2 rows tall
  also shows memory "used/total GB" and the free space of each drive. On a small button with many
  drives, the ones that don't fit are left out (in drive-letter order).
- **Disk space** lists only the PC's fixed disks (HDD and SSD); USB sticks and network drives are left
  out. Space is read **every 30 seconds**. If the chosen drive goes away (disk turned off), the button
  shows "No data".

- Values update **every second** while a phone is connected. The PC stops collecting them when no
  phone is connected.
- GPU usage comes from Windows performance counters and needs a reasonably recent graphics driver.
  It shows 0 % when unavailable.
- The **Chart** style (CPU, memory and GPU) draws the last minute's line. The network monitor also
  shows the ping to the gateway when it answers.

## Information

| Information | Shows | Options |
|---|---|---|
| **Clock** | The phone's time and date, digital or analog (hands). | Style (digital or analog); 24-hour (digital only), seconds, date (short, with year or spelled out). |
| **Time progress** | How much of the day, week, month or year has passed, with a bar and what's left. Computed on the phone. | Period (day, week, month, year). |
| **Weather** | Temperature and a weather icon, from [Open-Meteo](https://open-meteo.com) (no account). Updates every 15 min. | City; Fahrenheit. |
| **Weather forecast** | Seven days: weekday, weather icon and low/high, from Open-Meteo. Updates every 15 min. | City; Fahrenheit. |
| **World clock** | The time in other cities, with "tomorrow"/"yesterday" when their day has rolled over. | Cities (several). |
| **Sun & moon** | Today's sunrise/sunset with a countdown and the moon phase, from Open-Meteo. | City. |
| **News feed** | Headlines from an RSS or Atom feed, with each one's age. The PC fetches it. | Feed address; refresh every (seconds). |
| **PC processes** | The apps using the most memory on this PC right now. Refreshes every 15 seconds. | — (no options) |
| **Photo frame** | One photo at a time from a folder on the PC, switching on its own. | Photo folder; switch every (seconds). |
| **Webcam** | One frame at a time from a camera: HTTP snapshot, RTSP through ffmpeg on the PC, or an OBS source/scene (with OBS open and connected). | OBS source (optional), camera address; refresh every (seconds). |
| **Trackpad** | Dragging your finger moves the PC's mouse; the buttons below are left and right click. | — (no options) |
| **Voice dictation** | Speak into the phone's microphone and the text gets typed into the focused app on the PC. | — (no options) |
| **Phone camera** | Streams this phone's camera (or a browser camera over HTTPS/`localhost`) to the PC over a low-latency binary WebSocket (24–30 FPS). On Windows it can register as a native virtual camera **DroidDeck Camera** (from the tray menu) — ready for Zoom, Teams, Meet and OBS — or as an OBS browser source at `http://localhost:4787/api/webcam/page`. Includes front/back lens switching and a **privacy filter** (pauses video showing a DroidDeck card). | — (no options) |
| **Now playing** | Cover, track and artist of what's playing in Windows (Spotify, browser, players). | Tap toggles play/pause (can be turned off in the editor) |
| **AI sessions** | Recent Claude Code, Codex, OpenCode and Antigravity (`agy`) sessions on this PC: folder, model, tokens and how long ago; the running one gets a green dot. | Filter by tool |
| **Site status** | Whether the site answered, the HTTP code and latency (green/red dot). | Site address |
| **Calendar** | Upcoming events from a public .ics calendar, one per row with dividers between them. On a tall button, each event also shows its date (day and month in the left block, weekday and time on the second line) and more events fit. Several addresses can be combined, one per line. For Google Calendar, use the **secret** iCalendar-format address — the public one returns 404 for private calendars. | Calendar address (ICS) |
| **Month calendar** | The current month as a grid, with today highlighted; on a smaller button (under 2×2), it shows today's date big instead. With an optional ICS address, days with events get a little dot on the grid. | First day of the week (Monday or Sunday); show days from other months; optional calendar address (ICS). |
| **Phone calendar** | Upcoming events from the calendars synced on this phone, drawn like the Calendar button. Useful for a corporate calendar with no public/private link: the account only needs to sync on the device. On Android the app asks for calendar read permission the first time; in a browser it is not available. | — (no options) |
| **Notes** | A short text edited in the configurator (the first lines on the button). | Text |
| **Checklist** | A list of items (`[x]` done) edited in the configurator. | Items (one per line) |
| **Command output (PC)** | What a `cmd` command prints. | Command, template, interval. |
| **URL value (PC)** | An address's response, or one field of its JSON. | URL, JSON field, template, interval. |
| **Windows notifications** | A bell with the number of notifications in the Windows notification center. Updates every 3 s. | Only from app (optional). |

- **Template**: `{value}` is replaced by the value. E.g. `Day {value}`, `{value} ★`.
- **Interval**: how often, in seconds, the PC fetches it again (minimum 5, default 60).
- **JSON field**: a path with dots and indexes, like `current.temp` or `items[0].name`. Empty = the
  whole response.
- The command has up to 10 seconds to finish. Examples: `powershell -c "(Get-Date).DayOfYear"`,
  `echo %TIME:~0,5%`.
- When something fails, the button shows a yellow warning with the reason (city not found, missing
  field, HTTP 404...).

!!! info "Command and URL are created on the PC"
    Like hotkeys, buttons that run a command or read a URL on the PC can only be created or changed in
    the [configurator](../getting-started/configurator.md).

### Windows notifications { #notifications }

Counts the notifications waiting in the Windows notification center. **Only from app (optional)** limits
it to one app: type part of its name as Windows shows it in the notifications (`Discord`, `WhatsApp`,
`Outlook`). Empty = all apps.

Windows asks for permission to read notifications the first time. If the button shows **No
permission**, allow it under Windows **Settings → Privacy & security → Notifications** and wait a few
seconds. Clearing notifications on the PC lowers the number.

## AI usage { #ai-usage }

**AI usage (Claude, Codex, OpenCode, Antigravity, LiteLLM, FreeLLMAPI)** shows how much of Claude Code, Codex,
OpenCode or Antigravity (`agy`) you've used, and how much you've spent on your own LiteLLM/FreeLLMAPI gateways. Pick
the **Tool** and what to show:

| Show | What appears | Where it comes from |
|---|---|---|
| **Plan limits** | One bar for the **5-hour** window and one for the **week**, with the percentage used (for **Antigravity**, pick **Gemini**, **Claude/GPT** or **Both**, showing up to 4 bars). A taller button also shows when each one resets ("resets 17:40", "resets Mon 10:00"). | **Claude**: the same query Claude Code's `/usage` makes, with the login it saved on the PC. **Codex**: the latest limits Codex logged on the PC. **Antigravity**: output of `agy usage --json` (5-minute cache). **LiteLLM**: the spend (USD) of the key saved on this PC — in **Usage** mode, just the spend; in **Budget** mode, the spend against the cap, with a bar. **FreeLLMAPI**: this month's tokens/requests against the keys' monthly caps. |
| **Tokens** | The total for **today** and the **last 7 days** ("187M", "7 days: 1.1B"). | The logs the tool keeps on the PC: `~/.claude/projects`, `~/.codex/sessions` and `~/.gemini/antigravity-cli/brain/*/transcript.jsonl` (**Antigravity**); **OpenCode**: its database at `~/.local/share/opencode/opencode.db`; **FreeLLMAPI**: the **month** total, not today/last 7 days. |

- Tokens update every minute; Claude's limits every 5 minutes (Anthropic refuses frequent queries, and
  when it does the button keeps the last value and waits longer). The bars change color like the gauges: green, orange above 60 %, red above 85 %.
- Tokens add up input, output and cache (like `ccusage`). Cache reads are usually most of it, so the
  number is much larger than the text actually exchanged.
- **Weekly pace**: a tick on the week bar marks where usage would be now at a steady pace that ends
  the week at 100 %. If you're spending too fast (the week would end above 110 %), the percentage turns
  **orange**; if you're leaving some unused (below 85 %), it turns **blue**. A taller button also shows the
  projection, like "ends at ~141%". The pace doesn't show in the first hours of the week.
  In a taller button, each bar also shows how much is left free (100% minus what's used).
- "Today" starts at the PC's midnight; "7 days" counts today and the six days before.
- Claude Code must be installed and signed in on the PC running DroidDeck. DroidDeck **only reads** the
  login; it never renews it, so your session isn't kicked out. If it expires, the button asks you to
  open Claude Code. Only the percentages go from the PC to the phone.
- Codex only updates its limits while it runs: the button shows the last value it logged.
- **OpenCode** only shows **Tokens**: it has no plan window of its own — the limits belong to the
  provider/model behind it (Anthropic, OpenAI, your own gateway...), not to OpenCode. Its tokens
  come from its SQLite database (`~/.local/share/opencode/opencode.db`, `session_message`/`session_v2`
  tables on newer versions, `message`/`session` on older ones), read without writing anything
  to that database.
- **LiteLLM and FreeLLMAPI** are queried at the button's address (defaults: LiteLLM at
  `http://localhost:4000`, FreeLLMAPI at `http://localhost:3001`). The **key** is set in the
  **Gateway key** field of the PC configurator itself: it stays encrypted on this PC only and
  never goes to the phone (saving empty clears it). Or set `LITELLM_API_KEY`/`LITELLM_BASE_URL`
  and `FREELLMAPI_API_KEY`/`FREELLMAPI_BASE_URL` in the environment. LiteLLM has its own choice
  (**Show from LiteLLM**): **Usage** (default) shows just the dollar spend, and **Budget**
  shows the spend against the cap (with no cap on the key, you get the spend without a bar);
  FreeLLMAPI shows the month.
- **Several tools in one button**: pick more than one under **Tool** — each gets its own section,
  stacked (OpenCode always shows tokens and LiteLLM in the mode chosen under **Show from
  LiteLLM**; the others follow the chosen mode). If one fails (e.g. the Claude login expired), the error appears in its section
  only, without hiding the others. A tall or wide button fits more sections.
- **Antigravity (`agy`)**: in **Plan limits** mode, DroidDeck runs `agy usage --json` every 5 minutes and lets you pick the quota group (**Gemini**, **Claude/GPT** or **Both**); in **Tokens** mode, it sums `PLANNER_RESPONSE` turns from `transcript.jsonl` under `~/.gemini/antigravity-cli/brain` (skipping `transcript_full.jsonl` to avoid double-counting).
- Different folders: DroidDeck honors `CLAUDE_CONFIG_DIR`, `CODEX_HOME`, `AGY_HOME` and `AGY_CLI_PATH`; for OpenCode,
  `OPENCODE_DB` (the database file), `XDG_DATA_HOME` and `OPENCODE_STATE_HOME`.

!!! warning "Unofficial query"
    Claude's limits come from an internal query, the same one Claude Code uses, with no public
    documentation. If Anthropic changes it, the button shows a warning; tokens keep working.

### Approving AI tool actions { #ai-approvals }

When Claude Code, OpenCode or Antigravity (`agy`) asks permission for a tool (running a command,
editing a file...) — or when OpenCode v2.5+ opens an interactive multiple-choice question — the
prompt shows up on the phone (**Allow / Deny**, **Always allow** on OpenCode, or the question's
option buttons) and the sessions button gets a red badge with how many requests are waiting. If you
answer in the PC terminal instead, the dialog on the phone closes automatically.

To turn it on:

- **OpenCode v2.5+ (automatic)**: no plugin required — DroidDeck reads
  `~/.local/state/opencode/service.json`, subscribes to `/api/event` (SSE) and only intercepts while a
  phone is connected. For legacy OpenCode v1.x, `scripts/ai-permissions/opencode-permission.js` is still
  provided.
- **Claude Code**: copy `scripts/ai-permissions/claude-hook.py` from the repository somewhere
  stable and register a `PermissionRequest` hook in `~/.claude/settings.json` pointing to it
  (the script header has the full snippet, with `timeout` 180). With no phone connected or no answer in
  120 s, it denies.
- **Antigravity (`agy` CLI)**: register `scripts/ai-permissions/agy-hook.py` as a `PreToolUse` hook in
  `~/.gemini/config/hooks.json` (the script header includes the ready-to-paste JSON). By default it only
  prompts on the phone for destructive/remote commands (`git push`, `rm`/`del`, `deploy`, `adb install`,
  mutating MCP tools), automatically honors `--dangerously-skip-permissions`, and returns `ask` when no
  phone is connected so the terminal prompt works normally.

Requests only come in from this PC itself (loopback); answering requires the pairing key, like
any button. In OpenCode's headless mode (`opencode run`) the core auto-rejects without waiting
for the phone — approvals work in the interactive TUI and on the server. Codex doesn't have
phone approvals yet (its sessions show on the button, but approving still happens in its terminal).

## Slider { #volume-slider }

**Slider (volume, brightness, music)** turns the button into a fader: drag your finger on it to change
the value.

| Controls | What moves |
|---|---|
| **PC sound (default output)** | The volume of Windows' default output device. |
| **Microphone (default input)** | The level of the default input device. |
| **An app** | One app's volume (**App process**: the process name without `.exe`, e.g. `Spotify`, `chrome`, `Discord`). Every audio stream of the app changes together. |
| **Volume of an OBS source** | The volume of an [OBS](../integrations/obs.md) audio source, on the same curve as OBS's fader. |
| **Volume of a person on Discord** | The volume of someone in the call with you, 0 to 200 % (100 % is normal). The button shows the person's name. Needs [Discord](../integrations/discord.md) connected. |
| **Monitor brightness** | The brightness of all monitors together. |
| **Song position** | Where the track playing in Windows is; the button shows the time and dragging seeks. |
| **Light brightness** (Smart Life/Tuya, Home Assistant, Philips Hue, Govee, Elgato Key Light) | A bulb's brightness (on Hue, also a whole room). Dragging to zero turns the light off. |

- The slider is **vertical** when the button is taller than wide and **horizontal** otherwise. Give it
  more cells under [Size](actions.md#size) (1 × 3 or 3 × 1, for example) for more precision.
- OBS sources, people in the call and bulbs come in a list from the PC. If the list is empty
  (integration disconnected, nobody in the call), you can type the value or reload.
- Sound and microphone always follow the *current* default device, so they keep working after you
  switch headphones.
- The level also changes from outside (the PC's keys, another button, the app itself); the slider
  catches up within a few seconds. The fill dims while the target is muted.
- An app slider only finds the app while it shows up in Windows' volume mixer, on the default output.
- **Monitor**: external monitors need **DDC/CI** turned on in the monitor's own menu; a laptop panel
  uses Windows brightness.
- **Discord**: Discord doesn't report each person's volume at any time. If you change someone's volume
  directly in Discord, the button may take a while to catch up.
- **Smart Life bulbs**: only the ones with brightness control show up; switches and plugs don't.
- When the target doesn't respond (OBS closed, light off the network), the button shows why instead of
  its name.
- A tap still runs the button's action, if it has one; holding opens the editor. In the PC
  configurator the slider only shows the level, so you can drag the button around.
