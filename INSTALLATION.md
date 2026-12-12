# Installation — v0.10.11

**This repository version is source-only pending compact asset publication.** For a fresh installation, obtain the v0.10.8 compact asset package or equivalent complete v0.10.11 distribution. Do not use the repository ZIP as a standalone installer.

1. Install Oxide on a compatible Rust dedicated server.
2. Extract the compact asset package. If it contains `packed_maps/`, run its `Restore-ProjectionMaps.py` with Python 3 to verify and restore maps.
3. Copy the v0.10.11 `TattooSignArtist.cs` to `oxide/plugins/`.
4. Merge the 228 runtime assets into `oxide/data/TattooSignArtist/`, preserving the `textured/` subdirectory and compressed `.map.gz` files.
5. Run `oxide.reload TattooSignArtist`.
6. Grant permissions described in [PERMISSIONS.md](PERMISSIONS.md).
7. Test editor, library, moderation, camera controls and native output on your server.

Existing v0.10.8–v0.10.10 servers with compact assets only need the C# replacement. Back up config and runtime data before upgrading. Preserve old projection assets if saved drafts reference them. Do not delete libraries, moderation data, backups or player drafts. Missing maps may prevent old drafts from reopening; no automatic geometry migration is claimed.

### Runtime asset layout

```text
oxide/data/TattooSignArtist/
  male-orbit000n.png
  male-orbit000n.map.gz
  female-orbit000n.png
  female-orbit000n.map.gz
  ... (remaining views)
  textured/
    male-orbit000n.png
    female-orbit000n.png
    ... (remaining views)
```

There are 38 views for each gender, each with a lighting PNG, textured PNG and matching map. File names are case-sensitive on Linux. Python is only needed for unpacking compressed distributions, not runtime. Windows/Linux live compatibility should be verified locally.

## Historical upgrades

## Upgrading from v0.9.7 to v0.9.8

Back up existing configuration and runtime data, replace only `TattooSignArtist.cs`, then run `oxide.reload TattooSignArtist`. The `Chat` configuration is added automatically; existing model files, permissions and personal tattoo data remain unchanged. Test `/tsil help` and `/tsil status` in-game to verify version, prefix and avatar; see [CONFIGURATION.md](CONFIGURATION.md) for customization. The maintainer confirmed the chat branding in-game. No full regression or high-concurrency test is claimed for this update.

## Upgrading to v0.9.7

Replace only the C# plugin if compatible model data is already installed. Existing configuration is migrated; review the new editor, source-memory, layer and backup limits. Keep draft data and moderation history private and include them in server backups. `EnableNative3D` defaults to false; Creative Studio does not need native mode.

The v0.9.7 update retains the v0.9.3 scheduler and v0.9.5 GUI. It includes the v0.9.6 capacity limits and library queue plus v0.9.7 managed preview decoding. No new permissions or replacement model files are required; eight configuration settings are added with defaults. The layout targets Full HD first; check your clients' UI scaling and aspect ratios. The original mannequin PNG/map files are still required and do not need replacement. Existing v0.9.2 library data, original model assets and cache settings remain compatible. After reload, allow the models to preload, test all editor and library workflows, and close all interfaces. After outstanding work and cooldowns expire, the next housekeeping ticks should stop the remaining pumps. Verify `/tsil perf` reports zero active pumps, matching start/stop counts and no errors. Record a second reading after several idle minutes.

After upgrading, keep the Balanced profile and new capacity defaults initially. Test all mannequin views, existing tattoos, import/Preview/Apply, library restoration, moderation and native sessions. Use `/tsil perf` to inspect managed decoder successes/fallbacks, latency buckets, capacity peaks and queue waits. If preview decoding differs unexpectedly, set `EnableManagedPreviewPng` to false and reload for comparison. See [CONFIGURATION.md](CONFIGURATION.md) and [PERFORMANCE.md](PERFORMANCE.md).

## Tattoo Library setup

Back up the full server data directory before replacing the plugin. Existing v0.9.0–v0.9.1 library files remain compatible. Personal library data is stored under `oxide/data/TattooSignArtist/library/<SteamID64>/`, including designs, recovery, undo and moderation quarantine markers. Keep these files private; never copy them into a public repository.

```text
oxide.grant group default tattoosignartist.library.use
```

The library is enabled by default but requires its own permission. Open it with `/tsil library`. Staff can inspect and manage saved versions using `/tsil admin library <player>`. Install the model assets for mannequin previews.

Default limits are 12 named designs, five versions each and a 32 MiB named-design storage budget per player. Recovery and undo use separately bounded storage. `LibraryPreviewCacheMiB` defaults to 8 (0 disables caching). `LibraryAutoSave` defaults to true; `LibraryRestoreOnRespawn` defaults to false. Use `/tsil library checkpoint` before radiation exposure and restore manually afterwards. Do not assume automatic radiation recovery is available.

Check permission separation, quarantine, save/restore, restart persistence and simultaneous operations on your own staging server before deployment.

## Performance configuration

`PreloadVisualMaps` defaults to `true`; the eight visual maps are processed asynchronously and retained subject to the configured cache budget. `PickerButtonsPerFrame` defaults to `48` (allowed range 16–96), limiting picker delivery per server frame. Keep the default Balanced profile initially. Use `/tsil perf` as a moderator to inspect loading failures, cache usage, CUI times and pending editor work. `/tsil cache warm` queues all eight views. `/tsil cache clear` clears the shared cache; open editors retain their references. Test cold and warm editor opening on a staging server. Existing model files are unchanged.

## Native-only server setup

For native-only player access, set `"EnableNative3D": true` in `oxide/config/TattooSignArtist.json`, reload the plugin, and run:

```text
oxide.revoke group default tattoosignartist.use
oxide.grant group default tattoosignartist.native.use
oxide.grant group admin tattoosignartist.admin
```

Players can then open their own native editor using `/tattoo` or `/tsil native` without custom image importing. Check individual grants and inherited group permissions as well. Rust administrators may still use custom imports under the existing configurable exemption; personal native editing always requires the explicit native permission, including for Rust administrators. Moderators retain remote editing and moderation through `tattoosignartist.admin`. Grant `tattoosignartist.native.use` separately to any moderators who also need personal native editing.

Existing native users must be granted the new permission explicitly when upgrading; no permissions are automatically migrated. Existing model data remains compatible.

To also offer personal tattoo storage on a native-only server, grant the independent library permission:

```text
oxide.grant group default tattoosignartist.library.use
```

Ensure `EnableTattooLibrary` is true. This does not grant custom image imports. Library access is explicit even for Rust administrators; moderation permission independently authorizes inspection and management of other players' saved libraries. Import bans and library quarantine restrict personal restoration. No new permissions are automatically granted on upgrade.

## Experimental native 3D

Set `EnableNative3D` to `true` in the generated configuration and reload on a staging server. Use `/tattoo` or `/tsil native` with `tattoosignartist.native.use`, or `/tsil admin native <player>` with `tattoosignartist.admin`. The server assembly used for development exposes `BasePlayer.StartTattooSession(BasePlayer artist)`, `TattooArtist`, and `RequestEndTattooSession()`. Test compatibility against the deployed build. Native mode is separate from custom PNG placement; keep the existing model data for that editor.
