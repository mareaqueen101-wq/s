# Bridge feature coverage

Status values describe bridge exposure and CI evidence. `Implemented and CI-tested` means the named bridge surface has an automated Windows named-pipe test using fake runtime/event collaborators; it does **not** mean it was tested in a running game. `Partial` means only the stated subset is exposed. No saved credentials or live game account is used by CI.

| Whole-bot feature area | Status | Bridge surface / current scope |
|---|---|---|
| Start/stop active botbase | Implemented and CI-tested | `startBot`, `stopBot`; exercised through the real named pipe with fake game/UI runtime. Botbase selection remains profile/UI-controlled. |
| Runtime status and bot state | Implemented and CI-tested | `getStatus` and `status` snapshots/events, including bot running/paused state and selected botbase name. |
| Character identity and HP/MP | Implemented and CI-tested | `characterStats` snapshot/event with character name and health/mana values. |
| Incremental log event stream | Partial | `log` event forwards new log entries; full logs/history/filtering remain unavailable. |
| Application window show/hide | Partial | Fixed `showWindow` / `hideWindow` commands and fake-UI pipe tests are in place; real Main-form show/hide and tray behavior need a local Windows desktop check. |
| Start hidden in tray | Partial | Graphical `--start-hidden` hides the initialized main window after first show; startup splash remains visible and full app startup is not driven by CI. |
| Safe application shutdown | Partial | Fixed `shutdown` request acknowledges before dispatching to `Main.RequestIpcShutdown()`; fake-runtime pipe test verifies acknowledgement/idempotence, but CI does not run the exiting desktop app. |
| Pipe disconnect/reconnect | Implemented and CI-tested | Integration test disconnects during updates, reconnects, and successfully calls `getStatus`. |
| Full logs/history | Not implemented | No query/replay/filter command. |
| Pause/resume control | Implemented and CI-tested | Fixed `pauseBot` / `resumeBot` commands use the running-bot guards, update state events, and are idempotent when already in the requested state. |
| Client launch, client visibility, clientless mode, disconnect, login, character selection, prompts | Partial | Fixed commands cover client start/show/hide, clientless start/switch, disconnect, saved-account login, and allowlisted character selection. Credential-free session snapshots, character-list events, and one-shot email-code prompt metadata/responses are wired. The test client exposes each fixed session command, offers interactive character selection and hidden-input prompt responses, and has a redacted `pending-prompt` scenario to obtain an active prompt ID. CI covers routing and broker semantics with fake collaborators, not actual General/client/auth/UI behavior. CAPTCHA stays local because safe challenge-image extraction has not been established. See the Stage 2 acceptance gaps below for exact remaining verification and implementability. |
| Profiles, botbase selection, General settings | Not implemented | No profile/configuration query or mutation command. |
| Training botbase features/configuration | Not implemented | No Training-specific controls or configuration surface. |
| Skills | Not implemented | No skill query/configuration/action surface. |
| Protection | Not implemented | No protection settings or controls. |
| Inventory | Partial | `getInventory` returns a read-only snapshot of gold, slot counts, and item slot/ID/amount/plus/durability. Item use/move/sell/drop are not exposed. |
| Items | Not implemented | No item search/query or actions. |
| Party | Partial | `getPartyStatus` returns membership and member summaries. Invite/leave/kick/party settings controls are not exposed. |
| Quests | Partial | `getQuestStatus` returns active/completed IDs and objective metadata. Accept/abandon/advance controls are not exposed. |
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

## Stages 0–5 CI test coverage

`tests/RSBot.Bridge.Tests` uses the real `BridgeServer`, current-user-only named pipe, protected temporary manifest, protocol parser/serializer, bounded line reader, and production `EventManagerBridgeEventSource`. Fake runtime/UI collaborators and a fake typed General controller isolate game state and side effects. Coverage includes authenticated status snapshots, status/stats/log/session/character/prompt events, start/stop and window-control success/repeats, wrong-state and injected failures, shutdown acknowledgement/idempotence, fixed session-command routing/validation, character allowlisting, one-shot prompt correlation, invalid-attempt limits and secret non-echo, missing-General errors, malformed/unsupported command fields, protocol/type errors, unknown commands, wrong-token rejection, oversized frames, and disconnect/reconnect.

Stage 1 adds `--start-hidden` and Main-form event handlers for show/hide/safe shutdown. The existing form startup/shutdown side effects are not exercised by the pipe suite: `--start-hidden`, actual tray/window behavior, and process exit need a local Windows desktop check. The same-user runner does not prove cross-user denial; no live game, client, account, or server is involved.

## Stage 2: why status remains Partial

The credential-free command/API surface, broker, fake-collaborator pipe tests, and local test-client entry points are implemented. Stage 2 remains `Partial` until the following real Windows checks are run; these are verification gaps, not missing unauthenticated or general-purpose bridge APIs.

| Remaining Stage 2 item | Why it remains Partial | Can it be implemented / completed? |
|---|---|---|
| General-to-client session operations: launch/visibility, clientless transitions, disconnect, saved-account login, and character selection | The Windows Actions suite deliberately uses fake General/client/UI collaborators; it cannot validate real process launch, window state, packet/session transitions, or game-server response. | **Yes, with local Windows integration/manual verification.** Add targeted test seams or run the test client against a disposable local test session. Live account/server verification cannot be claimed from current CI and should avoid credentials in CI. |
| Email-code prompt against the real login/auth dialog | CI verifies redacted prompt metadata, request correlation, expiry/one-shot/attempt bounds, and non-echo with a fake caller; actual dialog arbitration, cancellation, and timeout behavior during login have not been exercised on the Windows desktop. | **Yes, with local Windows verification and, where practical, deterministic UI/auth test seams.** The response channel is intentionally email-code-only and codes remain non-echoed/non-persisted by the test client/broker. |
| CAPTCHA challenge handling over the bridge | Safe extraction and transport of the challenge image were not established. The existing CAPTCHA challenge therefore remains in its local dialog; no image or cookies are sent over the bridge. | **No, not within the accepted Stage 2 boundary.** Keep local unless a separate security/design review establishes safe image extraction, disclosure, retention, and transport. |
| Full desktop startup/tray/shutdown behavior relevant to client controls | Main-form lifecycle code is not driven by the headless pipe integration tests; startup splash, tray integration, actual hide/show, and process exit require a graphical Windows process. | **Yes, as a separate Windows desktop validation step.** CI can be extended only if a safe, stable desktop test harness is available. |

The bridge does not expose CAPTCHA data, cookies, saved account credentials, full logs/history, profile/settings mutation, or generic command execution. These are outside Stage 2 scope; their absence is not a CI failure. Stage 2 acceptance should not be described as complete until the implementable Windows checks above are recorded. The same-user CI runner also cannot establish cross-user pipe denial, and no live game/account/server is used in CI.

## Stage 3: local session-control test-client coverage

Stage 3 makes the already-fixed Stage 2 commands invokable from the standalone test client: `startClient`, `showClient`, `hideClient`, `startClientless`, `switchToClientless`, `disconnect`, and `startLogin`. `pending-prompt` exposes only prompt ID, kind, and expiry to support the separate interactive email-code response flow. No bridge protocol, game-window implementation, or old-window behavior was changed. CI compiles the client and exercises server routes with fakes; actual client/session actions remain for the one final live Windows pass described in `TESTING.md`.

## Stage 4: read-only inventory, party, and quest snapshots

The fixed `getInventory`, `getPartyStatus`, and `getQuestStatus` commands return explicit whitelisted snapshots. Inventory reports item identifiers and counts but offers no use/move/sell/drop operation; party and quest commands do not invite/leave/abandon. The pipe suite verifies responses and data correlation with fake snapshots. Real game values are deferred to the one final local Windows pass. `Items` search/configuration, quest mutation, and party controls remain outside this stage.

## Stage 5: reversible bot pause/resume controls

The fixed `pauseBot` and `resumeBot` commands preserve the existing agent/bot/character guards, call the core bot's pause/resume methods, and return idempotent success when the bot is already in the requested state. The pipe suite checks transitions and repeated requests. Commands are available through the standalone test client. This stage does not alter main-window or tray behavior.
