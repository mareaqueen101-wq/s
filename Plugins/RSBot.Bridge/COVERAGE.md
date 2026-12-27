# Bridge feature coverage

Status values describe bridge exposure and CI evidence. `Implemented and CI-tested` means the named bridge surface has an automated Windows named-pipe test using fake runtime/event collaborators; it does **not** mean it was tested in a running game. `Partial` means only the stated subset is exposed. No saved credentials or live game account is used by CI.

| Whole-bot feature area | Status | Bridge surface / current scope |
|---|---|---|
| Start/stop active botbase | Implemented and CI-tested | `startBot`, `stopBot`; exercised through the real named pipe with fake game/UI runtime. Botbase selection remains profile/UI-controlled. |
| Runtime status and bot state | Implemented and CI-tested | `getStatus` and `status` snapshots/events, including bot running/paused state and selected botbase name. |
| Character identity and HP/MP | Implemented and CI-tested | `characterStats` snapshot/event with character name and health/mana values. |
| Incremental log event stream | Partial | `log` event forwards new log entries; full logs/history/filtering remain unavailable. |
| Application window show/hide | Partial | Fixed `showWindow` / `hideWindow` commands and fake-UI pipe tests are in place; real Main-form show/hide and tray interactions remain a manual Windows check. |
| Start hidden in tray | Partial | Graphical `--start-hidden` option hides the initialized main window after first show; startup splash remains visible and full app startup is not driven by CI. |
| Safe application shutdown | Partial | Fixed `shutdown` request acknowledges before dispatching to `Main.RequestIpcShutdown()`; fake-runtime pipe test verifies acknowledgement/idempotence, but CI does not run the exiting desktop app. |
| Pipe disconnect/reconnect | Implemented and CI-tested | Integration test disconnects during updates, reconnects, and successfully calls `getStatus`. |
| Full logs/history | Not implemented | No query/replay/filter command. |
| Pause/resume control | Not implemented | Paused state is observable; no `pauseBot` or `resumeBot` command. |
| Client launch, client visibility, clientless mode, disconnect, login, character selection, prompts | Partial | Fixed commands cover client start/show/hide, clientless start/switch, disconnect, saved-account login, and allowlisted character selection. Safe session snapshots, character-list events, and one-shot email-code prompt metadata/responses are wired. Named-pipe tests use a fake runtime; real General/client/auth/UI execution is not CI-tested. CAPTCHA remains local because safe challenge-image extraction was not established. |
| Profiles, botbase selection, General settings | Not implemented | No profile/configuration query or mutation command. |
| Training botbase features/configuration | Not implemented | No Training-specific controls or configuration surface. |
| Skills | Not implemented | No skill query/configuration/action surface. |
| Protection | Not implemented | No protection settings or controls. |
| Inventory | Not implemented | No inventory query or actions. |
| Items | Not implemented | No item search/query or actions. |
| Party | Not implemented | No party query or actions. |
| Quests | Not implemented | No quest query or actions. |
| Chat | Not implemented | No chat send/receive surface. |
| Map | Not implemented | No map/entity/navigation surface. |
| Lure botbase | Not implemented | No Lure-specific controls or configuration. |
| Trade botbase | Not implemented | No Trade-specific controls or configuration. |
| Alchemy botbase | Not implemented | No Alchemy-specific controls or configuration. |
| Multi-character management | Not implemented | No multi-character management or coordination surface. |
| Statistics | Not implemented | No statistics/calculator query. |
| Command Center | Not implemented | Its `help`, `area`, `here`, `buff`, and `show` commands are not exposed by the bridge. |
| Server Information | Not implemented | No server-information query. |
| Python plugins/automation | Not implemented | No Python plugin management or automation surface. |

## Stages 0–2 CI test coverage

`tests/RSBot.Bridge.Tests` uses the real `BridgeServer`, current-user-only named pipe, protected temporary manifest, protocol parser/serializer, bounded line reader, and production `EventManagerBridgeEventSource`. Fake runtime/UI collaborators and a fake typed General controller isolate game state and side effects. Coverage includes authenticated status snapshots, status/stats/log/session/character/prompt events, start/stop and window-control success/repeats, wrong-state and injected failures, shutdown acknowledgement/idempotence, fixed session-command routing/validation, character allowlisting, one-shot prompt correlation, invalid-attempt limits and secret non-echo, missing-General errors, malformed/unsupported command fields, protocol/type errors, unknown commands, wrong-token rejection, oversized frames, and disconnect/reconnect.

Stage 1 adds `--start-hidden` and Main-form event handlers for show/hide/safe shutdown. The existing form startup/shutdown side effects are not exercised by the pipe suite: `--start-hidden`, actual tray/window behavior, and process exit need a local Windows desktop check. The same-user runner does not prove cross-user denial; no live game, client, account, or server is involved.

Stage 2 scope is intentionally limited to typed, credential-free session operations and email confirmation codes. Client startup is acknowledged as accepted before the existing auth/launch flow completes. CAPTCHA challenge content, cookies, saved account credentials, and generic command execution are not exposed. Local Windows verification is still required for process launch/visibility, clientless and disconnect transitions, login/character selection, dialog arbitration, timeout, and cancellation.
