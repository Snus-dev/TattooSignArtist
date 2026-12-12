# Performance and diagnostics

[Back to README](README.md) · [Configuration](CONFIGURATION.md) · [Commands](COMMANDS.md)

The following development measurements were reported by the maintainer on a live Rust server. They are not controlled, matched-workload or high-concurrency benchmarks. Keep the Balanced profile initially and measure on your own server.

## Current behavior — v0.10.11

The compact orbit system preloads only two default front views and loads other angles on demand. The UI refresh adds decorative CUI elements but no new timers or worker pools. Prior v0.9.x measurements below are historical and should not be interpreted as v0.10.11 benchmark results. The complete distribution has 76 baked views, but not all maps are resident simultaneously. `/tsil cache warm` queues the two default front views; other angles are loaded on demand. Diagnostics require both personal access and admin permission (except personal benchmark). Player F1 supports `tattoosignartist.import perf`; server console/RCON does not support personal perf. Test cold-view latency and concurrent editor sessions on your own server.

## Historical benchmarks (v0.9.x and earlier)

The following measurements and eight-view descriptions refer to earlier releases. They do not describe the compact 76-view asset system or establish current throughput.

### Chat-branding smoke test (v0.9.8)

The chat update adds no new timers, image download tasks or rendering changes. The maintainer reported the following in-game diagnostics after confirming the avatar and prefix:

| Measurement | v0.9.7 | v0.9.8 |
| --- | ---: | ---: |
| Maximum charged pump frame | 31.5 ms | 17.9 ms |
| Known retained payload estimate | 39.34 MiB | 39.64 MiB |
| Managed preview PNG decodes | 26 | 16 |
| Unity decode fallbacks | 0 | 0 |
| Scheduler errors | 0 | 0 |

The v0.9.8 screenshot shows two remaining housekeeping pumps armed at the time of capture, five budget overruns and zero rejected sessions. This is a smoke test, not an idle-shutdown or matched-workload benchmark. Retained payload is not total plugin RAM. Existing concurrency and latency limitations remain.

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

## Scalability and main-thread latency (v0.9.6–v0.9.7)

v0.9.6 adds configurable session admission limits, a bounded FIFO personal-library operation queue, rotating processing order and a shared soft main-thread frame budget for six expensive scheduled pumps. Waiting library requests do not retain captured texture arrays. Permissions, moderation restrictions and tattoo state are checked before admission and publication. Inspection safety checks retain their existing cadence.

v0.9.7 separates base-preview capture from view completion, splits head/body capture into stages and moves supported PNG decoding to background workers. Managed decoding accepts non-interlaced 8-bit RGB/RGBA PNGs without color-affecting metadata; unsupported inputs use the original Unity fallback. `EnableManagedPreviewPng` defaults to true. Cold previews may take additional polling intervals; this optimization targets main-thread latency rather than guaranteed lower end-to-end latency.

Maintainer-reported measurements from separate live test sessions:

| Measurement | v0.9.6 | v0.9.7 |
| --- | ---: | ---: |
| Maximum charged pump frame | 132.3 ms | 31.5 ms |
| View completion max | 128.0 ms | <25 ms |
| Base texture capture max | 73.4 ms | <1 ms per staged capture |
| Library main-thread decode max | 54.3 ms | 0.0 ms |
| Library operation max | 32.8 ms | 28.4 ms |
| Known retained payload estimate | 39.17 MiB | 39.34 MiB |

The maximum charged-frame time was 76.2% lower in the observed sessions; workloads were not matched. v0.9.7 recorded 26 managed decodes and zero fallbacks, 32 of 33 view completions under 10 ms, 35 capture stages under 1 ms, 15 soft-budget overruns and zero scheduler errors. Startup decoded all eight mannequin PNGs without Unity fallback. The recorded peak simultaneous editor/library/inspection count was one each; this is not a concurrent-player capacity test. Cold edit-render capture was not exercised in the supplied active diagnostics.

The 4 ms budget is an admission mechanism, not a preemptive limit. Individual operations, direct commands, import/render coroutines, safety checks, native application, FileStorage and persistence can exceed it or run outside it. Library persistence and map/view processing remain measurable bottlenecks. No global bandwidth or disk quota or fair import queue is implemented.

## Operating limits (current defaults)

The v0.10.11 default configuration limits Creative Studio to eight open editors and two concurrent imports. Balanced mode uses two shared render workers. Library inspection is limited to four simultaneous previews (or fewer if the editor limit is lower); personal background library operations are limited by worker availability and a configurable 32-operation queue (waiting plus active). The picker queue is capped at 48 buttons per server frame across editors. Plugin-managed native sessions default to 24 and open library interfaces to 48. These are admission limits, not measured supported concurrency. See [Configuration](CONFIGURATION.md) for all limits.

The 64 MiB Balanced model-cache budget, 8 MiB rendered library-preview cache and 24 MiB source-image budget per editor are separate resource budgets, not a total plugin RAM limit. Worker buffers, native textures, FileStorage and object overhead are additional. High-population capacity and long-duration memory behaviour have not been independently verified.

## Diagnosing idle behaviour

1. Run `/tsil perf` as an authorized moderator with personal access.
2. Close all plugin and managed native sessions; allow pending work and cooldowns to drain.
3. After the next housekeeping ticks, check that active work pumps return to zero. Editor/library housekeeping runs at 30-second intervals and cooldown housekeeping at 60-second intervals while needed. Open inspection and native sessions retain their safety polling.
4. Compare callback deltas and known retained payload over several minutes, rather than treating cumulative Oxide counters or the server-wide managed heap as current plugin RAM.

The default session reservation is 1024 MiB; it is a coarse admission estimate, not a total RAM cap. No forced garbage collection is used. Individual main-thread Unity decodes, native applies, metadata reads and persistence operations may still produce spikes. See [Commands](COMMANDS.md) for the diagnostic commands and [Changelog](CHANGELOG.md) for development history.
