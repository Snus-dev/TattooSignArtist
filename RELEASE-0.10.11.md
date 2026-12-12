# v0.10.11 — Unified UI Refresh

[Home](README.md) · [Installation](INSTALLATION.md) · [Commands](COMMANDS.md) · [Permissions](PERMISSIONS.md) · [Configuration](CONFIGURATION.md) · [Performance](PERFORMANCE.md)

Maintainer-approved build, published on main. [Download the complete repository ZIP](https://github.com/Snus-dev/TattooSignArtist/archive/refs/heads/main.zip).

## Changes

- Unified charcoal and Rust-orange styling across custom studio, library, inspection, moderation and loading screens.
- Compact representative male/female mannequins with 38 views each and matching geometry-based projection maps.
- Independent draggable yaw, pitch, zoom and vertical pan controls; camera reset; optional preview-only censorship.
- Same-session applied-layer editing and direct selection; existing library, moderation, recovery, chat branding, native editor and scheduler retained.

## Installation

All 228 required compact runtime assets are present in the repository: 76 lighting PNGs, 76 textured PNGs and 76 compressed projection maps. Existing v0.10.8+ installations with intact compact assets require only the source replacement. Earlier installs should merge the full assets and retain older draft maps where needed.

See [Installation](INSTALLATION.md) and [Changelog](CHANGELOG.md).

## Verification and limitations

The approved C# source is unchanged (Git blob `be600fe921c14e70ee973dc5642bdd0293e0556f`). Repository asset paths are complete. The native UV correspondence is experimental; representative models are not exact player appearance, rotation is discrete and previews update upon slider release. No independent v0.10.11 cross-platform compilation, full regression or concurrent-player benchmark is claimed. Censorship is not a moderation filter.

No new runtime dependency is required. Confirm redistribution rights for Rust-derived assets before redistribution.
