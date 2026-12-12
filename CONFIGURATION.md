# Configuration and data — v0.10.11

[Back to README](README.md) · [Installation](INSTALLATION.md) · [Permissions](PERMISSIONS.md) · [Performance](PERFORMANCE.md)

The plugin generates `oxide/config/TattooSignArtist.json` on installation. Existing values may override defaults. Back up the configuration and runtime data before changes, and reload the plugin after editing the configuration.

## Chat branding (v0.9.8)

The `Chat` object is automatically added on reload when upgrading from v0.9.7. Defaults (fragment of the configuration):

```json
"Chat": {
  "Enabled": true,
  "Prefix": "[TattooSignArtist]",
  "PrefixColor": "#DB8458",
  "MessageColor": "#FFFFFF",
  "IconSteamID": "76561198591419444"
}
```

| Setting | Meaning |
| --- | --- |
| `Enabled` | Disable to restore original player chat replies. |
| `Prefix` | Plugin label; an empty string removes the configured prefix. |
| `PrefixColor` | Six-digit RGB hex colour for the label. |
| `MessageColor` | Six-digit RGB hex colour for message text. |
| `IconSteamID` | SteamID64 as a string; `"0"` selects the native default behavior. |

The official avatar is supplied through Steam, not an image download by the plugin. Keep the selected account's public avatar unchanged. Invalid colours fall back to the defaults; invalid IDs fall back to `0`. Reload after editing. No new permissions or dependencies are required.

## Orbit preview and editor settings

| Setting | Default | Meaning |
| --- | --- | --- |
| `EnablePreviewCensorship` | true | Enables the optional preview overlay and toggle. False disables the overlay entirely. |
| `DefaultPreviewCensorship` | true | Initial state of the overlay in each session. |
| `EnableTexturedMannequin` | true | Use the textured mannequin rather than the lighting-only preview. |
| `AutoSelectMannequinGender` | true | Select representative gender from target; false uses male as default. |
| `EnableAppliedLayerEditing` | true | Allow re-editing applied layers within the same session. |
| `EnableDirectLayerSelection` | true | Enable direct layer selection. |
| `EnableExperimentalOrbit` | true | Legacy config key; forced true during initialization. |
| `DefaultOrbitView` | true | Legacy config key; forced true during initialization. |

The overlay never changes native tattoo data and is not a moderation guarantee. Retain old maps if existing drafts need them.

### Import options

| Setting | Default / range |
| --- | --- |
| `MaxDownloadBytes` | 12,582,912; 1,024–16,777,216 |
| `MaxImageDimension` | 4096; 64–8192 |
| `MaxSourcePixels` | 16,777,216; 262,144–16,777,216 (GUI additionally capped at 4,194,304) |
| `TimeoutSeconds` | 25; 5–60 |
| `CooldownSeconds` | 10; 1–3600 |
| `MaxConcurrentImports` | 2; 1–4 |
| `MaxRedirects` | 5; 0–10 |
| `AllowAllHttpsHosts` | true; false restricts hosts to AllowedHosts |
| `AllowedHosts` | i.imgur.com, cdn.discordapp.com, media.discordapp.net, raw.githubusercontent.com |
| `AllowJpegInput` | true |
| `AutoResizeImages` | true |
| `ResizeMode` | fit on a fresh config; fit, stretch or crop |
| `BackgroundColor` | transparent on a fresh config; transparent or #RRGGBB |

Legacy sizing fields remain for migration, including PreserveAspectRatio, PadTransparentBackground and RequireNativeDimensions. Native output is always native-sized. Keep network egress restrictions independent of plugin URL validation.

## File layout and selected settings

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
        ├── textured/
        │   └── <model-view>.png
        ├── drafts/
        │   └── <SteamID64>.draft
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
| `RequirePermissionForAdmins` | If true, Rust administrators also require the custom-import use permission. Default: false. Native and library permissions are always explicit. |
| `PerformanceProfile` | performance, balanced (default), or quality. |
| `MaxDownloadBytes` | Maximum image download size (default 12 MiB / 12,582,912 bytes). |
| `MaxImageDimension` | Maximum accepted input image dimension (default 4096). |
| `MaxConcurrentImports` | Concurrent imports (default 2). |
| `CooldownSeconds` | Personal import cooldown (default 10 seconds). |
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
| `PreloadVisualMaps` | Asynchronously preload the two compact front views (default true); all other angles load on demand. |
| `PickerButtonsPerFrame` | Global picker-button delivery cap (default 48, range 16–96). |
| `MaxNativeSessions` | Default 24. Maximum plugin-managed native sessions (1–128). |
| `MaxOpenLibraries` | Default 48. Maximum open personal and administrative library interfaces (1–256). |
| `MaxLibraryPreviews` | Default 4. Maximum simultaneous library inspections (1–16), additionally bounded by MaxOpenEditors. |
| `MaxPendingLibraryOperations` | Default 32. Total queued and active personal library operations (1–128). |
| `LibraryQueueTimeoutSeconds` | Default 60. Timeout for waiting library requests (10–180 seconds). |
| `MainThreadPumpBudgetMs` | Default 4. Soft per-frame budget for six heavy scheduled pumps (1–20 ms); not a hard deadline. |
| `SessionReservationMiB` | Default 1024. Estimated session admission budget (128–4096 MiB); not a hard RAM limit. |
| `EnableManagedPreviewPng` | Default true. Background managed decoding of supported preview PNGs; disable for Unity comparison. |

### Performance profiles

| Profile | Preview debounce | Render workers | Model cache budget | Undo history limit |
| --- | ---: | ---: | ---: | ---: |
| Performance | 500 ms | 1 | 32 MiB | 3 |
| Balanced | 250 ms | 2 | 64 MiB | 5 |
| Quality | 150 ms | 2 | 128 MiB | 10 |

Individual configuration overrides may change these defaults. Orbit projection uses baked subpixel coordinates; legacy and orbit sampling paths differ. Performance profiles do not change native texture dimensions. The preview and final export share staged pixels; native output dimensions remain unchanged.

### Profile overrides

`PreviewDebounceMs`, `MaxRenderWorkers`, `ModelCacheMiB` and `UndoHistory` can override the selected profile; zero selects its default. Existing download limits remain independent of the profile. See [Performance](PERFORMANCE.md) for measured results and diagnostic guidance.

### Capacity and decoding notes

Session limits apply to plugin-managed sessions, including moderators. Independently opened Rust native sessions are outside the plugin's limits. Library operation FIFO governs admission/start order, not necessarily completion order. Worker availability and session reservation may impose lower effective capacity than the configured session counts. The reservation includes an allowance for workers even when idle; actual allocations and shared caches are separate. The soft pump budget is not a server-wide frame-time guarantee. Managed preview decoding does not change native export resolution; Unity remains available as a fallback. Cold previews may require additional polling intervals.

## Runtime data safety

Keep personal libraries, recovery and undo snapshots, review locks, drafts, moderation backups, logs and server configuration private. Never commit them to this repository. Do not overwrite or delete existing runtime files when installing the included model assets. Cache invalidation tracks plugin mutations rather than manual changes to storage; abrupt termination can leave ignored staging files. Recovery and undo snapshots have separately bounded storage outside the named-design budget.
