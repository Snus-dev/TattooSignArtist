# Permissions — v0.10.11

[Home](README.md) · [Installation](INSTALLATION.md) · [Commands](COMMANDS.md) · [Permissions](PERMISSIONS.md) · [Configuration](CONFIGURATION.md) · [Performance](PERFORMANCE.md)

| Permission | Access |
| --- | --- |
| `tattoosignartist.use` | Personal imports, Creative Studio and personal diagnostics |
| `tattoosignartist.native.use` | Own plugin-launched native editor, when enabled |
| `tattoosignartist.library.use` | Own library, versions, previews and recovery, when enabled |
| `tattoosignartist.admin` | Remote editing, moderation, other players' libraries and shared diagnostics |

Permissions are independent. Rust admins receive a personal custom-import exemption only when `RequirePermissionForAdmins` is false (default). Native and library access require explicit permissions, even for Rust admins. In-game moderation requires the admin permission; server console/RCON moderation is supported. Global performance/cache operations and shared region changes require personal access **and** admin permission.

## Server-owner setup

Grant only desired player features:

```text
oxide.grant group default tattoosignartist.use
oxide.grant group default tattoosignartist.library.use
oxide.grant group admin tattoosignartist.admin
```

To offer native editing, set `EnableNative3D` to true in the config, reload, then:

```text
oxide.grant group default tattoosignartist.native.use
```

Never grant `tattoosignartist.admin` to the default group.

## Native-only setup

```text
oxide.revoke group default tattoosignartist.use
oxide.grant group default tattoosignartist.native.use
oxide.grant group admin tattoosignartist.admin
```

Remove individual or inherited custom-import grants as necessary. Set `RequirePermissionForAdmins` to true if Rust admins should also require a use grant. Grant library access independently if desired. Native access is disabled by default in configuration.

## Individual grants

```text
oxide.grant user <SteamID64> tattoosignartist.use
oxide.grant user <SteamID64> tattoosignartist.native.use
oxide.grant user <SteamID64> tattoosignartist.library.use
oxide.grant user <SteamID64> tattoosignartist.admin
oxide.revoke user <SteamID64> tattoosignartist.admin
oxide.show user <SteamID64>
```

## Restrictions

Import bans affect personal imports, personal plugin-launched native sessions and personal library access. Library quarantine additionally restricts access to retained personal saves. Remote locks and active native sessions restrict conflicting operations. No permissions are automatically granted by upgrades.

Moderator inspection is read-only unless a management action is taken. Releasing quarantine approves all retained records; purge deletes them. Rust's own independently opened native sessions and other plugins are outside these gates. Forced native session closure may commit pending edits rather than discard them.

See [Commands](COMMANDS.md) for the exact command-level access requirements.
