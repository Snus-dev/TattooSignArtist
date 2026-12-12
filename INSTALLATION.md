# Installation — v0.10.11

[Home](README.md) · [Installation](INSTALLATION.md) · [Commands](COMMANDS.md) · [Permissions](PERMISSIONS.md) · [Configuration](CONFIGURATION.md) · [Performance](PERFORMANCE.md)

## Fresh installation

1. Install Oxide on a compatible Rust dedicated server.
2. [Download the complete repository ZIP](https://github.com/Snus-dev/TattooSignArtist/archive/refs/heads/main.zip).
3. Extract it and copy `TattooSignArtist.cs` to `oxide/plugins/`.
4. Merge the repository's `data/TattooSignArtist/` folder into `oxide/data/TattooSignArtist/`. Preserve all filenames and the `textured/` subdirectory. Leave `.map.gz` files compressed.
5. Reload: `oxide.reload TattooSignArtist`.
6. Grant the appropriate [permissions](PERMISSIONS.md) and test the commands below.

The GitHub package already contains the 228 runtime assets. No Python script, separate model download or manual decompression of projection maps is required.

## Required assets

| File type | Male | Female | Total |
| --- | ---: | ---: | ---: |
| Lighting PNG | 38 | 38 | 76 |
| Textured PNG | 38 | 38 | 76 |
| Compressed projection map | 38 | 38 | 76 |
| Total | 114 | 114 | 228 |

Each view has a lighting PNG and matching `.map.gz` in the root and a matching textured PNG in `textured/`. The filename suffix `n` identifies the compact clothing-free orbit view. Pitch suffixes encode pitch plus 90 degrees: `p045` = −45°, `p135` = +45°; the fixed-yaw pole views use `p000` and `p180`. Zero pitch has no pitch suffix.

```text
oxide/
  plugins/
    TattooSignArtist.cs
  config/
    TattooSignArtist.json       (generated on load)
  data/
    TattooSignArtist/
      male-orbit000n.png
      male-orbit000n.map.gz
      female-orbit000n.png
      female-orbit000n.map.gz
      ... remaining views
      textured/
        male-orbit000n.png
        female-orbit000n.png
        ... remaining views
```

## Upgrading

- **v0.10.8–v0.10.10:** replace only the C# file if all compact assets are already present.
- **Earlier versions:** install the C# file and all compact assets. Merge, do not replace the entire runtime data directory. Older saved drafts may reference older map generations, so retain their original assets locally.
- Back up the existing config, drafts, personal libraries and moderation storage. Do not overwrite or delete them. Reload the plugin; existing configuration values may override new defaults.
- The last v0.9.8 repository snapshot is [available in Git history](https://github.com/Snus-dev/TattooSignArtist/tree/0e6c7cc795cccb8311eddd4d854025c50b6716a1).

## Server setup and verification

```text
oxide.grant group default tattoosignartist.use
oxide.grant group default tattoosignartist.library.use
oxide.grant group admin tattoosignartist.admin
```

Optional: set `EnableNative3D` to true, reload, then grant `tattoosignartist.native.use` to the desired players. Native-only servers can omit custom import access; see [Permissions](PERMISSIONS.md).

Test `/tsil status`, `/tsil gui`, `/tsil library`, `/tsil admin gui` and, with both gates, `/tsil perf`. Verify camera angles, import and Apply, library save/restore, moderation permissions and restart persistence on a staging server.

## Troubleshooting

| Symptom | Check |
| --- | --- |
| Missing mannequin / failed view | Exact path, filename case, compressed map and matching PNGs. Do not nest another data directory. |
| Slow first view | Only the two default front views preload; remaining views load on demand. Check perf and cache statistics. |
| Import fails | Public HTTPS direct image URL, redirect/host rules, image and download limits, cooldown and concurrent jobs. |
| Native editor unavailable | EnableNative3D, native permission, ready player and no conflicting session. Remote launch requires a nearby eligible target. |
| Library access denied | Library feature, independent permission, import restrictions, quarantine and session state. |
| Existing draft cannot reopen | Restore the original view assets referenced by that draft; do not assume maps can be migrated. |

Use exact filename case on Linux. Windows and Linux are intended deployment environments, but live testing on both is not independently documented. Native mode depends on the Rust server build. The maintained plugin version is v0.10.11, not a guarantee of compatibility with every later Rust update.
