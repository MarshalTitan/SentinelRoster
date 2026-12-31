# Sentinel Roster

Compare characters across FFXIV clients on the same computer. Each client records its own character and reads the others locally. No account, remote server, game inputs or Hub installation are required.

## Get started

1. Add the [Sentinel catalog](https://raw.githubusercontent.com/MarshalTitan/Sentinel/main/repo.json) to Dalamud and install Sentinel Roster. Enable it in every client under the same Windows user.
2. Log in and enter `/sroster`. Allow a few seconds for the first observation and for other windows to pick up the change. The plugin also records changes with the panel closed.
3. Click a card header or open **Characters** to set a nickname, group, favorite, numeric sort order and tracker pin. Enter a group in the dashboard search to show its members. Use the filter for online, offline, favorites or pinned characters.
4. Enable **Privacy** or use `/sroster privacy` before streaming. This hides names, private character labels, worlds, custom reminders and companion details in this Roster window and its tracker. Other clients and other plugins keep their own privacy settings.
5. In **Tracker**, choose the second line, switch on the overlay and pin characters. Drag the header to move, use the lower corner to resize and lock it when ready. The header has its own opacity, minimize, restore and close controls. `/sroster overlay` toggles visibility. **Appearance** offers Modern 3 Obsidian and Modern 2, text sizing and main-window preferences.

## Optional movement monitoring

On each sending client, enable Hub movement diagnostics and **Client alerts → Integration → Share movement with local Roster clients**. On a viewing client, enable **Client alerts → Dashboard fields → Movement speed and provider**. Both switches default off. Restoring a layout cannot grant permission to share.

The dashboard shows the movement state, measured speed when available and whether a Sentinel route owns movement. Hover for the provider, plugin, active speed buffs, remaining distance and stationary time when available. Roster reads Hub on its existing four-second observation cycle. It never controls other clients or initiates travel.

The optional movement field stores only the latest summary in the local character record. It excludes positions, destinations and free-form route text. Privacy mode in Roster or Hub blocks sharing and masks this field. Readings expire after ten seconds. The next observation replaces them, and zoning heartbeats and normal logout clear them. A crash can leave an expired reading in the local record.

## What the readings mean

| Command after `/sroster` | View |
| --- | --- |
| `dashboard` | All observed characters. A heartbeat expires after 25 seconds without contact. During transitions the timestamp remains that of the last usable observation. |
| `wealth` | Combined and individual carried gil, positive and negative balance changes and net change by UTC day, Monday week or calendar month. Transfers count as changes. Spending and income between samples can cancel out. A login or long gap establishes a fresh baseline. |
| `currencies` | Compare the client's loaded currency container. Select one row or MGP for the dashboard. A dash means unobserved. Exchange tokens in ordinary bags appear under Inventory. |
| `inventory` | Search last-observed base items across main bags, crystals, equipped gear and loaded armoury pages. Select a row for separate NQ, HQ and collectible counts when observed. Select a result or supply an item ID for a local Sentinel Inventory request. |
| `jobs` | Compare observed class and job levels. |
| `collections`, `achievements` | Compare mounts, minions, fashion accessories and native achievement unlocks. The list covers entries obtained by at least one observed character. Unknown readings remain separate from known differences. For achievements, open the game's log and use `/sroster refresh`. |
| `ventures` | Review observed assignments by retainer slot. Open the summoning bell to load information. A due time estimates when a venture can be collected. |
| `resets` | View recognized daily roulette flags and weekly tomestones. Daily progress expires at 15:00 UTC and weekly at 08:00 UTC Tuesday, including offline. The optional Reset summary covers the user's selected checklist and expires at the earliest possible rollover, including supply and regional draws. An expired record reads Unconfirmed until refreshed. |
| `goals` | Add up to 12 local reminders per character. Done removes the reminder. Sentinel Goals can also supply pinned totals or opted-in unfinished progress. |
| `characters`, `tracker`, `plugins`, `appearance` | Manage saved records, configure the floating window, review integrations or change the theme. |

## Local data

The shared store is under `%LOCALAPPDATA%\Sentinel\Roster\v1`. It contains personal information in plain local JSON, including character names, user notes and last observations. Protect it and its backups. Privacy mode changes the display. Character filenames use a one-way digest. Raw account IDs, character IDs, chat and credentials are excluded. Each window keeps its own preferences in the first free screen slot at startup, so launch order can affect which layout resumes.

A background worker reads and replaces one record at a time under an interprocess file lock. A session lease prevents a duplicate writer from replacing a live character. Conflicting note edits require reopening the editor. The plugin samples about every four seconds. It uses inventory events, cached snapshots and bounded collection scans, with game access on the framework thread.

Use **Characters → Edit → Remove** to discard one record, or confirm **Clear all records** to erase all character data and cached lookups. A timestamp prevents pending writes from restoring removed data. A removed character can register again on the next login or reload. To keep it absent, disable Roster on that client. Removing a Roster record leaves the other Sentinel plugins' original data unchanged.

## Optional integrations

- Hub reads `Sentinel.SentinelRoster.Summary.v1` for counts and observed combined gil. Personal names do not enter that summary.
- Roster reads the local Summary.v1 endpoints of Inventory, Reset, Goals, Workshop and Exchange when installed. The Plugins page distinguishes installed and loaded status from data availability.
- **Inventory → Check storage** sends the most recent requested base item ID to active local Roster clients for 45 seconds. Each can ask `Sentinel.SentinelInventory.Stock.v1` for timestamped observations. The last 48 requested items per character can be reviewed offline. Storage might have changed since its timestamp. No transfer or sale is performed.
- **Sentinel Goals → Tracking → Share unfinished progress with local Roster** makes up to 32 unfinished source labels and counts available through `Sentinel.SentinelGoals.Roster.v1`. This is independent of Duo permissions. Personal goal names stay in Goals. Turn it off and let the client refresh to withdraw the extra progress.

## Validation

The Windows workflow restores pinned Core libraries and builds for Dalamud API 15 with .NET 10. The test executable starts four real local peer processes with synthetic data. Native ImGui tests exercise both themes, page navigation and tracker controls at 1080p, 1440p and 4K. Test fixtures stay out of the plugin.

In game, verify four simultaneous logins, a logout and character change, privacy across all pages, a transfer between characters, at least one retainer visit, refreshed achievements, an offline daily reset, the tracker across reloads and normal movement with the windows closed and visible.

## Client monitoring · 0.2.0.1

Open **Client alerts** with `/sroster alerts`. Customize dashboard lines, enable individual notifications for changes on other clients, and optionally show **Bring to front**. Focus is a manual Windows request to a live matching process in this Windows session. Windows may reject it. No commands, simulated key presses or gameplay inputs are sent.

Duty and PvP details describe your own client. Health, food seconds, gear, workflow progress, expected time, fishing countdown and wallet limits are snapshots at the displayed time. Hover the workflow step to review concurrent workflows, including Exchange. The main card prioritizes errors, then running tasks. Updated Workshop versions report each completed order. Older versions only report batch completions. A missing provider means no reading. Ventures use recorded due times. Alerts use differences between observed snapshots and explicit workflow signals, so short-lived changes can be missed. A first observation sets a baseline.

Use Inventory search to check recorded quality counts and optionally ask Sentinel Inventory to refresh stored locations. A cached location and its timestamp are evidence of the last observation. Recheck before withdrawing materials. Carried counts and reported locations can overlap. The local store also contains process numbers, start times, local workflow titles, steps and observed storage labels. It stays on this computer.

Hub can read anonymous counts of recent clients and warnings. **Share anonymous comparisons with local plugins** is off by default. It allows local IPC callers to compare other slots' observed item quality totals, currency balances, limits and reset counts. Anonymous slot numbers may change when records are added or removed. Roster privacy or Hub privacy masks the display and blocks these endpoints. Backups through Hub include only layout preferences.
