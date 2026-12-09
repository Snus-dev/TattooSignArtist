# TattooSignArtist

**Made by Snus**

Advanced tattoo importing, visual placement and moderation for Rust dedicated servers running Oxide.

![Version](https://img.shields.io/badge/version-0.9.3-blue)
![Platform](https://img.shields.io/badge/platform-Rust%20%2F%20Oxide-orange)
![Language](https://img.shields.io/badge/language-C%23-blue)
![Status](https://img.shields.io/badge/status-server%20tested-brightgreen)

## Charity dedication

TattooSignArtist was created in honour of the [Isles of Dominion](https://islesofdominion.com/) × [Jingle Jam](https://www.jinglejam.co.uk/) Rust charity event in support of [Campaign Against Living Miserably (CALM)](https://www.thecalmzone.net/).

I believe in the important work CALM does to prevent suicide and provide mental health support. As a developer, creating this plugin is my way of giving back to the Rust community and contributing to a cause that matters beyond the game.

Thank you to the organisers, creators, players and everyone who supports the cause.

**— Snus**

## Overview

TattooSignArtist allows authorized players to import custom images and place them on their characters using an interactive visual body editor. Administrators can use the same editor to manage tattoos on other players, alongside a dedicated moderation dashboard.

## Creative Studio — v0.9.3

The Creative Studio build has been tested on a live Rust server by the maintainer. This release uses the original standalone mannequin editor; the experimental unified native 3D overlay is not included.

- Larger character viewport, 100–400% zoom, zoom-aware body picking and drag placement.
- Precise numeric transforms, fine/coarse steps, horizontal and vertical mirroring.
- Editable staged design layers, including preservation of placements when switching views.
- Explicit local draft saving and recovery with texture CRC validation.
- Download progress, cancellation, failed-import source preservation and queued Apply.
- Moderator player search, online/sleeping filters, destructive-action confirmations and timestamped backup history.
- Profile-independent adaptive placement sampling, retaining lossless native-resolution PNG output.

Use `/tsil gui` to open Creative Studio. Existing model data remains compatible.

## Independent native editor access (v0.8.3)

Servers can now allow players to paint their own tattoos using Rust's native editor without granting custom image imports or Creative Studio access. The moderation system remains independently available to authorized staff.

- `tattoosignartist.use` — custom imports and Creative Studio.
- `tattoosignartist.native.use` — personal native tattoo editing.
- `tattoosignartist.admin` — moderation and remote editing.

Use `/tattoo` or `/tsil native` for personal native editing when enabled. See [native-only server setup](#native-only-server-setup) below.

## Tattoo Library (v0.9.2)

Save complete native head and body textures as named designs with version history. Players can preview, wear, delete and restore their own saved tattoos independently of Creative Studio and native-editor access.

- Open the library with `/tsil library` (requires `tattoosignartist.library.use`).
- Save the current appearance, create new versions and wear an earlier version.
- Inspect saved designs, recovery snapshots and undo snapshots on male or female mannequins from all eight views.
- Use `/tsil library checkpoint` before radiation exposure and `/tsil library restore` to recover the saved appearance. Automatic radiation detection is not implemented.
- Automatic recovery snapshots cover successful plugin-managed tattoo changes and named saves when enabled. Optional respawn recovery only attempts restoration when both tattoo regions are empty.
- Moderators can inspect player libraries, including offline libraries by SteamID64, without applying their saved tattoos. Moderation changes quarantine retained personal saves where applicable; release explicitly approves all retained snapshots, while purge removes all designs, recovery and undo data.

The original native texture resolution and existing model assets are unchanged. Personal named-design preparation and snapshot reads use background workers, while native application, rollback persistence and some library operations remain synchronous. Preview decoding is split across polling intervals and rendered PNGs are cached within configurable limits.

## Screenshots

Real in-game screenshots from TattooSignArtist v0.8.2–v0.9.2, showing the personal tattoo library, saved-design inspection, visual placement, moderation and optional native Rust editor.

### Tattoo Library

Save current tattoos as named designs, maintain version history, wear earlier versions and recover saved appearances. The library is available independently of custom image importing.

![Personal Tattoo Library — saved designs, version history and recovery controls](docs/images/tattoo-library.webp)

*Personal library — `/tsil library`*

### Personal design preview

Inspect saved head and body textures on a male or female mannequin from the front, back and either side before wearing a design. Previewing does not change the player's appearance.

![Personal saved-design preview on the mannequin](docs/images/library-design-preview.webp)

*Read-only preview of a saved tattoo version.*

### Library moderation

Authorized staff can review a player's saved designs, delete prohibited versions, quarantine personal recovery and explicitly approve or purge retained saves.

![Library moderation — player designs, version history and quarantine controls](docs/images/library-moderation.webp)

*Library moderation — `/tsil admin library <player>`*

### Saved design inspection

Administrators can inspect a selected player's saved tattoo textures on the mannequin without applying them. The inspection screen identifies the target and selected design version.

![Administrative saved-design inspection on the mannequin](docs/images/library-admin-inspection.webp)

*Read-only administrative inspection — select Preview in the player's library.*

### Creative Studio

Import custom artwork, place it directly on the body preview and adjust scale, rotation, opacity and position. Manage staged layers and preview the design before applying it.

![Creative Studio — visual tattoo placement and transform controls](docs/images/creative-studio.webp)

*Personal tattoo editor — `/tsil gui`*

### Admin Studio

Use the same visual placement tools to edit a selected player's tattoos. The target's name and SteamID64 are displayed in the editor.

![Admin Studio — remote visual tattoo editing](docs/images/admin-studio.webp)

*Remote visual editor — `/tsil admin edit <player>`*

### Moderation dashboard

Search for online and sleeping players, inspect tattoo status, manage import bans, remove tattoos and restore backups from one interface.

![Moderation dashboard — player search and administrative actions](docs/images/moderation-dashboard.webp)

*Moderation dashboard — `/tsil admin gui`*

### Native 3D — in-game results

Inspect applied artwork on the actual Rust character using the optional, separate native tattoo editor. Authorized moderators can also open the native editor for eligible nearby players.

<table>
  <tr>
    <th width="50%">Personal native editor</th>
    <th width="50%">Administrative native editor</th>
  </tr>
  <tr>
    <td valign="top"><img src="docs/images/native-editor.webp" alt="Applied chest tattoo on the actual Rust character" width="100%"></td>
    <td valign="top"><img src="docs/images/admin-native-editor.webp" alt="Native Rust tattoo editor opened through moderation" width="100%"></td>
  </tr>
  <tr>
    <td><code>/tsil native</code></td>
    <td><code>/tsil admin native &lt;player&gt;</code></td>
  </tr>
</table>

*Native 3D is a separate, experimental mode and is disabled by default.*

### Existing native tattoos

<table>
  <tr>
    <td width="32%" valign="middle"><img src="docs/images/native-tattoo-preview.webp" alt="Existing native tattoos displayed on the visual mannequin" width="258"></td>
    <td valign="middle">
      <strong>Existing artwork is preserved</strong>
      <p>Tattoos created using Rust's own native tools are displayed in the visual editor as part of the existing base texture. New designs can be staged over that base without replacing unrelated tattoos.</p>
    </td>
  </tr>
</table>

## Performance and CUI optimization (v0.8.1–v0.8.2)

- Automatic asynchronous preloading of all eight visual maps, with bounded shared caching and on-demand loading.
- Background UV decompression, validation and spatial indexing; base preview compositing and encoding run on workers.
- Incremental CUI control groups and cached full-view picker JSON.
- Global round-robin picker queue, limited to 48 buttons per server frame by default, with stale-view delivery and command guards.
- Separate diagnostics for map loading, preview capture, CUI serialization, publication and picker batching.
- Existing UV geometry, adaptive sampling, native PNG dimensions and export quality are unchanged.

Maintainer-reported server measurements:

| Maximum measured operation | v0.8.1 | v0.8.2 |
| --- | ---: | ---: |
| CUI serialization and publication | 117.7 ms | 2.3 ms |
| View completion | 55.3 ms | 22.5 ms |
| Base preview capture | 18.2 ms | 11.3 ms |
| Map publication | 6.9 ms | 2.5 ms |

The observed maximum CUI time decreased by about 98%. These are separate live test sessions, not controlled or concurrent-user benchmarks. All eight maps loaded successfully in the v0.8.2 test (39.4 MiB of the 64 MiB Balanced cache). See [Commands](COMMANDS.md) for cache management and diagnostics.

### Library performance (v0.9.2)

Maintainer-reported live server observations:

| Maximum measured operation | v0.9.1 | v0.9.2 |
| --- | ---: | ---: |
| Library operation | 31.4 ms | 20.5 ms |
| View completion | 42.9 ms | 38.1 ms |
| Library texture decode | 26.4 ms | 22.5 ms |
| CUI serialization and publication | 1.2 ms | 1.8 ms |

The v0.9.2 test recorded 10 preview-cache hits and 8 misses, eight loaded maps, and no map-loading failures. These measurements are from separate test sessions, not controlled benchmarks. The maintainer confirmed functionality in v0.9.2 and persistence across restart in v0.9.1. Concurrent-user stress testing and moderation race conditions have not been independently verified.

### Idle performance and memory diagnostics (v0.9.3)

Ten recurring processing and housekeeping timers now start on demand and stop when their associated work drains. Polling collection buffers are reused and cleared after callbacks; expired cooldown entries are pruned. Active processing intervals and existing permission/session checks are retained.

Maintainer-reported live test:

| Measurement | Immediately after active testing | After 274.5 seconds of inactivity |
| --- | ---: | ---: |
| Active work pumps | 2/10 | 0/10 |
| Cumulative pump callbacks | 371 | 373 |
| Scheduler starts/stops | 61/59 | 61/61 |
| Scheduler errors | 0 | 0 |
| Known retained payload estimate | 39.68 MiB | 39.68 MiB |
| Editor and inspection arrays | 0 MiB | 0 MiB |

Only two housekeeping callbacks were recorded in the interval. At initial startup, all eight models loaded successfully and nine map-pump callbacks completed before all pumps stopped. The known retained payload was 37.75 MiB before opening any editor.

Use `/tsil perf` to inspect work-pump activity, cumulative callbacks, starts/stops, errors and known retained payload. The payload estimate excludes worker-only allocations, object overhead, Unity/native allocations and FileStorage. The managed heap estimate is server-wide, not plugin RAM. These observations support idle efficiency, not a proof of leak-free operation or a concurrent-player capacity benchmark. High-population and long-duration stress testing remain outstanding.

## Native 3D mode (experimental)

Introduced in v0.7.0, the separate native mode provides an opt-in handoff to Rust's native tattoo editor, which renders the actual in-game character on the artist's client. Enable `EnableNative3D` in the plugin configuration and reload. Use `/tattoo` or `/tsil native` for your own character with `tattoosignartist.native.use`, or `/tsil admin native <player>` for a nearby target (within 2.5 metres) with moderation permission. The **Native 3D** button is shown in the relevant editor when enabled and authorized.

The native editor and the existing custom PNG placement editor are **separate modes**. Apply the custom image in TattooSignArtist first, then open Native 3D to inspect the committed result or use Rust's native painting tools. Finish or discard the native session before reopening the custom editor. Pending custom previews and undo history are not transferred. Native 3D itself does not need the mesh-derived PNG/map files; the existing visual placement mode still needs them.

Native remote sessions require the existing moderation permission; previous textures are backed up and session activity is audited. Permission loss or plugin unload requests a native close, which may save native pending edits (not a guaranteed discard). Native launch remains opt-in and disabled by default. No Rust auth-level elevation is used.

## Features

### Tattoo editor

- Mesh-derived male and female body previews with front, back and side views.
- Clickable body placement and experimental drag-and-drop positioning.
- Scale, rotation, opacity and position controls.
- Automatic staged previews, selective clearing, Undo and Redo.
- Dedicated UV texture editor and calibrated region presets.
- Public HTTPS PNG/JPEG importing, automatic resizing, fit/stretch/crop modes and transparent or custom backgrounds.
- Native Rust tattoo textures: 512 × 512 head and 2048 × 1024 body.

### Moderation

- Dedicated moderation dashboard and remote visual editor.
- Target online and sleeping players by username, unique partial username or SteamID64.
- Inspect, apply, clear and restore player tattoos.
- Persistent previous-state backups, bounded timestamped backup archives, import bans and administrative audit logs.
- Protection against conflicting plugin editor sessions and outdated previews.
- Private command replies and target notifications.
- Server console/RCON moderation commands.

### Performance

- Spatially indexed UV projection and shared LRU model caching.
- Debounced preview processing, partial CUI updates and background rendering/PNG processing.
- Configurable Performance, Balanced and Quality profiles.
- Performance diagnostics, projection benchmark and cache management.

## Installation

1. Install Oxide on a compatible Rust dedicated server.
2. [Download the complete repository ZIP](https://github.com/Snus-dev/TattooSignArtist/archive/refs/heads/main.zip) and extract it.
3. Copy `TattooSignArtist.cs` into your server's `oxide/plugins/` directory.
4. Copy the contents of the included [`data/TattooSignArtist/`](data/TattooSignArtist/) directory into your server's `oxide/data/TattooSignArtist/` directory. Keep all 16 files together; do not extract the `.map.gz` files.
5. Reload the plugin:

   ```text
   oxide.reload TattooSignArtist
   ```

6. Configure permissions and test the editors on a staging server.

**Required model data is included:** The repository contains all eight mannequin preview PNGs and eight matching compressed UV projection maps for the male and female front, back and side views. No separate model-data download is required. Existing compatible assets can be reused. Merge the included files into the server's data directory without deleting existing drafts, moderation backups or logs.

See [INSTALLATION.md](INSTALLATION.md) for further details.

## Permissions

| Permission | Description |
| --- | --- |
| `tattoosignartist.use` | Import and edit your own tattoos, including for ordinary players. |
| `tattoosignartist.native.use` | Open your own native Rust tattoo editor (requires enabled native mode). |
| `tattoosignartist.library.use` | Personal saved designs, mannequin previews and recovery (requires enabled library). |
| `tattoosignartist.admin` | Library inspection/management, moderation dashboard, remote editing, backups/restoration, import bans, shared UV region changes and global diagnostics/cache management. |

### Native-only server setup

For native-only player access, set `"EnableNative3D": true` in `oxide/config/TattooSignArtist.json`, reload the plugin, and run:

```text
oxide.revoke group default tattoosignartist.use
oxide.grant group default tattoosignartist.native.use
oxide.grant group admin tattoosignartist.admin
```

Players can then open their own native editor using `/tattoo` or `/tsil native` without custom image importing. Check individual grants and inherited group permissions as well. Rust administrators may still use custom imports under the existing configurable exemption; personal native editing always requires the explicit native permission, including for Rust administrators. Moderators retain remote editing and moderation through `tattoosignartist.admin`. Grant `tattoosignartist.native.use` separately to any moderators who also need personal native editing.

To also offer personal tattoo storage on a native-only server, grant the independent library permission:

```text
oxide.grant group default tattoosignartist.library.use
```

Ensure `EnableTattooLibrary` is true. This does not grant custom image imports. Library access is explicit even for Rust administrators; moderation permission independently authorizes inspection and management of other players' saved libraries. Import bans and library quarantine restrict personal restoration. No new permissions are automatically granted on upgrade.

### Server owner setup

Run the following in the server console or RCON:

```text
oxide.grant group default tattoosignartist.use
oxide.grant group admin tattoosignartist.use
oxide.grant group admin tattoosignartist.admin
```

To grant access individually:

```text
oxide.grant user <SteamID64> tattoosignartist.use
oxide.grant user <SteamID64> tattoosignartist.native.use
oxide.grant user <SteamID64> tattoosignartist.admin
```

To revoke or inspect permissions:

```text
oxide.revoke user <SteamID64> tattoosignartist.use
oxide.revoke user <SteamID64> tattoosignartist.native.use
oxide.revoke user <SteamID64> tattoosignartist.admin
oxide.show user <SteamID64>
oxide.show group admin
oxide.show group default
```

Never grant `tattoosignartist.admin` to the default group.

Since v0.6.4, ordinary players no longer need Rust administrator status. By default Rust administrators retain an exemption from the personal-use permission; set `RequirePermissionForAdmins` to true to require the permission for them as well. In-game moderation always requires the explicit admin permission. Admin permission alone does not grant personal import access without the use permission or the configured Rust admin exemption.

See [PERMISSIONS.md](PERMISSIONS.md).

## Player commands

| Command | Description |
| --- | --- |
| `/tsil gui` | Open the visual tattoo editor. |
| `/tsil library` | Open your personal tattoo library. |
| `/tsil library save <name>` | Save current tattoos as a named design or new version. |
| `/tsil library list` | List your saved designs and versions. |
| `/tsil library wear <design-id> <version>` | Wear a saved version. |
| `/tsil library checkpoint` | Save the current appearance as the recovery snapshot. |
| `/tsil library restore` | Restore the recovery snapshot. |
| `/tsil library undo` | Restore the previous appearance after a library apply. |
| `/tsil library help` | Show library commands. |
| `/tattoo` or `/tsil native` | Open your own native editor (separate permission and enabled native mode). |
| `/tsil native status` | Show native mode/session status. |
| `/tsil help` | Show available commands. |
| `/tsil head <url>` | Import a full head tattoo. |
| `/tsil body <url>` | Import a full body tattoo. |
| `/tsil both <head-url> <body-url>` | Import both textures. |
| `/tsil clear head` | Remove head tattoos. |
| `/tsil clear body` | Remove body tattoos. |
| `/tsil clear both` | Remove all personal tattoos. |
| `/tsil status` | Display personal tattoo/import status. |
| `/tsil cancel` | Cancel an active import. |
| `/tsil benchmark` | Display projection candidate counts for the selected editor placement. |
| `/tsil region list` | List calibrated UV regions. |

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

## Administrator commands

| Command | Description |
| --- | --- |
| `/tsil admin help` | Show moderation commands. |
| `/tsil admin gui` | Open the moderation dashboard. |
| `/tsil admin library <player>` | Open a player's library moderation GUI. |
| `/tsil admin library <player> list` | List stored designs and snapshot availability. |
| `/tsil admin library <player> lock` | Quarantine all personal saves. |
| `/tsil admin library <player> release` | Approve all retained personal saves, including recovery and undo. |
| `/tsil admin library <player> purge` | Delete all personal designs, recovery and undo, then release the quarantine. |
| `/tsil admin library <player> delete <design-id> <version>` | Delete a saved version and quarantine the library. |
| `/tsil admin library <player> deleteall <design-id>` | Delete a design and quarantine the library. |
| `/tsil admin native <player>` | Open the native editor for an eligible nearby player (enabled native mode). |
| `/tsil admin edit <player>` | Open the remote visual tattoo editor. |
| `/tsil admin inspect <player>` | Inspect tattoo and moderation status. |
| `/tsil admin clear <player> head` | Clear head tattoos. |
| `/tsil admin clear <player> body` | Clear body tattoos. |
| `/tsil admin clear <player> both` | Clear all tattoos. |
| `/tsil admin restore <player> [backup-id]` | Restore the previous backed-up tattoo state or a named archive. |
| `/tsil admin backups <player>` | List available backup archives. |
| `/tsil admin ban <player>` | Prevent personal importing through this plugin. |
| `/tsil admin unban <player>` | Remove the import ban. |
| `/tsil admin cancel <player>` | Cancel pending imports and close target editing sessions. |
| `/tsil admin set <player> head <url>` | Apply a complete head texture. |
| `/tsil admin set <player> body <url>` | Apply a complete body texture. |
| `/tsil admin set <player> both <head-url> <body-url>` | Apply both textures. |

For precise placement, select a player in the moderation dashboard and press **Visual Editor**, or use `/tsil admin edit <player>`. The editor operates on the selected player rather than the administrator's character.

Ban/unban also accept offline SteamID64 targets. Other tattoo modifications require an available living player entity. The set commands support the existing resize and background options.

## Server management

These shared-management commands require admin permission as well as personal access:

```text
/tsil perf
/tsil cache
/tsil cache clear
/tsil cache warm
/tsil debug
/tsil region set <name> <head|body> <front|back> <x> <y> <width> <height>
/tsil region remove <name>
```

## Server console / RCON

```text
tattoosignartist.admin help
tattoosignartist.admin inspect <player>
tattoosignartist.admin clear <player> head
tattoosignartist.admin clear <player> body
tattoosignartist.admin clear <player> both
tattoosignartist.admin restore <player> [backup-id]
tattoosignartist.admin backups <player>
tattoosignartist.admin ban <player>
tattoosignartist.admin unban <player>
tattoosignartist.admin cancel <player>
tattoosignartist.admin set <player> head <url>
tattoosignartist.admin set <player> body <url>
tattoosignartist.admin set <player> both <head-url> <body-url>
```

GUI commands require an in-game player. See [COMMANDS.md](COMMANDS.md) for full syntax.

### Plugin management

```text
oxide.load TattooSignArtist
oxide.unload TattooSignArtist
oxide.reload TattooSignArtist
```

## Configuration and data

```text
oxide/
├── plugins/
│   └── TattooSignArtist.cs
├── config/
│   └── TattooSignArtist.json
└── data/
    └── TattooSignArtist/
        ├── <model-view>.png
        ├── <model-view>.map.gz
        ├── library/
        │   └── <SteamID64>/
        │       ├── designs.bin
        │       ├── recovery.bin
        │       ├── undo.bin
        │       └── review.lock (when quarantined)
        └── moderation/
            ├── bans.txt
            ├── audit.log
            └── <SteamID64>.backup
```

| Configuration option | Description |
| --- | --- |
| `RequirePermissionForAdmins` | If true, Rust administrators also require the use permission for personal editing. Default: false. |
| `PerformanceProfile` | performance, balanced (default), or quality. |
| `MaxDownloadBytes` | Maximum image download size. |
| `MaxImageDimension` | Maximum accepted input image dimension. |
| `MaxConcurrentImports` | Limits concurrent imports. |
| `CooldownSeconds` | Personal import cooldown. |
| `EnableDragPlacement` | Enable experimental drag placement. |
| `MaxOpenEditors` | Maximum simultaneous editors (default 8). |
| `EditorIdleMinutes` | Editor inactivity timeout (default 20). |
| `MaxDraftLayers` | Kept layer limit (default 4). |
| `MaxEditorSourceMiB` | Source memory budget per editor (default 24 MiB). |
| `MaxModerationBackups` | Archived backups per player (default 5). |
| `ConfirmModerationActions` | Confirm destructive dashboard actions (default true). |
| `EnableNative3D` | Separate experimental native editor (default false). |
| `EnableTattooLibrary` | Enable personal library access (default true). |
| `LibraryAutoSave` | Capture automatic recovery snapshots (default true). |
| `LibraryRestoreOnRespawn` | Optional recovery when both tattoo regions are empty (default false). |
| `MaxLibraryDesigns` | Named designs per player (default 12). |
| `MaxLibraryVersions` | Versions per design (default 5). |
| `MaxLibraryMiB` | Named-design storage budget per player (default 32 MiB). |
| `LibraryPreviewCacheMiB` | Rendered preview cache budget (default 8 MiB; 0 disables caching, maximum 32 MiB and 64 entries). |
| `PreloadVisualMaps` | Asynchronously preload the eight visual maps (default true). |
| `PickerButtonsPerFrame` | Global picker-button delivery cap (default 48, range 16–96). |

### Performance profiles

| Profile | Preview debounce | Render workers | Model cache budget | Undo history limit |
| --- | ---: | ---: | ---: | ---: |
| Performance | 500 ms | 1 | 32 MiB | 3 |
| Balanced | 250 ms | 2 | 64 MiB | 5 |
| Quality | 150 ms | 2 | 128 MiB | 10 |

Individual configuration overrides may change these defaults. Adaptive placement sampling is independent of the performance profile, with up to 16 samples per projected pixel. The preview and final export share staged pixels; native output dimensions remain unchanged.

## Moderation and security

- Administrative changes save the previous tattoo textures to persistent storage.
- Administrative actions are recorded in an audit log.
- Plugin replies are private; affected players may receive moderation notifications. Server logs or other plugins may still record commands, and applied tattoos are visible to other players.
- Permission checks, target locks and CRC checks protect against conflicting or stale operations.
- Public HTTPS downloads are subject to configured limits and best-effort address checks. Enforce independent server network egress restrictions.
- Keep personal libraries, recovery and undo snapshots, moderation backups, drafts (which contain source image data), audit logs, player information and server runtime configuration private.

## Current limitations

- Open library inspection and native sessions continue their safety checks. Editor/library housekeeping may remain active until the next 30-second tick, and cooldown housekeeping until the next 60-second tick after outstanding work or cooldowns expire.
- The debug/status configuration line retains a cosmetic v0.9.2 version label in the exact tested v0.9.3 source; the plugin metadata reports 0.9.3 correctly.

- Automatic radiation-specific detection and restoration are not implemented; use a checkpoint and manual restore. Respawn recovery is opt-in and limited to empty head and body regions.
- GUI metadata reads, moderator writes, recovery/rollback writes, Unity texture decoding and native application remain synchronous. Large individual textures may still cause spikes.
- Preview cache invalidation tracks plugin mutations, not manual edits to library storage. Abrupt termination can leave ignored staging files.

- v0.9.3 has maintainer-reported live server testing. This is not independent certification or a load benchmark. The separate native 3D mode remains experimental and disabled by default. Arbitrary custom PNG previews inside that native editor are not implemented.
- The visual editor requires the 16 included model previews and UV maps to be installed in the server's data directory. Model selection is manual.
- Drag-and-drop support remains experimental. Picker buttons are delivered over multiple server frames, so the placement grid may take a short time to become fully interactive.
- Layers remain individually editable before Apply, and head/body designs are handled separately. After Apply the native texture is flattened.
- Original 320 × 512 projection maps are retained; zoom improves placement rather than increasing actual map detail.
- Drafts are saved explicitly, not automatically, and are refused when base CRCs have changed.
- Import bans and temporary editor locks affect TattooSignArtist custom importing and plugin-launched personal native sessions, not independently opened Rust native sessions or other plugins.
- No open-source license has been selected.

## Documentation

- [Installation](INSTALLATION.md)
- [Permissions](PERMISSIONS.md)
- [Commands](COMMANDS.md)
- [Changelog](CHANGELOG.md)

---

**Made by Snus** · Rust / Oxide · C#
