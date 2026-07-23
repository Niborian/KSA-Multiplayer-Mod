# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.4.3] - 2026-07-23

### Changed
- Nearby vessel interpolation now measures real elapsed time instead of
  assuming a fixed 50 FPS client update rate
- Nearby position updates run at a sustainable 15 Hz and coalesce to the newest
  available snapshot with a four-packet queue limit
- Company time synchronization is now an explicit action instead of periodically
  jumping the local simulation clock

### Fixed
- Remote vessels no longer replay several seconds of stale movement when the
  rendering loop cannot drain incoming position packets as quickly as they arrive
- Removed the recurring company time correction that caused visible world jumps
  approximately every ten seconds

## [0.4.2] - 2026-07-23

### Added
- Compressed KSA part-tree transfer for exact remote-vessel reconstruction
- Design payload compatibility tests across the client and server schemas

### Fixed
- Remote craft now render even when their locally created template ID does not
  exist in another player's `ModLibrary`
- Failed remote-vessel creation is retried at a bounded interval instead of
  every frame, preventing excessive logging and avoidable client load
- The local proxy fallback is cached before the empty-session overlay hides
  pre-existing vessels

## [0.4.1] - 2026-07-23

### Added
- A reversible empty multiplayer overlay that hides pre-existing local vessels
  for the session and restores them on disconnect without changing save data
- A source-generated player roster protocol shared by the client and server

### Fixed
- Removed the subspace render gate that left remote vessels visible on the map
  but invisible in the 3D scene
- Moved client diagnostics from the protected game directory to
  `%LOCALAPPDATA%\KSA-Multiplayer\logs`
- Avoided repeated native player-list serialization that could crash the
  dedicated server under Wine

## [0.4.0] - 2026-07-23

### Added
- An empty authoritative shared universe with late-join design/state replay
- Persistent solo and shared companies
- Reliable vessel lifecycle synchronization and sequenced live state updates

## [0.3.7] - 2026-07-23

### Added
- A **Clone ship** action that detaches a synced remote craft as a controllable
  local copy without taking control away from its original owner

### Fixed
- Removed the sender-side chat echo that duplicated the authority-confirmed
  message
- Updated explicit time synchronization for KSA 2026.7's `SimStep` clock
- Propagated teleport targets to the current local simulation time and reports
  unsupported cross-body teleports instead of failing silently

## [0.3.6] - 2026-07-23

### Added
- DPAPI-encrypted persistent browser login with rotating refresh tokens
- A control to forget the saved login and switch accounts

### Fixed
- Stopped heartbeat packets from repeatedly rewriting the KSA universe time
- Corrected server-manager player tracking after browser authentication
- Corrected the dedicated-server log volume used by the live deployment
- Rewrites temporary join-history names after authentication and prevents stale
  dashboard API responses

## [0.3.5] - 2026-07-23

### Fixed
- Accept the verified OIDC username in place of the temporary authenticating
  player name
- Extended the pending browser-approval window to match Authelia device login
- Automatically minimize KSA for browser approval and restore it afterward
- Added LLDAP group and username mappings for server-manager Administrator
  permissions

## [0.3.4] - 2026-07-23

### Fixed
- Replaced the StarMap-incompatible loopback callback listener with Authelia's
  callback-free OAuth device authorization flow

## [0.3.3] - 2026-07-23

### Fixed
- Replaced the StarMap-incompatible `TcpListener` constructor with a raw
  loopback socket for the browser OIDC callback

## [0.3.2] - 2026-07-23

### Fixed
- Made the dedicated join response's ignored universe payload valid for KSA's
  Brotli deserializer, allowing browser authentication to start

## [0.3.1] - 2026-07-23

### Fixed
- Removed the redundant floating Multiplayer launcher
- Prevented null player entries from crashing the client UI during join
- Avoided KSA's dynamic universe XML serializer in the dedicated Wine server
- Added join-stage diagnostics around browser-auth configuration delivery

## [0.3.0] - 2026-07-23

### Added
- Server-advertised OIDC browser authentication with PKCE
- Authenticated web server manager
- Multiplayer menu beside HUD and persistent window launcher
- Automated local installation and remote deployment helpers

### Changed
- Ported the client and server to KSA v2026.7.8
- Updated project maintainer to Niborian while preserving original-author credit
- Unified client, package, and server version metadata

## [0.2.1] - 2025-12-17

### Changed
- Updated for KSA v3103 API changes (KeyHash, KittenEva constructor)
- Server now uses RunServer.cmd launcher to use system .NET 10 runtime
- Removed standalone server exe, now DLL-based with dotnet launcher
- Converted to StarMap attribute-based mod loader (StarMap.API)
- Renamed DLL from KSA.Mods.Multiplayer.dll to Multiplayer.dll for StarMap compatibility

## [0.2.0] - 2025-12-14

### Added
- **Dedicated server architecture** - Server runs independently, no player hosts (requires KSA installation for game DLLs)
- Server console with admin commands (kick, ban, unban, say, status, list)
- Password protection with 5-second timeout enforcement
- MOTD (Message of the Day) support
- Server-authoritative time synchronization on join
- StarMap mod loader compatibility
- Connection error display in client UI (e.g., "Wrong password!")

### Changed
- Upgraded from KSA v3014 to v3057
- Time warp now works correctly - server only syncs forward, never pulls back
- Client connects to dedicated server instead of peer hosting

### Fixed
- Time warp pulling players back to real time
- Clock drift between players on initial join

### Technical
- Server heartbeat broadcasts authoritative time every 3 seconds
- Forward-only time sync prevents time warp interference
- Binary password authentication message with SHA-256 ready

## [0.1.0] - 2025-12-07

### Added
- Initial release
- Real-time vehicle position synchronization between players
- Event-based state synchronization (engine, throttle, RCS)
- In-game chat system
- Player nametags above vehicles
- Time synchronization between host and clients
- System configuration validation (prevents mismatched solar systems)
- KittenEva (EVA astronaut) synchronization support
- Situation-aware coordinate handling (CCI for orbital, CCF for surface)
- Multiplayer UI window with connection controls, player list, and debug info
- Teleport-to-player cheat for testing
- Comprehensive logging system for debugging

### Technical
- Harmony patches for network message handling
- MemoryPack binary serialization for efficient networking
- "Immortal vessel" pattern - remote vehicles excluded from physics simulation
- Support for vehicle switching synchronization
