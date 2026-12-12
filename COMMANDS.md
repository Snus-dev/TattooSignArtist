# Commands — v0.10.11

[Home](README.md) · [Installation](INSTALLATION.md) · [Commands](COMMANDS.md) · [Permissions](PERMISSIONS.md) · [Configuration](CONFIGURATION.md) · [Performance](PERFORMANCE.md)

Arguments in angle brackets are required; square brackets denote optional arguments. Commands are in-game chat unless otherwise specified. Use lower-case subcommands. Quote player names containing spaces or use SteamID64.

## Personal custom imports and Creative Studio

Requires `tattoosignartist.use` or the configured Rust administrator exemption; import bans, remote locks and native sessions can restrict access.

| Command | Action |
| --- | --- |
| `/tsil`, `/tsil help` | Help |
| `/tsil gui`, `/tsil editor` | Open Creative Studio |
| `/tsil head <url> [mode] [background]` | Import head texture only |
| `/tsil body <url> [mode] [background]` | Import body texture only |
| `/tsil both <head-url> <body-url> [mode] [background]` | Import both textures |
| `/tsil clear <head\|body\|both>` | Clear selected texture regions |
| `/tsil cancel` | Cancel active import job |
| `/tsil status` | Version, resize settings, import and texture CRC status |
| `/tsil appearance` | Read-only native appearance and legacy candidate diagnostics |
| `/tsil benchmark` | Indexed candidate count; select a position in the visual editor first |
| `/tsil region list` | List calibrated UV presets |

Modes: `fit` (preserve aspect ratio), `stretch` (fill without preserving aspect ratio), `crop` (fill and crop; aliases `fill` and `crop-to-fill`). Background: `transparent` or `#RRGGBB`. Defaults are configurable. Personal imports also accept the legacy `replace` argument, which is ignored.

Example: `/tsil body https://example.com/tattoo.png fit transparent` (replace the example URL with a real direct image URL). Single-region import preserves the other region.

The GUI supplies camera yaw, pitch, zoom, pan, reset and optional censorship, numeric transforms and draggable handles, placement, mirroring, kept layers and explicit draft saving. Staging does not apply native textures until Apply. Undo/Redo handle committed session changes; same-session applied-layer editing is optional.

## Shared diagnostics and UV regions

These require both personal custom-import access and `tattoosignartist.admin`.

| Command | Action |
| --- | --- |
| `/tsil debug` | Status plus server-side native API diagnostics |
| `/tsil perf` | Scheduler, latency, cache, capacity, rendering, CUI and library statistics |
| `/tsil cache` | Performance/cache statistics |
| `/tsil cache clear` | Clear shared cache, queued maps and failures; active editors retain their maps |
| `/tsil cache warm` | Queue only the two default front maps; other angles load on demand |
| `/tsil region set <name> <head\|body> <front\|back> <x> <y> <width> <height>` | Save shared calibrated UV rectangle |
| `/tsil region remove <name>` | Remove shared preset |

Region coordinates are top-left native texture pixels, within 512 × 512 (head) or 2048 × 1024 (body). Up to 40 presets. Reopen the editor after modifying presets. Benchmark reports a candidate bound, not FPS. Retained-payload estimates are not total RAM. See [Performance](PERFORMANCE.md).

## Optional native editor

| Command | Action |
| --- | --- |
| `/tattoo`, `/tsil native` | Open own native Rust editor |
| `/tsil native status` | Show managed native session status / mode |
| `/tsil admin native <player>` | Moderator launches nearby player's native editor |

Enable `EnableNative3D` first. Personal launch requires explicit native permission, not custom-import access. Admin launch requires moderation permission and an eligible nearby player (within 2.5 m). Finish or discard native edits in Rust; custom PNG placement and plugin Undo/Redo are separate.

## Personal Tattoo Library

Requires `tattoosignartist.library.use`, enabled library mode and unrestricted access.

| Command | Action |
| --- | --- |
| `/tsil library`, `/tsil library gui` | Open library |
| `/tsil library help` | Help |
| `/tsil library list` | List saved designs and versions |
| `/tsil library save <name>` | Save current tattoo pair |
| `/tsil library wear <design-id> <version>` | Apply saved version |
| `/tsil library checkpoint` | Save recovery checkpoint (requires LibraryAutoSave) |
| `/tsil library restore` | Restore recovery snapshot |
| `/tsil library undo` | Undo last library application |

Names can contain 1–40 letters, numbers, spaces, hyphens or underscores. Version numbers are positive integers. Adding versions, deletion and preview inspection are GUI actions, not additional public chat commands. Mutation operations may queue and require a safe player state. Take a checkpoint before radiation exposure; restore manually.

## Moderator commands

Requires `tattoosignartist.admin` in-game. Dedicated server console/RCON uses the prefix `tattoosignartist.admin` in place of `/tsil admin`.

| Subcommand after prefix | Action |
| --- | --- |
| `help` | Moderation help |
| `gui` | Open dashboard (in-game only) |
| `edit <player>` | Remote Creative Studio (in-game only) |
| `native <player>` | Nearby native editor (in-game only) |
| `inspect <player>` | CRCs, restrictions, backup and job status |
| `clear <player> <head\|body\|both>` | Clear target tattoo |
| `set <player> head <url> [mode] [background]` | Import target head |
| `set <player> body <url> [mode] [background]` | Import target body |
| `set <player> both <head-url> <body-url> [mode] [background]` | Import both |
| `backups <player>` | List latest and archived backups |
| `restore <player> [backup-id]` | Restore latest or chosen archive |
| `ban <player\|SteamID64>` | Restrict personal plugin access |
| `unban <player\|SteamID64>` | Remove import restriction |
| `cancel <player>` | Cancel target import and close target plugin editors |

Targets are online/sleeping entities selected by unique name or SteamID64. Ban/unban also accept offline SteamID64. Tattoo mutations require a ready target outside the native editor.

## Moderator library commands

Use `/tsil admin library <player|SteamID64>` followed by the action below. Server console/RCON uses `tattoosignartist.admin library <player|SteamID64>`. Offline libraries can be addressed by ID.

| Action | Effect |
| --- | --- |
| No action | Open library in-game; list from server console |
| `list` | List saved records |
| `lock` | Quarantine |
| `delete <design-id> <version>` | Delete selected version and quarantine |
| `deleteall <design-id>` | Delete design and quarantine |
| `release` | Approve retained records and release quarantine |
| `purge` | Remove saved designs, recovery and undo, then release quarantine |

Inspect all relevant retained snapshots before releasing a quarantine. GUI inspection does not apply tattoos. Destructive operations should be used carefully.

## Console access

- Authorized player F1: `tattoosignartist.import <arguments>`, e.g. `tattoosignartist.import perf`. This routes through the same personal command handler.
- Server console/RCON: `tattoosignartist.admin <subcommand>`, e.g. `tattoosignartist.admin inspect <SteamID64>`. Direct server-console personal commands, including perf, are not supported.
- `tsa.editor`, `tsa.library` and `tsa.moderation` are internal session-bound GUI callbacks, not administrator commands.
