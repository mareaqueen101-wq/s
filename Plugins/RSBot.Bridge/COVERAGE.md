# Bridge feature coverage

Status values describe bridge exposure and CI evidence. `Implemented and CI-tested` means the named bridge surface has an automated Windows named-pipe test using fake runtime/event collaborators; it does **not** mean it was tested in a running game. `Partial` means only the stated subset is exposed. No saved credentials or live game account is used by CI.

**Authoritative stage numbering:** follow `PLAN.md`. The previous labels for Stages 3–5 referred to different feature groups and are retained as prior work only; they do not satisfy or complete the authoritative Stages 3–6.

| Whole-bot feature area | Status | Bridge surface / current scope |
|---|---|---|
| Start/stop active botbase | Implemented and CI-tested | `startBot`, `stopBot`; exercised through the real named pipe with fake game/UI runtime. `selectBotbase` provides guarded Main-window selection (authoritative Stage 3). |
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
| Profiles | Partial — authoritative Stage 3 in progress | `getProfileStatus`, `createProfile`, `deleteProfile`, `selectProfile`, and `setProfileDialogPreference`. Selection applies General/Global/Player config and `OnLoadCharacter` as the window does; profiles with a different client path require the UI's restart confirmation and are rejected by the bridge. |
| Botbase selection | Partial — authoritative Stage 3 in progress | `getBotbaseStatus` and `selectBotbase`; selection is refused while bot ticks are running and dispatched through Main's existing `SelectBotbase` path. |
| General settings | Partial — authoritative Stage 3 in progress | `getGeneralSettings` redacts sensitive data. `setGeneralSetting` allowlists selected General-plugin and log toggles/delays, queue threshold, bind IP, client type, automated-login enable, language, theme mode, sidebar/Python/overlay visibility, AutoTheme, AutoUpdate, and exit-dialog preference; the old-window language/theme and General controls are refreshed through UI events. Other old-window features are listed with reasons below. |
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

## Authoritative Stage 3 old-window inventory (in progress; not complete)

Each row names an existing user-facing feature discovered in the old window. “Pending” means the work remains in Stage 3 scope; it is not being silently dropped. Settings passwords, saved account secrets, and CAPTCHA text are not returned by `getGeneralSettings`.

| Old-window feature | Bridge command/event or reason |
|---|---|
| Profile dialog: list/current profile | `getProfileStatus` (implemented, CI tested). |
| Profile dialog: create/delete profiles | `createProfile` creates an unselected profile with ProfileManager's name validation; `deleteProfile` refuses Default/active profiles and removes only the profile-list entry, retaining user data. |
| Startup profile dialog preference | `getProfileStatus` and `setProfileDialogPreference` use `ProfileManager.ShowProfileDialog`; the setter accepts only true/false. |
| Main profile selection and reload of GeneralConfig/GlobalConfig/PlayerConfig | `selectProfile` uses ProfileManager selection, reloads configs, fires `OnProfileChanged` and reloads player config plus `OnLoadCharacter`. It refuses a different client path because that needs the existing UI's explicit restart confirmation. |
| Botbase menu: list and currently selected botbase | `getBotbaseStatus` (CI-tested with the named-pipe fake runtime). |
| Botbase menu: select botbase | `selectBotbase` dispatches to Main's existing `SelectBotbase` path, preserving tab, botbase, and `OnLoadCharacter` behavior; refuses while bot is running. |
| General plugin: start-bot-on-login, return-scroll, stay-connected, tray-minimize, hide-client-on-start, automatic character selection and first/highest-level modes | `getGeneralSettings` reads these and `setGeneralSetting` applies the fixed keys under `bot.*`, persists through `GlobalConfig.Save`, then refreshes the General tab. |
| General plugin: login-delay and wait-after-disconnect toggles/values | `getGeneralSettings` plus `setGeneralSetting` keys `bot.enableLoginDelay`, `bot.loginDelay` (1–60 seconds), `bot.enableWaitAfterDisconnect`, and `bot.waitAfterDisconnect` (1–10 minutes); numeric limits match the old controls. |
| Log plugin: enable/disable file logging | `getGeneralSettings` reads `bot.enableLog`; `setGeneralSetting bot.enableLog` validates a boolean, saves global configuration, and refreshes the Log tab toggle. |
| General plugin: pending-window auto-hide, queue logging, queue notification, queue threshold | `getGeneralSettings` plus `setGeneralSetting` keys `bot.autoHidePendingWindow`, `bot.enableQueueLogs`, `bot.enableQueueNotification`, and `bot.queueLeft` (0–9999), persisted and reflected into the existing General tab. |
| General plugin: client type | `getGeneralSettings` returns the enum name; `setGeneralSetting bot.clientType` accepts only a defined enum and refuses while a character is loaded, then updates `Game.ClientType`, persists, and refreshes the General view as the old window does. |
| General plugin: automated-login enable and saved-account selection | `getGeneralSettings` returns only the enabled boolean and `setGeneralSetting bot.enableAutomatedLogin` toggles it. Saved-account selection remains unavailable because it exposes account identifiers and is tied to locally stored credentials; no account data is serialized by the bridge. |
| General plugin: saved-account and selected-character dropdowns | Saved-account selection is not exposed because account names and selected-character state are tied to locally stored credentials; `startLogin` and `selectCharacter` remain fixed, guarded session commands and do not accept credentials. |
| General plugin: static CAPTCHA toggle/text | Not exposed; CAPTCHA material is intentionally local and must never appear in snapshots, bridge requests, or logs. |
| General plugin: browse/change game-client executable path | Not exposed; the old flow uses a file chooser, client-path validation, confirmation, and optional process restart. A bridge path mutation could restart the bot unexpectedly; profile selection also refuses path changes and directs the user to this reviewed UI flow. |
| General plugin: notification-sound settings | Not exposed; these are per-character sound paths, toggles, and a regex edited in a separate dialog and persisted through PlayerConfig. The bridge does not transport local paths or arbitrary regex configuration. |
| General plugin: pending-window show/hide | Not exposed as a separate command; the control is conditional on a live auto-login pending state and manipulates a transient dialog. Existing `hideWindow`/`showWindow` target only the main window. |
| General plugin: go-clientless / hide-or-show client buttons | The fixed Stage 2 `switchToClientless`, `showClient`, and `hideClient` commands cover these actions with session guards; see the Stage 2 coverage record and final Windows checklist. |
| Main UI: automatic/light/dark/custom theme | `general.autoTheme` and `application.themeMode` (`auto`, `light`, `dark`) use the existing Main theme handlers; custom palette selection and color arrays are not exposed because they require a UI color-selection workflow. |
| Main UI: sidebar visibility and Python-tab visibility | `getGeneralSettings` reads them; `setGeneralSetting` supports `application.showSidebar` and `application.showPythonPlugins`, updating the existing menu/control layout and saving global configuration. |
| Main UI: summary-overlay enabled setting and proxy/overlay dialog | `getGeneralSettings` reads `overlayEnabled`; `setGeneralSetting application.overlayEnabled` saves and calls `ApplySummaryOverlayConfig`. Overlay opacity, corner, offsets, click-through, hide-when-unfocused, and Vitals/Location/Economy/Party/Protection switches remain unavailable because they are coupled controls saved together in ConfigDialog. Proxy activation, host, port, protocol, username, and password remain unavailable as a coupled connection-route change; the username/password are intentionally withheld, and activating or editing a proxy could redirect future client traffic. Configure these in the existing dialog. |
| Main UI: language selection | `general.language` is allowlisted against installed languages and dispatches through Main's existing `LanguageDropdown_Click`, translating the main form, plugin views, and botbase views; stored through `GeneralConfig` and `GlobalConfig`. |
| Main UI: division/gateway and IP bind settings | Division/gateway indexes are read-only pending validation against loaded server-reference lists; `bot.bindIp` is settable only after `IPAddress.TryParse` validation and saved through `GlobalConfig.Save`. |
| Exit prompt preference and auto-update preference | `general.showExitDialog` and `general.autoUpdate` are readable and settable with atomic `GeneralConfig.TryUpdate`; exit choice affects the next close and auto-update behavior remains applied by the existing update flow. |
| GeneralConfig internals such as LastUpdateCheck | Not exposed for mutation; this is internal updater state rather than an interactive old-window setting. |

## Prior bridge foundation CI test coverage (does not define authoritative Stages 3–6)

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

The bridge does not expose CAPTCHA data, cookies, saved account credentials, full logs/history, unallowlisted profile/settings mutations, or generic command execution. Those omissions are intentional safety boundaries; the Stage 3 allowlist and any remaining gaps are itemized below. Stage 2 acceptance should not be described as complete until the implementable Windows checks above are recorded. The same-user CI runner also cannot establish cross-user pipe denial, and no live game/account/server is used in CI.

## Prior session-control test-client work (previously labeled Stage 3)

Stage 3 makes the already-fixed Stage 2 commands invokable from the standalone test client: `startClient`, `showClient`, `hideClient`, `startClientless`, `switchToClientless`, `disconnect`, and `startLogin`. `pending-prompt` exposes only prompt ID, kind, and expiry to support the separate interactive email-code response flow. No bridge protocol, game-window implementation, or old-window behavior was changed. CI compiles the client and exercises server routes with fakes; actual client/session actions remain for the one final live Windows pass described in `TESTING.md`.

## Prior read-only snapshots (previously labeled Stage 4)

The fixed `getInventory`, `getPartyStatus`, and `getQuestStatus` commands return explicit whitelisted snapshots. Inventory reports item identifiers and counts but offers no use/move/sell/drop operation; party and quest commands do not invite/leave/abandon. The pipe suite verifies responses and data correlation with fake snapshots. Real game values are deferred to the one final local Windows pass. `Items` search/configuration, quest mutation, and party controls remain outside this stage.

## Prior pause/resume controls (previously labeled Stage 5)

The fixed `pauseBot` and `resumeBot` commands preserve the existing agent/bot/character guards, call the core bot's pause/resume methods, and return idempotent success when the bot is already in the requested state. The pipe suite checks transitions and repeated requests. Commands are available through the standalone test client. This stage does not alter main-window or tray behavior.
