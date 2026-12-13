# TattooSignArtist

**Made by Snus**

Custom tattoo importing, visual placement, saved designs and moderation for Rust dedicated servers running Oxide.

![Version](https://img.shields.io/badge/version-0.10.11-blue)
![Platform](https://img.shields.io/badge/platform-Rust%20%2F%20Oxide-orange)
![Status](https://img.shields.io/badge/status-maintainer%20approved-blue)

**[Download complete package](https://github.com/Snus-dev/TattooSignArtist/archive/refs/heads/main.zip)** · [Installation](INSTALLATION.md) · [Commands](COMMANDS.md) · [Permissions](PERMISSIONS.md) · [Changelog](CHANGELOG.md)

## What's new in v0.10.11

Unified warm charcoal and Rust-orange styling across the Creative Studio, Admin Studio, Tattoo Library, saved-design inspection, moderation and loading screens. The compact orbit system is now standard, with independent camera controls and optional preview censorship.

## Features

| Creative Studio | Tattoo Library | Server administration |
| --- | --- | --- |
| Import HTTPS PNG/JPEG artwork | Named designs and versions | Search online and sleeping players |
| Visual placement and UV editing | Inspect saved tattoos | Remote visual and optional native editing |
| Draggable transform and camera sliders | Restore and undo | Clear, replace and restore tattoos |
| Scale, rotate, opacity and mirroring | Manual recovery checkpoints | Library quarantine and moderation |
| Staged layers, drafts, Undo/Redo | Optional automatic recovery | Audit logs, backups and permissions |

The visual editor uses two representative textured mannequins (male and female), each with 38 baked views. Horizontal rotation uses 30° steps; pitch supports −90°, −45°, 0°, +45° and +90°. Zoom is 100–400%, with vertical pan and camera reset. Camera previews refresh on slider release; this is not a continuous 3D renderer. Gender can be selected automatically from the target; the preview is not an exact reproduction of their appearance.

Native output uses 512 × 512 head and 2048 × 1024 body textures. The optional native Rust tattoo editor is a separate feature with independent permissions.

## Quick start

1. [Download the repository ZIP](https://github.com/Snus-dev/TattooSignArtist/archive/refs/heads/main.zip) and extract it.
2. Copy `TattooSignArtist.cs` to `oxide/plugins/`.
3. Merge `data/TattooSignArtist/` into `oxide/data/TattooSignArtist/`, preserving the `textured/` subdirectory and compressed `.map.gz` files.
4. Run `oxide.reload TattooSignArtist`.
5. For a full-featured player setup, grant the features you want (for native-only players, use the [native-only setup below](#native-only-server-setup--tattoo) instead):

```text
oxide.grant group default tattoosignartist.use
oxide.grant group default tattoosignartist.library.use
oxide.grant group admin tattoosignartist.admin
```

All 228 compact runtime assets are included in the repository. No Python restoration step is needed for the GitHub ZIP. Existing v0.10.8+ installations only need the updated C# source if their assets are intact. Back up player data before upgrading.

For optional native editing, set `EnableNative3D` to true, reload and grant `tattoosignartist.native.use`. For servers where only staff may import custom artwork, follow the dedicated setup below.

## Native-only server setup — `/tattoo`

Server owners can offer Rust's built-in tattoo editor to regular players without allowing custom image imports. Administrators retain the full TattooSignArtist toolset, including Creative Studio, custom PNG/JPEG imports, personal libraries, remote editing, backups and moderation.

Players simply type **`/tattoo`** in chat to open their own character in Rust's native tattoo editor. `/tsil native` is an alternative command. No custom-import permission is needed.

### 1. Enable native editing

After installing the plugin and its assets, edit `oxide/config/TattooSignArtist.json`. Set these values in the existing configuration (do not replace the entire file):

```json
{
  "EnableNative3D": true,
  "RequirePermissionForAdmins": true,
  "EnableTattooLibrary": true
}
```

Native editing is experimental and disabled by default. Requiring explicit custom-import permission for Rust administrators makes the access policy predictable; the admin group will receive that permission below. Keep the library enabled so administrators can still use their personal libraries.

Reload from the server console:

```text
oxide.reload TattooSignArtist
```

### 2. Restrict regular players to the native editor

Run these commands in the dedicated server console or RCON:

```text
oxide.revoke group default tattoosignartist.use
oxide.revoke group default tattoosignartist.library.use
oxide.revoke group default tattoosignartist.admin
oxide.grant group default tattoosignartist.native.use
```

### 3. Keep full access for administrators

```text
oxide.grant group admin tattoosignartist.use
oxide.grant group admin tattoosignartist.native.use
oxide.grant group admin tattoosignartist.library.use
oxide.grant group admin tattoosignartist.admin
```

These examples assume your staff belong to the Oxide `admin` group. Use your actual staff group if different. Check individual and other inherited group grants as well: revoking access from `default` does not remove access granted elsewhere. Never grant the moderation permission to regular players.

### Resulting access

| Feature | Regular players | Administrators |
| --- | --- | --- |
| Own native editor — `/tattoo` or `/tsil native` | Yes | Yes |
| Native session status — `/tsil native status` | Yes | Yes |
| Custom image importing and Creative Studio — `/tsil gui` | No | Yes |
| Personal Tattoo Library — `/tsil library` | No | Yes |
| Moderation dashboard — `/tsil admin gui` | No | Yes |
| Remote visual editing, custom imports, backups and library moderation | No | Yes |
| Remote native editing — `/tsil admin native <player>` | No | Yes, within 2.5 m |
| Global performance and cache diagnostics — `/tsil perf` | No | Yes |

Players must be eligible to enter a native tattoo session; they finish or discard their work in Rust's own interface. The plugin does not grant Rust administrator status. Import bans and conflicting sessions still apply. This permission setup governs TattooSignArtist features, not tattoo sessions independently opened by Rust or other plugins.

To additionally allow regular players to save and restore their native tattoos, grant `tattoosignartist.library.use` separately. Leave it revoked for a strictly native-editor-only player setup.

![Rust's native tattoo editor](docs/images/native-editor.webp)

*The native Rust editor opened through the plugin; separate from the Creative Studio.*

See [Permissions](PERMISSIONS.md) and [Commands](COMMANDS.md) for more details.

## Essential commands

| Command | Action |
| --- | --- |
| `/tsil gui` | Creative Studio |
| `/tsil library` | Personal Tattoo Library |
| `/tsil help` | Personal command help |
| `/tattoo`, `/tsil native` | Open your own native Rust tattoo editor (when enabled and permitted) |
| `/tsil appearance` | Personal appearance diagnostics |
| `/tsil admin gui` | Moderation dashboard |
| `/tsil admin help` | Moderator command help |
| `/tsil perf` | Performance diagnostics (personal access and admin permission required) |

See the [full command reference](COMMANDS.md) for arguments, RCON syntax and access requirements.

## Interface gallery

The screenshots below are historical in-game captures from earlier releases. They illustrate the workflows, not the exact v0.10.11 interface. The native editor screenshots show Rust's separate UI.

| Creative Studio | Admin Studio |
| --- | --- |
| ![Earlier Creative Studio](docs/images/creative-studio.webp) | ![Earlier Admin Studio](docs/images/admin-studio.webp) |
| **Tattoo Library** | **Saved design inspection** |
| ![Earlier library](docs/images/tattoo-library.webp) | ![Earlier design preview](docs/images/library-design-preview.webp) |
| **Moderation** | **Library moderation** |
| ![Earlier moderation dashboard](docs/images/moderation-dashboard.webp) | ![Earlier library moderation](docs/images/library-moderation.webp) |
| **Native editor** | **Admin native editor** |
| ![Native editor](docs/images/native-editor.webp) | ![Admin native editor](docs/images/admin-native-editor.webp) |

## Security and limitations

- Grant moderation only to trusted staff. Import bans cover personal plugin imports, plugin-launched native sessions and personal library access, not independent Rust sessions or other plugins.
- Public HTTPS image imports are bounded, with best-effort address checks. Enforce separate server network egress policies.
- Censorship is a preview overlay, not an image filter or moderation guarantee. Native projection and drag placement remain experimental; the model is representative.
- Applied-layer editing is session-local; tattoo textures flatten on Apply. Preserve older projection maps if existing drafts reference them.
- Recovery checkpoints and manual restore are available; automatic radiation-specific recovery is not implemented. Respawn recovery is optional.
- The demand-driven scheduler and bounded caches are retained. Older measurements are historical, not v0.10.11 concurrency guarantees. See [Performance](PERFORMANCE.md).
- Full HD is the primary layout target; other resolutions and Windows/Linux deployments should be tested. No independent cross-platform or full regression certification is claimed.
- Keep server data private. No open-source license has been selected; confirm rights before redistributing Rust-derived assets.

## Documentation

| Guide | Contents |
| --- | --- |
| [Installation](INSTALLATION.md) | Fresh setup, upgrades, assets and troubleshooting |
| [Commands](COMMANDS.md) | Player, moderator, F1 and RCON reference |
| [Permissions](PERMISSIONS.md) | Independent access controls and server setups |
| [Configuration](CONFIGURATION.md) | Settings, limits and data layout |
| [Performance](PERFORMANCE.md) | Current diagnostics and historical benchmarks |
| [Release notes](RELEASE-0.10.11.md) | v0.10.11 changes |
| [Changelog](CHANGELOG.md) | Version history |

## Charity dedication

TattooSignArtist was created in honour of the [Isles of Dominion](https://islesofdominion.com/) × [Jingle Jam](https://www.jinglejam.co.uk/) Rust charity event in support of [Campaign Against Living Miserably (CALM)](https://www.thecalmzone.net/).

I believe in the important work CALM does to prevent suicide and provide mental health support. As a developer, creating this plugin is my way of giving back to the Rust community and contributing to a cause that matters beyond the game.

Thank you to the organisers, creators, players and everyone who supports the cause.

**— Snus**

---

**Made by Snus** · Rust / Oxide · C#
