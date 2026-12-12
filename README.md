# TattooSignArtist

**Made by Snus**

Custom tattoo importing, visual editing, persistent tattoo libraries and moderation for Rust dedicated servers running Oxide.

![Version](https://img.shields.io/badge/version-0.10.11-blue)
![Platform](https://img.shields.io/badge/platform-Rust%20%2F%20Oxide-orange)
![Language](https://img.shields.io/badge/language-C%23-blue)
![Status](https://img.shields.io/badge/status-maintainer%20approved-blue)

**v0.10.11 source update — compact assets pending.** [Release notes](RELEASE-0.10.11.md) · [Installation](INSTALLATION.md) · [Permissions](PERMISSIONS.md) · [Commands](COMMANDS.md) · [Changelog](CHANGELOG.md)

## Charity dedication

TattooSignArtist was created in honour of the [Isles of Dominion](https://islesofdominion.com/) × [Jingle Jam](https://www.jinglejam.co.uk/) Rust charity event in support of [Campaign Against Living Miserably (CALM)](https://www.thecalmzone.net/).

I believe in the important work CALM does to prevent suicide and provide mental health support. As a developer, creating this plugin is my way of giving back to the Rust community and contributing to a cause that matters beyond the game.

Thank you to the organisers, creators, players and everyone who supports the cause.

**— Snus**

## v0.10.11 — Unified UI Refresh

See [release notes](RELEASE-0.10.11.md). The compact orbit system uses two representative models with 38 angles each, independent yaw/pitch/zoom/pan controls, optional preview censorship and refreshed custom interfaces.

## Chat branding (v0.9.8)

Plugin chat replies now show the official hazmat tattoo-machine Steam avatar and an orange `[TattooSignArtist]` prefix. Server owners can customize the prefix, colours and SteamID64, or disable branding to restore the original replies. Existing configuration migrates automatically. The native chat avatar was confirmed in-game by the maintainer; Steam controls its appearance. See [CONFIGURATION.md](CONFIGURATION.md) for options.

## Features

TattooSignArtist is modular: servers can enable custom imports, personal native editing and saved tattoo libraries independently, while retaining staff moderation.

### Creative Studio

The v0.10.11 interface uses a warm charcoal and orange-red theme with consistent panel spacing, action hierarchy and a Full HD-first layout.

- Import public HTTPS PNG/JPEG images with fit, stretch or crop sizing and transparent or custom backgrounds.
- Place artwork on male and female mannequins using 38 orbit views per gender, 100–400% zoom, vertical pan and experimental drag-and-drop.
- Adjust scale, rotation, opacity and position; mirror artwork and manage editable staged layers.
- Preview changes before applying, selectively clear areas, use Undo/Redo and save explicit CRC-checked drafts.
- Dedicated UV editor and calibrated region presets.
- Lossless native-size textures: **512 × 512 head** and **2048 × 1024 body**.

### Tattoo Library

- Save complete worn tattoos as named designs with version history and persistent storage.
- Preview saved designs, auto-save recovery and undo snapshots from the available orbit views without changing the player's appearance.
- Wear earlier versions, delete saved artwork or undo the last library apply.
- Create a recovery checkpoint before radiation exposure and restore it manually afterwards.
- Configurable automatic recovery snapshots for plugin-managed changes and named saves; optional respawn recovery when both tattoo regions are empty.

### Native editor (optional)

- Open Rust's own tattoo editor with `/tattoo` or `/tsil native`, using an independent permission.
- Available to native-only servers without granting custom image imports.
- Authorized moderators can open the native editor for eligible nearby players (within 2.5 metres).
- Native mode is experimental, disabled by default and separate from custom image placement. Apply or discard pending Creative Studio changes before switching. Finish or discard the native session before returning.

### Moderation

- Player search, online/sleeping filters, status inspection, remote visual editing and remote native editing.
- Clear or replace tattoos, restore timestamped backups, restrict importing and review administrative audit logs.
- Inspect saved libraries, including offline libraries by SteamID64, on a read-only mannequin.
- Delete prohibited versions, quarantine retained saves and explicitly approve or purge personal designs, recovery and undo.
- Confirmation prompts, target locks and CRC checks help prevent conflicting or stale actions. Server console/RCON moderation is supported.

## Quick start

1. Install Oxide on a compatible Rust dedicated server.
2. Obtain the complete compact asset package separately. The repository is source-only until asset publication is complete.
3. Copy `TattooSignArtist.cs` to `oxide/plugins/`.
4. Install the 228 compact runtime files under `oxide/data/TattooSignArtist/`, including the `textured/` subdirectory. Keep the `.map.gz` files compressed.
5. Reload the plugin:

   ```text
   oxide.reload TattooSignArtist
   ```

6. Grant the desired permissions below and test on a staging server.

**Compact model assets are required.** They are not yet included in the repository. When upgrading from a compatible version, back up your existing configuration and runtime data, then replace the C# plugin. Do not overwrite or delete personal libraries, drafts, backups or moderation records.

See [INSTALLATION.md](INSTALLATION.md) for the detailed setup and upgrade guide.

## Permissions and server setup

| Permission | Access |
| --- | --- |
| `tattoosignartist.use` | Custom image imports and Creative Studio |
| `tattoosignartist.native.use` | Personal native tattoo editor |
| `tattoosignartist.library.use` | Personal saved designs, previews and recovery |
| `tattoosignartist.admin` | Moderation, remote editing, library inspection/management and shared diagnostics |

The four permissions are independent. Native and library permissions must be explicitly granted even to Rust administrators. The configurable Rust admin exemption applies only to custom-import access. In-game moderation always requires the admin permission; global performance/cache management additionally requires personal access.

### Full-featured server

Grant only the features you want players to use. For all personal features and staff moderation, run these commands in server console or RCON:

```text
oxide.grant group default tattoosignartist.use
oxide.grant group default tattoosignartist.native.use
oxide.grant group default tattoosignartist.library.use
oxide.grant group admin tattoosignartist.admin
```

Enable native mode with `"EnableNative3D": true` in the configuration and reload. The library is enabled by default through `EnableTattooLibrary`.

### Native-only server setup

To allow players to paint their own tattoos without custom image imports:

```text
oxide.revoke group default tattoosignartist.use
oxide.grant group default tattoosignartist.native.use
oxide.grant group admin tattoosignartist.admin
```

Set `EnableNative3D` to true and reload. Optionally grant `tattoosignartist.library.use` to the default group for saved designs and recovery; this does not enable image imports. Check inherited permissions and individual grants when restricting access.

**Never grant `tattoosignartist.admin` to the default group.** See [PERMISSIONS.md](PERMISSIONS.md) for individual grants, restrictions and the Rust administrator exemption.

## Key commands

### Players

| Command | Function |
| --- | --- |
| `/tsil gui` | Open Creative Studio |
| `/tattoo` or `/tsil native` | Open your native tattoo editor |
| `/tsil library` | Open your saved tattoo library |
| `/tsil library save <name>` | Save current tattoos or create a new version |
| `/tsil library checkpoint` | Save the currently worn tattoos for recovery |
| `/tsil library restore` | Restore the recovery snapshot |
| `/tsil library undo` | Undo the last library apply |
| `/tsil head <url>` / `/tsil body <url>` | Import a full tattoo texture |
| `/tsil help` / `/tsil library help` | Show available commands |

### Administrators

| Command | Function |
| --- | --- |
| `/tsil admin gui` | Open the moderation dashboard |
| `/tsil admin edit <player>` | Open remote Creative Studio |
| `/tsil admin native <player>` | Open a nearby player's native editor |
| `/tsil admin library <player>` | Inspect and manage a player's saved tattoos |
| `/tsil admin clear <player> <head\|body\|both>` | Remove selected tattoos |
| `/tsil admin restore <player> [backup-id]` | Restore a moderation backup |
| `/tsil admin library <player> lock` | Quarantine personal saves |
| `/tsil admin help` | Show moderation commands |
| `/tsil perf` | Show performance, memory and scheduler diagnostics |

For full command syntax, image import options, version management, RCON and cache/region commands, see [COMMANDS.md](COMMANDS.md).

## Screenshots

Real in-game screenshots of the personal tattoo library, saved-design inspection, Creative Studio, moderation and optional native Rust editor. Native editor screenshots show Rust's own separate interface.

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

## Performance

Designed to minimize unnecessary server-thread work through indexed UV projection, asynchronous map preloading, background rendering and library processing, incremental CUI updates and bounded caches.

The demand-driven scheduler introduced in v0.9.3 is retained in v0.9.8: all ten processing and maintenance timers stop when work has drained. Active native sessions and inspections retain their permission checks.

| Measured idle test (v0.9.3) | Result |
| --- | --- |
| Active work pumps after shutdown | 0/10 |
| Scheduler starts/stops | 61/61 |
| Scheduler errors | 0 |
| Known retained payload after testing | 39.68 MiB |
| Callbacks during 274.5 seconds of inactivity | 2 housekeeping callbacks |

These are maintainer-reported server observations, not controlled load benchmarks. Known retained payload is not total plugin RAM. Individual Unity decoding, native application and persistence operations can still cause main-thread spikes. High-concurrency and long-duration testing remain outstanding.

| Default profile | Preview debounce | Render workers | Model cache budget | Undo history |
| --- | ---: | ---: | ---: | ---: |
| Performance | 500 ms | 1 | 32 MiB | 3 |
| Balanced | 250 ms | 2 | 64 MiB | 5 |
| Quality | 150 ms | 2 | 128 MiB | 10 |

Adaptive sampling and native export resolution are independent of the selected profile. See [PERFORMANCE.md](PERFORMANCE.md) for historical measurements, diagnostic guidance and current concurrency limits.

### Main-thread latency and scalability

v0.9.6 introduces bounded library queues, configurable session limits and a shared soft per-frame budget for scheduled heavy processing. v0.9.7 adds background managed PNG decoding and staged texture capture, reducing synchronous preview work.

| Observed measurement | v0.9.6 | v0.9.7 |
| --- | ---: | ---: |
| Maximum charged pump frame | 132.3 ms | 31.5 ms |
| Library main-thread decode max | 54.3 ms | 0.0 ms |
| Known retained payload estimate | 39.17 MiB | 39.34 MiB |

In the v0.9.7 test, all 26 managed decodes succeeded without Unity fallback. These are separate maintainer-reported test sessions, not controlled load benchmarks or proof of 100+ simultaneous-user capacity. The soft budget cannot interrupt an individual operation. See [PERFORMANCE.md](PERFORMANCE.md) for latency histograms, current capacity limits and remaining bottlenecks.

The v0.9.8 chat-branding smoke test reported a 17.9 ms maximum charged pump frame, 39.64 MiB estimated retained payload, 16 managed decodes with zero fallbacks and zero scheduler errors. Workloads differ from earlier tests; these figures do not establish a performance improvement or high-population capacity.

## Configuration

Edit `oxide/config/TattooSignArtist.json` and reload the plugin. The main server-owner settings are:

| Setting | Default |
| --- | --- |
| `PerformanceProfile` | balanced |
| `EnableNative3D` | false |
| `EnableTattooLibrary` | true |
| `LibraryAutoSave` | true |
| `LibraryRestoreOnRespawn` | false |
| `MaxOpenEditors` | 8 |
| `MaxConcurrentImports` | 2 |
| `MaxLibraryDesigns` | 12 per player |
| `MaxLibraryVersions` | 5 per design |
| `MaxLibraryMiB` | 32 MiB per player (named designs) |
| `LibraryPreviewCacheMiB` | 8 MiB |
| `PreloadVisualMaps` | true |
| `PickerButtonsPerFrame` | 48 |
| `MaxNativeSessions` | 24 |
| `MaxOpenLibraries` | 48 |
| `MaxLibraryPreviews` | 4 |
| `MaxPendingLibraryOperations` | 32 |
| `LibraryQueueTimeoutSeconds` | 60 |
| `MainThreadPumpBudgetMs` | 4 |
| `SessionReservationMiB` | 1024 |
| `EnableManagedPreviewPng` | true |

See [CONFIGURATION.md](CONFIGURATION.md) for additional settings, profile overrides and the server data layout.

## Security and limitations

- Managed preview PNG decoding supports common non-interlaced 8-bit RGB/RGBA textures; unsupported formats use Unity fallback. FileStorage, native application, imports and persistence can still cause main-thread spikes. Global download/disk quotas and high-concurrency testing remain outstanding.
- Custom chat avatars are resolved by Rust through Steam; the selected account must retain the intended public avatar. `Chat.Enabled` disables branding.

- The v0.9.5 GUI uses standard Rust CUI panels; rounded cards, custom icons and native editor styling are not included. Full HD is the primary design target. Other aspect ratios have geometry checks but still require live testing.

- Moderation backups, audit logs, library quarantine and target locks are part of the plugin's protection model. Releasing a quarantined library approves **all retained snapshots**; purging removes named designs, recovery and undo before release.
- Import bans apply to personal custom imports, plugin-launched personal native sessions and personal libraries. Independently opened Rust native sessions and other plugins are outside TattooSignArtist's enforcement.
- Public HTTPS imports use configured download limits and best-effort address checks. Enforce independent server network egress restrictions. Keep player data, drafts, backups, libraries, logs and runtime configuration private.
- Automatic radiation-specific recovery is not implemented. Use a checkpoint and manual restore; respawn recovery is opt-in.
- Native 3D is separate from the mannequin editor; custom PNG placement is not integrated into Rust's native UI. Pending native edits may be saved when a session is forcibly closed.
- Mannequin selection is manual. Original 320 × 512 UV projection maps are retained; zoom improves placement, not map resolution. Layers flatten on Apply and drafts are saved explicitly, with CRC checks.
- Drag placement remains experimental. Picker controls arrive over multiple frames.
- No open-source license has been selected.

See [PERFORMANCE.md](PERFORMANCE.md) and [CHANGELOG.md](CHANGELOG.md) for technical limitations and version-specific known issues, including the remaining high-population testing limitations.

## Documentation

| Guide | Contents |
| --- | --- |
| [Installation](INSTALLATION.md) | Install, upgrade and verify model assets |
| [Permissions](PERMISSIONS.md) | Independent access controls and server setups |
| [Commands](COMMANDS.md) | Full player, moderator and RCON command reference |
| [Configuration](CONFIGURATION.md) | Settings, performance profiles and data layout |
| [Performance](PERFORMANCE.md) | Measurements, scheduler diagnostics and operating limits |
| [Changelog](CHANGELOG.md) | Version history and known issues |

---

**Made by Snus** · Rust / Oxide · C#
