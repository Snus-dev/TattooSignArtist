# Changelog

## 0.10.11 — Unified UI Refresh (maintainer-approved)
- Unified visual styling for Creative Studio, Admin Studio, library, saved-design inspection, moderation and loading screens. Retained warm charcoal and Rust-orange theme.
- Cumulative v0.9.9–v0.10.10 work: representative textured orbit mannequins, draggable sliders, two-axis rotation, vertical pan, optional preview censorship, refined censor placement, same-session layer editing and compact assets.
- 228 runtime files for fresh installations; preserve old view assets when needed by existing drafts. Existing v0.10.8+ assets unchanged by UI refresh.
- Approved source and all 228 compact runtime asset paths are present on main. The repository ZIP is the complete fresh-install package. See [release notes](RELEASE-0.10.11.md). No independent live regression or performance benchmark claimed.

## 0.10.10 — Censor Refinement (local development, included in 0.10.11)
- Refined lower preview masks and separate smaller female chest overlays; projection data unchanged.

## 0.10.9 — Censor Fit (local development)
- Tightened preview coverage while preserving the toggle and native tattoo data.

## 0.10.8 — Compact Orbit (local development)
- Retained only one representative model per gender, with 38 views each. Fresh installs require 228 files; old draft maps remain optional locally. Preload only two front views.

## 0.10.7 — Clothing-Free Orbit (local development)
- Removed separate clothing meshes from preview, regenerated corresponding projection maps and recalibrated overlay coverage.

## 0.10.6 — Advanced Camera Controls (local development)
- Added pitch, vertical pan, camera reset and censorship toggle; 76 views total with matching projection maps.

## 0.10.5 — Corrected Textures (local development)
- Corrected texture wrapping and head/body skin matching; orbit becomes default.

## 0.10.4 — Draggable Sliders (local development)
- Replaced click tracks with native draggable handles; preview refresh on release.

## 0.10.3 — Slider UI (local development)
- Added slider tracks, numeric inputs and preview-only gray masks.

## 0.10.2 — Orbit and Projection Quality (local development)
- Added baked 30-degree yaw orbit views and experimental geometry-derived subpixel projection.

## 0.10.1 — Interactive Placement (local development)
- Added same-session applied-layer editing and interactive placement refinements.

## 0.10.0 — Textured Mannequin (local development)
- Representative textured previews and automatic gender selection.

## 0.9.9 — Appearance Diagnostics (local development)
- Added read-only native appearance and legacy candidate diagnostics.

## 0.9.8 — Chat Branding (server-tested)
- Added configurable native chat branding with the official Steam avatar `76561198591419444`, orange prefix and configurable message colour.
- Centralized player chat replies using Oxide's player reply API; console/RCON moderation output remains separate. Configuration is migrated automatically, with validation of colour and SteamID settings and an opt-out.
- Corrected stale help and status version labels. No changes to transformation controls, permissions, model assets, scheduler or rendering engine.
- Maintainer confirmed the custom avatar, prefix, help and performance replies in-game. Smoke-test diagnostics: 17.9 ms maximum charged pump frame, 39.64 MiB known retained payload estimate, 16 managed decodes, zero fallbacks and zero scheduler errors. Not a matched-workload benchmark.
- Exact approved chat-branding source published; previous experimental rotation changes are excluded.

## 0.9.7 — Main-Thread Latency Optimization (server-tested)
- Managed background preview PNG decoding for supported non-interlaced 8-bit RGB/RGBA images; Unity fallback and configurable opt-out retained.
- Staged head/body capture and preview publication; background decoding of mannequin assets and existing tattoo textures during cold rendering.
- Added capture, decode, publication and per-pump latency histograms.
- Preserved v0.9.6 admission limits, queue and scheduler; retained v0.9.5 GUI, original model assets, permissions and library format.
- Maintainer-reported live diagnostics: 26 successful managed decodes, zero fallbacks, maximum charged pump frame 31.5 ms versus 132.3 ms in a separate v0.9.6 session, and 39.34 MiB estimated retained payload.
- Exact approved test source published. Concurrent-user stress testing, cold render capture coverage and independent pixel-equivalence testing remain outstanding.
- Known cosmetic issue: `/tsil help` still displays v0.9.5; plugin metadata and debug output correctly report v0.9.7. Direct server/RCON perf command is not implemented.

## 0.9.6 — High Population Optimization (local server-tested build, included in 0.9.7)
- Added configurable native/library/inspection session limits, bounded FIFO personal-library queue and estimated session reservation.
- Added fair admission between six heavy scheduled pumps under a soft per-frame budget; original inspection safety checks retained.
- Added capacity, queue wait and budget diagnostics.
- Soft scheduling cannot preempt individual operations or cap all server-thread work; no global disk/bandwidth quotas or import queue. High-population capacity remains unverified.

## 0.9.5 — UI Polish (server-tested)
- Refined warm charcoal and orange-red theme across Creative Studio, Admin Studio, moderation, personal and administrative libraries, and design inspection.
- Full HD-first layout, consistent window margins, corrected transform control spacing, aligned preview panels, neutral inputs and opaque backdrop.
- Recoloured only non-projectable flat mannequin background pixels in memory; original 16 model assets and native output are unchanged.
- Cached background-encoded empty mannequin previews; hide unnecessary single-page pagination.
- Preserved the v0.9.3 scheduler, library format, permissions and rendering engine. Updated the debug version label.
- Maintainer confirmed functionality and supplied live screenshots of all seven interfaces. Other resolution checks are geometric, not live compatibility certification. High-population optimizations are not included.
- Exact approved test source published.

## 0.9.4 — CUI Redesign (local development build)
- Introduced the new charcoal/orange-red palette, grouped card surfaces and reorganized editor actions.
- Superseded by the polished v0.9.5 release.

## 0.9.3 — Idle Performance & Memory Optimization (server-tested)
- Replaced ten permanent recurring timers with demand-driven work pumps, retaining active intervals and safety checks.
- Reused polling buffers, released references after callbacks, pruned expired cooldown entries and added timer cleanup and throttled error reporting.
- Added scheduler activity, uptime, timing, error and retained-payload diagnostics to `/tsil perf`.
- Preserved v0.9.2 permissions, configuration, library storage format, model assets, rendering and cache budgets.
- Maintainer reported successful idle startup and shutdown tests. After active use, only two housekeeping callbacks occurred over 274.5 seconds; active pumps reached 0/10, starts/stops matched at 61/61, errors remained zero and known retained payload stayed at 39.68 MiB.
- Exact tested source published. Retained payload is an estimate, not total plugin memory; long-duration and high-concurrency stress tests remain outstanding.
- Known cosmetic issue: debug/status configuration line still displays v0.9.2; plugin metadata correctly identifies v0.9.3.

## 0.9.2 — Library Performance (server-tested)
- Background preparation of personal named-design operations and snapshot reads, with main-thread permission, moderation and tattoo-state checks before publishing.
- Bounded rendered PNG cache, split texture decoding and library timing diagnostics.
- Personal mannequin previews and administrative inspection of recovery and undo snapshots.
- Explicit `/tsil library checkpoint` for manual recovery, including before radiation exposure; no automatic radiation detection.
- Same library storage format and all original model assets retained.
- Maintainer reports successful functionality testing. Observed library operation maximum decreased from 31.4 ms to 20.5 ms and decode maximum from 26.4 ms to 22.5 ms in separate test sessions. Concurrent stress and moderation race testing not independently verified.
- Exact approved test source published.

## 0.9.1 — Library Inspection
- Read-only moderator mannequin inspection of saved versions, including offline libraries by SteamID64.
- Eight male/female views with background preview processing and cleanup.
- Maintainer confirmed functionality and saved design persistence across restart.

## 0.9.0 — Tattoo Library
- Independent `tattoosignartist.library.use` permission and personal library GUI.
- Persistent named designs, version history, Wear, delete, recovery, undo and deduplicated native textures.
- Optional respawn recovery and automatic snapshots of plugin-managed changes.
- Library moderation GUI, inspection of metadata, deletion, purge, persistent quarantine and explicit release.
- Configurable storage limits and diagnostics.

## 0.8.3 — Native Permission Separation (server-tested)
- New independent `tattoosignartist.native.use` permission for personal native editing.
- Added `/tattoo` shortcut; `/tsil native` no longer requires custom-import access.
- Native permission is explicit even for Rust administrators. Existing custom-import exemption and remote moderation permissions are unchanged.
- Permission-aware native editor buttons, native-only help, and session permission rechecks.
- Existing import bans and session conflict checks retained. No automatic permission grants on upgrade.
- All v0.8.2 rendering, model assets and performance optimizations preserved.
- Maintainer reports successful live server testing; exact local test source published.

## 0.8.2 — CUI Optimization
- Global round-robin picker delivery with configurable per-frame button cap (default 48).
- Cached full-view picker JSON, incremental control groups and redundant status update suppression.
- Stale picker delivery and command guards for view switching and closing.
- Separate JSON serialization, publication, picker geometry and batch diagnostics.
- Maintainer-reported maximum CUI time: 117.7 ms in v0.8.1 versus 2.3 ms in v0.8.2 (approximately 98% lower); maximum view completion: 55.3 ms versus 22.5 ms. Separate test sessions, not a controlled load benchmark.
- All eight maps loaded without errors; original model data, render engine and native output quality retained.
- Exact locally tested source published. Concurrent-user/load benchmarking remains outstanding.

## 0.8.1 — Performance Update (included in 0.8.2)
- Asynchronous model loading, UV decompression, validation and spatial index construction.
- Automatic preloading, on-demand loading queue and bounded shared cache.
- Background base preview compositing/PNG encoding, reduced picker payload and detailed timing diagnostics.
- New `PreloadVisualMaps` option and `/tsil cache warm` command.
- Maintainer verified compilation and live server preloading; all eight maps loaded successfully.

## 0.8.0 — Creative Studio (server-tested)
- Redesigned standalone mannequin editor with a larger viewport, zoom-aware placement, numeric transforms, fine/coarse controls and mirroring.
- Editable uncommitted layers, view switching with preserved placement, explicit persistent drafts and CRC-checked recovery.
- Adaptive alpha-aware placement sampling independent of performance profile; lossless native-size textures retained.
- Download progress and cancellation, previous source preservation on failed replacement, queued Apply and unsaved-design warnings.
- Moderation search and filters, confirmation prompts, bounded timestamped backups and archive restore.
- Configurable editor limits, idle timeout, layer/source budgets and backup retention.
- Original UV assets remain compatible; no unified native overlay. Separate v0.7.0 native mode remains optional and experimental.
- Maintainer reports successful live server testing. Exact tested C# source published without modification; independent benchmarking remains outstanding.

## 0.7.0 — Experimental Native 3D Session Mode
- Opt-in native Rust character editor launch from commands and both plugin GUIs.
- Personal and nearby remote session support using the native target/artist API.
- Existing permission gates, plugin-session conflict checks, remote pre-edit backups and audit records.
- Session tracking and native close requests on permission loss or unload.
- Existing visual custom PNG editor retained; live arbitrary custom PNG previews inside native 3D are not implemented.
- Native API inspected in supplied assembly; compilation and live compatibility testing pending.

## 0.6.4 — Permission Fix
- Allow non-admin players with `tattoosignartist.use` to import and edit their own tattoos.
- Retain configurable Rust admin exemption, moderation permission checks, import bans and target locks.
- Restrict global diagnostics, shared UV region changes and cache management to moderators.
- Update user-facing permission messages.
- Static permission-logic checks completed; live compilation and server testing pending.

## 0.6.3 — Remote Visual Editor
- Reuse visual/UV editor for selected moderation target.
- Target-specific previews, apply, undo/redo and editing locks.
- Backups and audit logging for remote edits.

## 0.6.2 — Moderation
- Separate permission, dashboard, inspect/clear/set/restore/ban/unban/cancel.
- Persistent previous-state backup and audit log.
- Server console/RCON command route.

## 0.6.1
- Made by Snus branding in placement editor.

## 0.6.0 — Optimized Visual Engine
- Indexed projection, shared model cache, staged preview processing and partial CUI updates.
- Performance profiles, diagnostics, experimental drag and undo/redo.

## 0.5.0
- Mesh-derived visual body editor with eight views.

## 0.4.0
- CUI texture editor and configurable UV regions.

## 0.3.x
- Native Rust API, public HTTPS imports, automatic PNG/JPEG conversion and resizing.

Historical entries summarize development changes, not certification of live server compatibility.
