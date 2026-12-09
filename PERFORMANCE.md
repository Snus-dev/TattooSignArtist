# Performance and diagnostics

[Back to README](README.md) · [Configuration](CONFIGURATION.md) · [Commands](COMMANDS.md)

The following development measurements were reported by the maintainer on a live Rust server. They are not controlled, matched-workload or high-concurrency benchmarks. Keep the Balanced profile initially and measure on your own server.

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

## Current operating limits

The default configuration limits Creative Studio to eight open editors and two concurrent imports. Balanced mode uses two shared render workers. Library inspection is limited to four simultaneous previews (or fewer if the editor limit is lower); personal background library operations are limited by worker availability and a four-operation cap. The picker queue is capped at 48 buttons per server frame across editors. The native editor and ordinary library interface do not have separate global session caps in v0.9.3.

The 64 MiB Balanced model-cache budget, 8 MiB rendered library-preview cache and 24 MiB source-image budget per editor are separate resource budgets, not a total plugin RAM limit. Worker buffers, native textures, FileStorage and object overhead are additional. High-population capacity and long-duration memory behaviour have not been independently verified.

## Diagnosing idle behaviour

1. Run `/tsil perf` as an authorized moderator with personal access.
2. Close all plugin and managed native sessions; allow pending work and cooldowns to drain.
3. After the next housekeeping ticks, check that active work pumps return to zero. Editor/library housekeeping runs at 30-second intervals and cooldown housekeeping at 60-second intervals while needed. Open inspection and native sessions retain their safety polling.
4. Compare callback deltas and known retained payload over several minutes, rather than treating cumulative Oxide counters or the server-wide managed heap as current plugin RAM.

No forced garbage collection is used. Individual main-thread Unity decodes, native applies, metadata reads and persistence operations may still produce spikes. See [Commands](COMMANDS.md) for the diagnostic commands and [Changelog](CHANGELOG.md) for development history.
