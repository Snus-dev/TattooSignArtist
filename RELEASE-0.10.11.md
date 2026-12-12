# v0.10.11 — Unified UI Refresh

Maintainer-approved source. This repository version is **source-only until the compact runtime assets are published**. Do not treat its automatic GitHub ZIP as a complete fresh installation. The previous complete v0.9.8 installation is available at [this commit](https://github.com/Snus-dev/TattooSignArtist/tree/0e6c7cc795cccb8311eddd4d854025c50b6716a1). Main now contains v0.10.11; the compact assets must be installed separately.

## Cumulative changes since v0.9.8

- Two representative light-skinned male and female mannequins, textured orbit preview by default; old model generations no longer required for fresh installs.
- 38 baked views per gender: yaw at 30-degree intervals, pitch at -45, 0 and +45 degrees, plus fixed-yaw top and bottom views.
- Draggable camera controls for yaw, pitch, zoom and vertical pan; independent reset. Preview refreshes on slider release.
- Preview-only censorship toggle and refined coverage; no change to native tattoo textures.
- Experimental geometry-based tattoo projection and same-session applied-layer editing; native UV correspondence is not independently verified.
- Unified warm charcoal / Rust-orange custom UI: Creative and Admin Studio, library, saved design inspection, moderation and loading dialog. Better contrast, card hierarchy, outlined controls and slider styling.
- Existing permissions, native editor, library, recovery, moderation, chat branding and scheduler retained.

## Install and upgrade

Existing v0.10.8–v0.10.10 installations with the compact assets: replace the plugin C# file and reload. Fresh installs require 228 runtime assets (76 lighting PNGs, 76 textured PNGs and 76 projection maps) from the compact asset package. Preserve previous maps for existing drafts and never delete runtime player data. See INSTALLATION.md.

The maintainer approved this exact build for publication. No independent Rust compilation, broad regression testing or cross-platform live testing is claimed here. Continuous 3D rendering and exact player-specific model reconstruction are not implemented. Asset redistribution rights should be confirmed before public upload.

Verified source Git blob: `be600fe921c14e70ee973dc5642bdd0293e0556f`.
