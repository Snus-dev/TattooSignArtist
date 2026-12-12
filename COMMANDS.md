# Commands

For v0.10.11, existing permissions and commands remain. `/tsil appearance` provides appearance diagnostics. Studio and library camera controls include yaw, pitch, pan, zoom and preview censorship; see [release notes](RELEASE-0.10.11.md).

## Personal import

```text
/tsil gui
/tsil help
/tsil head <url> [fit|stretch|crop] [transparent|#RRGGBB]
/tsil body <url> [fit|stretch|crop] [transparent|#RRGGBB]
/tsil both <head-url> <body-url> [mode] [background]
/tsil clear head
/tsil clear body
/tsil clear both
/tsil status
/tsil cancel
/tsil debug
/tsil perf
/tsil benchmark
/tsil cache
/tsil cache clear
/tsil cache warm
/tsil region list
/tsil region set <name> <head|body> <front|back> <x> <y> <width> <height>
/tsil region remove <name>
```

Personal access requires the use permission or the configured Rust admin exemption (see permissions). `debug`, `perf`, `cache`, `cache clear`, `cache warm` and `region set/remove` additionally require the admin permission; personal `benchmark` and `region list` remain available to authorized users. F1 alternative: `tattoosignartist.import <arguments>`.

### Image import options

| Option | Description |
| --- | --- |
| `fit` | Preserve aspect ratio and fit within the texture. |
| `stretch` | Stretch the image to fill the texture. |
| `crop` | Fill the texture while preserving aspect ratio, cropping excess content. |
| `transparent` | Use a transparent background. |
| `#RRGGBB` | Use a custom hexadecimal background color. |

Example:

```text
/tsil body <url> fit transparent
```

## Performance diagnostics (v0.9.7–v0.9.8)

- `/tsil perf` — report cache, render, map loading, preview capture, CUI serialization/publication and picker queue statistics, library timing, cache hits/misses, background I/O activity, work-pump counts, callback/error counts, start/stop counts, uptime and known retained-payload estimates.
- `/tsil cache` — display performance/cache statistics.
- `/tsil cache clear` — clear shared map cache and queued preloads; open editors retain referenced maps.
- `/tsil cache warm` — asynchronously queue all eight visual maps for preloading.

These commands require the existing personal-access and moderation gates. Cache loading is subject to the configured memory budget. Cumulative statistics reset on plugin reload. v0.9.6–v0.9.7 add session current/peak/limit counters, rejected admissions, charged-frame maxima, queue depth/expiry/wait buckets, managed PNG decode/fallback counters, staged capture/publication times and latency histograms. The F1 alternative is `tattoosignartist.import perf` (authorized player; replies follow the existing in-game path). Direct dedicated-server/RCON performance diagnostics are not yet implemented. The stale `/tsil help` version label was corrected in v0.9.8. Player chat replies now use configurable native chat branding; command syntax and permissions are unchanged. The retained-payload estimate is not total plugin RAM, and the managed heap estimate is server-wide. When all interfaces and sessions close and pending work drains, housekeeping may take until its next 30/60-second tick to stop after cooldowns expire. Open inspections and native sessions retain permission checks. Compare idle callback deltas rather than absolute cumulative Oxide counters.

## Creative Studio

Open `/tsil gui` for visual placement. Use the GUI for zoom, numeric transforms, mirroring, kept layers, explicit draft saving and recovery, download cancellation, and staged Apply. Drafts and layers do not modify the player's saved tattoos until Apply; Undo/Redo operate on committed changes within the editing session.

## Native 3D (experimental, opt-in; independent permission since v0.8.3)

- `/tattoo` or `/tsil native` — open your own character in Rust's native editor (requires `tattoosignartist.native.use`, not custom-import permission).
- `/tsil native status` — display native mode/session status.
- `/tsil admin native <player>` — open a nearby player's native editor (moderator permission, in-game only).

Enable `EnableNative3D` in the configuration first. Personal native permission is explicit even for Rust administrators. Import bans apply to personal native sessions launched through the plugin. Stand within 2.5 m for remote launch. Finish or discard the session in Rust before using custom PNG placement again. Native pending edits are not controlled by the plugin's undo/redo or cancel command.

## Personal Tattoo Library

Requires `tattoosignartist.library.use`, enabled library mode, and an unrestricted personal library. No custom import permission is required.

```text
/tsil library
/tsil library help
/tsil library list
/tsil library save <name>
/tsil library wear <design-id> <version>
/tsil library checkpoint
/tsil library restore
/tsil library undo
```

Use the GUI to add versions, delete saved versions or designs, and inspect mannequin previews of saved designs, recovery and undo snapshots. A checkpoint replaces the recovery snapshot; take it before radiation damage. Background operations may return a queued message before completion.

## Library moderation

Requires `tattoosignartist.admin` in-game. The GUI accepts player names or SteamID64, including offline libraries by ID.

```text
/tsil admin library <player|SteamID64>
/tsil admin library <player|SteamID64> list
/tsil admin library <player|SteamID64> lock
/tsil admin library <player|SteamID64> release
/tsil admin library <player|SteamID64> purge
/tsil admin library <player|SteamID64> delete <design-id> <version>
/tsil admin library <player|SteamID64> deleteall <design-id>
```

Use the moderation GUI to inspect saved versions, recovery and undo on the mannequin without applying them. Release approves every retained snapshot; inspect all relevant saves first. Purge deletes all personal saved designs, recovery and undo and releases quarantine. Delete/deleteall quarantine retained data. For server console/RCON, use `tattoosignartist.admin library <player|SteamID64> ...`; graphical inspection requires an in-game moderator.

## Moderation

```text
/tsil admin help
/tsil admin gui
/tsil admin edit <player>
/tsil admin native <player>
/tsil admin inspect <player>
/tsil admin clear <player> <head|body|both>
/tsil admin restore <player> [backup-id]
/tsil admin backups <player>
/tsil admin ban <player|SteamID64>
/tsil admin unban <player|SteamID64>
/tsil admin cancel <player>
/tsil admin set <player> head <url> [mode] [background]
/tsil admin set <player> body <url> [mode] [background]
/tsil admin set <player> both <head-url> <body-url> [mode] [background]
```

Targets can be online or sleeping player entities, selected by SteamID64 or unique name match. Ban/unban also accept offline SteamID64. For server console/RCON, replace `/tsil admin` with `tattoosignartist.admin`; GUI/edit/native require an in-game moderator. Restore without an ID uses the previous backed-up state; `backups` lists available archives, and an ID selects a named archive. Destructive dashboard actions require confirmation by default; console commands retain their existing permission checks. Player chat replies are targeted, not global broadcasts.
