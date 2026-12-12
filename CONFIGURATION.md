# Configuration and data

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

## Orbit preview settings (v0.10.11)

`EnablePreviewCensorship` and `DefaultPreviewCensorship` default to true. The first controls whether the preview overlay feature is available; the second sets its initial state. The overlay never alters native tattoo pixels. `EnableTexturedMannequin` remains configurable; compact orbit is the default. Old `EnableExperimentalOrbit` and `DefaultOrbitView` values are normalized to true. Retain old assets if existing drafts need them.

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
| `PreloadVisualMaps` | Asynchronously preload the eight visual maps (default true). |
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

Individual configuration overrides may change these defaults. Adaptive placement sampling is independent of the performance profile, with up to 16 samples per projected pixel. The preview and final export share staged pixels; native output dimensions remain unchanged.

### Profile overrides

`PreviewDebounceMs`, `MaxRenderWorkers`, `ModelCacheMiB` and `UndoHistory` can override the selected profile; zero selects its default. Existing download limits remain independent of the profile. See [Performance](PERFORMANCE.md) for measured results and diagnostic guidance.

### Capacity and decoding notes

Session limits apply to plugin-managed sessions, including moderators. Independently opened Rust native sessions are outside the plugin's limits. Library operation FIFO governs admission/start order, not necessarily completion order. Worker availability and session reservation may impose lower effective capacity than the configured session counts. The reservation includes an allowance for workers even when idle; actual allocations and shared caches are separate. The soft pump budget is not a server-wide frame-time guarantee. Managed preview decoding does not change native export resolution; Unity remains available as a fallback. Cold previews may require additional polling intervals.

## Runtime data safety

Keep personal libraries, recovery and undo snapshots, review locks, drafts, moderation backups, logs and server configuration private. Never commit them to this repository. Do not overwrite or delete existing runtime files when installing the included model assets. Cache invalidation tracks plugin mutations rather than manual changes to storage; abrupt termination can leave ignored staging files. Recovery and undo snapshots have separately bounded storage outside the named-design budget.
