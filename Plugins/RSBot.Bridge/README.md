# RSBot.Bridge

`RSBot.Bridge` exposes the current OasisBot process over one authenticated Windows named pipe. It is a local transport only; it opens no TCP/UDP listener and does not depend on the Multi-Character IPC command handler.

## Discovery and security

At startup, the plugin creates a unique pipe name for this process and a random 256-bit session token. It writes a manifest containing the pipe name, token, process ID, process start timestamp, and protocol version under:

```text
%LOCALAPPDATA%\OasisBot\bridge\bridge-<pid>-<nonce>.json
```

The bridge directory and manifest DACL are protected to grant access only to the current Windows user. The pipe uses `PipeOptions.CurrentUserOnly`. Old manifests are removed during startup when their process is gone or the PID has been reused. The active manifest is deleted during orderly process exit. The token is never emitted in OasisBot logs or in protocol errors.

Treat the manifest as a credential. The sample client reads it locally and never prints its token.

## Protocol v1

Messages are UTF-8 JSON objects terminated by LF (CRLF is accepted). Every message carries an integer `version` field. Each input line is limited to 65,536 bytes. The first message on every connection must authenticate:

```json
{"version":1,"type":"authenticate","token":"<read from the protected manifest>"}
```

The server replies with `type: "authenticated"` and `success: true`, or a generic authentication error and closes the connection. After authentication, commands use:

```json
{"version":1,"type":"command","requestId":"client-generated-id","command":"getStatus"}
```

Only these case-sensitive commands are accepted:

- `getStatus` — returns process ID, whether a character is loaded, character name (empty before login), bot running/paused state, and botbase name.
- `getInventory` — returns a read-only snapshot of current character name, gold, inventory slot counts, and item ID/slot/amount/plus/durability values; it cannot use, move, sell, or drop items.
- `getShoppingSettings` — reads persisted shopping toggles, bounded sell/store filters, and saved purchase code/quantity rows grouped by the five old-window categories. At most 128 rows per group are returned; malformed saved rows are redacted. This does not buy, sell, or store items.
- `setShoppingListEntry` with `setting` as `add|set|remove:<potion|stable|protector|weapon|accessory>` and `value` as `PACKAGE_CODE|quantity` (`remove` takes only `PACKAGE_CODE`) — updates a validated saved purchase row, saves the profile, and refreshes the existing Items view. Requires a loaded character, stopped bot/shop manager, and loaded reference/shop data. It only changes purchase configuration; it never performs a purchase.
- `setShoppingSetting` with `setting` as `enabled`, `repairGear`, `sellPetItems`, or `storePetItems` and boolean `value` — persists and applies the old-window shopping toggles with rollback if save fails. Requires a loaded character and stopped bot/shop manager; no item is bought, sold, or stored.
- `setPartySetting` changes only `expAutoShare`, `itemAutoShare`, and `allowInvitations` with boolean values while a character is loaded and the bot is stopped. These saved old-window preferences refresh the Party controls/runtime configuration; no invite, join, leave, or membership packet is issued by this setting command.
- `setLureSetting` accepts `walkRandomly`, `stayAtCenter`, `stayAtCenterForN`, `useSpeedDrug`, `useHowlingShout`, `useNormalAttack`, `noHowlingAtCenter`, `useAttackingSkills`, and fixed party/monster stop toggles. It also accepts bounded integer settings `stayAtCenterForSeconds` (1–100), `numPartyMemberDead` (1–8), `numPartyMember` (1–8), `numMonsterType` (0–100), and `numPartyMembersOnSpot` (1–8), `radius` (0–100), plus `selectedMonsterType` from the exact old rarity list `General`, `Champion`, `Giant`, `GeneralParty`, `ChampionParty`, `GiantParty`, `Elite`, `EliteStrong`, `Unique`, or `Event`, matching the old controls. `setTradeSetting` accepts `mountTransport`, `runTownScript`, `waitForHunter`, `attackThiefPlayers`, `attackThiefNpcs`, `castBuffs`, `counterAttack`, `protectTransport`, `buyGoods`, or `sellGoods`. It also accepts `buyGoodsQuantity` (0–999999), `maxTransportDistance` (1–100), and `selectedRouteListIndex` for a current consistent saved route list, matching the old controls, plus `tracePlayerName` with the exact name of one currently visible player other than this character; this saves that target and switches the old UI to trace mode. The test client prompts for the name instead of accepting it as a process argument and prints only accepted/rejected status. `setLureSetting` and boolean `setTradeSetting` require a loaded character and stopped bot. They persist through PlayerConfig and refresh the corresponding old-window controls; they do not start movement, combat, trade, scripts, or consume items.
- `setLureCenter` records only the connected living character's current position as the Lure center, preserving its configured radius and active flag. It requires the bot stopped and saves through PlayerConfig; it never moves the character.
- `searchItems` with `query` (2-64 printable characters) and optional `category` (`all`, `equipment`, `weapon`, `armor`, `accessory`, `shield`, `stackable`, `quest`, `alchemy`, `ammo`, `trading`), `degreeFrom`/`degreeTo` (0-15, zero is unbounded), `gender` (`any`, `neutral`, `male`, `female`; defaults to `any`), and boolean `rareOnly` — searches loaded reference data only and returns at most 50 sorted matches plus `hasMore`; it never reads inventory.
- `getPartyStatus` — returns whether the current character is in a party, a bounded member snapshot, and the saved experience/item-share/invitation toggles (when a character is loaded).
- `commandCenterAction` with `setting` as one of `start`, `stop`, `show`, `area`, or `buff` — executes only that fixed typed Command Center action. `area` accepts an optional `value` radius from 5 through 100; all other actions reject values. The profile's Command Center must be enabled; area/buff also require a loaded character, connected agent, stopped bot, and repeat those checks immediately before dispatch. Free-form commands, aliases, and configured emoticon text are never executed by this API.
- `leaveParty` — requests leaving only the currently loaded character's active party; it requires a loaded character, an active party, and a stopped bot, and rechecks those conditions on the UI thread. It does not select another target or kick a member.
- `getPartyMatchingPage` with `setting` as a page number from 0 through 255 — makes a fresh request for that page and returns at most 128 bounded entries with one-use selection IDs that expire after 30 seconds.
- `joinMatchingParty` with `setting` as one selection ID from `getPartyMatchingPage` — consumes the ID before dispatch, requests the same page again, and revalidates party ID, exact leader and title, loaded character, stopped bot, and no current/pending party immediately before joining. Expired, replayed, malformed, or changed selections are rejected; no automatic retry is performed.
- `invitePartyMember` with `setting` as the exact visible player name — sends one invite only if that unique player is currently visible, not already in the party, and the loaded character is the stopped-bot party leader with invite permission. State and target are rechecked on the UI thread; no automatic retry or target-name fuzzy matching occurs.
- `getQuestStatus` — returns active/completed quest IDs, objective progress metadata, and the locally tracked quest IDs; it cannot accept quests.
- `prepareQuestAbandon` with `setting` as a positive currently active quest ID and no `value` — checks loaded character/connected agent/stopped-bot state and returns a 30-second one-use confirmation ID bound to the active quest and its current objective/status fingerprint. Preparation never abandons a quest; duplicate live confirmations for the same action, quest and state are refused.
- `abandonQuest` with `setting` as the same quest ID and `value` as the confirmation ID — rechecks current state on the UI thread, atomically consumes the ID before dispatch, then rechecks the quest fingerprint immediately before the old-window `QuestLog.AbandonQuest` operation. Missing, expired, reused, mismatched, or stale IDs fail without action; the ID is not retried after dispatch, even if the response is uncertain. Use only on a disposable character after verifying the exact quest.
- `getMapStatus` — returns the loaded character's region/position/world/layer and collision-detection state only; it does not expose map tiles or entities.
- `selectTarget` with `setting` as the exact visible monster name — resolves only one current, live, nearby matching monster while the bot is stopped; ambiguous names are rejected. Target object identity, region/world/layer, life state, range, character, and connection are rechecked immediately before one selection request. It never retries.
- `moveCharacter` with `setting` X offset and `value` Y offset (finite 0–1920 values) — moves once within the character's current region only when the destination is within the old Map view's 150-unit movement limit. It rechecks the connected character, region/world/layer, and distance immediately before dispatch; it never retries.
- `castSkill` with `setting` as a learned skill ID and optional `value` as a current party-member ID — casts only a learned, ready non-attack buff that does not trigger automatic weapon changes. Self-cast omits `value`; party targets must still be current, visible members and the skill must allow party targeting. Character, connection, life/action state, skill, and target are revalidated immediately before the single cast; it never retries.
- `castAttackSkill` with `setting` as a learned skill ID and `value` as the exact visible monster name — casts only a ready learned non-imbue attack skill that cannot trigger an automatic weapon change, to one unique live nearby monster, with the bot stopped. Character, connection, skill, target identity/region/range, and action state are revalidated immediately before one cast; it never retries.
- `sendChat` sends bounded text through the old All/Private/Party/Guild/Stall/Union/Academy channels, validates recipient rules, rate-limits to one send per second, and does not echo or log message content. Its `Global` channel remains rejected.
- `prepareGlobalChat` / `sendGlobalChat` use the normal old global scroll only. Prepare requires a connected living character with the bot stopped and returns a 30-second one-use confirmation bound to the hidden message hash, exact scroll slot/item fingerprint, and quantity one. Execute requires the same message and ID, rereads state, consumes before one packet, and never retries; no chat body is returned or logged.
- `multiCharacterAction` with `setting` as `start` or `stop` and `value` as one exact managed character name — requires one unique match and an eligible current state (stopped to start; running or paused to stop), rechecks the manager snapshot immediately before dispatch, and never repeats automatically.
- `getLureSettings` / `getTradeSettings` — return fixed persisted scalar snapshots, with script paths, route contents, and trace-target names redacted; they do not start botbases or execute transactions.
- `getAlchemySettings` — returns the loaded Alchemy botbase mode and a bounded non-item-specific summary of its current in-memory configuration. Inventory item identities, slots, option names, and paths are omitted; no alchemy operation is dispatched.
- `getStatisticsStatus` — returns current character counters, persisted Statistics display filters, and cached per-hour rates plus session-gain counters published by the existing Statistics window only when its last refresh is at most 10 seconds old. It reads a bounded, character-bound cache without advancing calculators; values are unavailable if the UI has not recently sampled them. It does not reset calculators or spend stat points.
- `getMultiCharacterStatus` — returns at most 128 sanitized managed-instance snapshots plus safe persisted profile, botbase, launch-mode, auto-start, bounded restart-policy, and selected configuration settings (protection thresholds/toggles, training toggles/area count, and skill-mode toggles). Account names, notes, character IDs, process names, paths, training-area names/coordinates, and arbitrary configuration text are withheld; a boolean only indicates whether an account name is configured. `hasMore` signals additional instances.
- `selectMultiCharacterProfile` with `setting` as one exact unique managed character name and `value` as an exact existing profile name — changes that character's selected profile only while its instance is stopped. The profile selection is serialized against start reservation and revalidated immediately before the update. It does not launch, stop, edit, or remove the character.
- `getServerInformation` — returns this process's current joined-server name, port, client type, and readiness only; it does not expose login credentials or control the server list.
- `getCommandCenterStatus` / `getPythonPluginStatus` — return fixed configuration summaries only; no free-form command, chat command, or Python execution is supported.
- `getRecentLogs` — returns at most 100 bridge-observed log events since startup, each bounded to 8192 characters. It does not read or clear archived log files.
- `setQuestTracking` with `setting` as an active quest ID and boolean-string `value` — saves/clears the existing UI's quest tracking selection, enforces the four-quest limit, and refreshes the quest/sidebar view. It cannot track inactive/completed IDs or abandon a quest.
- `getProfileStatus`, `getBotbaseStatus`, and `getGeneralSettings` — read the selected profile and profile names, selected/available botbases, and a redacted allowlisted subset of general settings. Credentials and CAPTCHA material are not returned.
- `createProfile` / `selectProfile` with `profileName` — create without selecting or switch profile and reload the same config/player state as the old window. Switching to a profile with a different client path is refused; use the existing window to review its restart confirmation.
- `prepareProfileDelete` with `profileName` — prepares removal of one exact currently existing, unselected, non-Default profile; returns a short-lived one-use ID bound to selected profile and the current profile list. Preparation does not modify the list.
- `deleteProfile` with `profileName` and `value` as the confirmation ID — revalidates the list and selection, consumes the ID before calling the existing `ProfileManager.TryRemoveUnselected` operation once, and retains profile user data. Missing, expired, mismatched, changed, or reused confirmations perform no removal; no retry is attempted. Profile changes remain unavailable in isolated instances.
- `preparePartyKick` with `setting` as one exact current party-member name — prepares a 30-second one-use confirmation only while the bot is stopped, the connected character is party leader, and the exact non-self member occurs once.
- `kickPartyMember` with `setting` as the same name and `value` as the confirmation ID — revalidates leader, party membership, and the full current roster immediately before one banish packet. A missing, expired, mismatched, changed, or reused confirmation cannot kick; no retry is attempted.
- `prepareStatPoint` with `setting` equal to `strength` or `intelligence` — prepares one stat-point allocation only for a connected character with the bot stopped and an available point; returns a 30-second one-use ID bound to character and current STR/INT/point state.
- `spendStatPoint` with the same `setting` and `value` as the confirmation ID — revalidates and consumes before dispatching exactly one legacy STR (`0x7050`) or INT (`0x7051`) request. Missing, expired, mismatched, changed, or reused IDs perform no allocation; no retry is attempted.
- `prepareItemDrop` with `setting` as a current inventory slot — prepares dropping that whole stack only if its current item record permits manual drop, the character is connected, and the bot is stopped. The 30-second ID binds the slot, item identity, stack quantity, and current item state.
- `dropItem` with the same slot and `value` as the confirmation ID — revalidates the exact stack and consumes before one legacy drop request. It never accepts a caller-supplied quantity and never retries; missing, expired, mismatched, stale, or reused IDs drop nothing.
- `prepareItemSell` with `setting` as a current character-bag slot — prepares sale of that entire stack to the currently selected live NPC; requires the connected character, stopped bot, valid bag item, and an NPC still present in the spawn list. Its 30-second one-use ID binds item identity/quantity/properties and selected NPC identity/location.
- `sellItem` with the same slot and `value` as the confirmation ID — revalidates item and NPC immediately before one legacy full-stack sell request. No caller quantity is accepted, and an uncertain response is never retried.
- `prepareItemUse` with `setting` as a current character-bag slot — prepares one plain use of the exact item, binding current item/character/client state and stack properties to a 30-second one-use ID; requires a connected character and stopped bot.
- `useItem` with the same slot and `value` as the confirmation ID — revalidates and consumes before one legacy plain-use request; no target-item, pet-item, or arbitrary action variant is exposed. An uncertain response is not retried.
- `setProfileDialogPreference` with boolean-string `value` — persist whether the startup profile dialog is shown.
- `selectBotbase` with `botbaseName` — delegates to the existing Main window selection path and is rejected while the bot is running.
- `setGeneralSetting` with `setting` and `value` — changes only fixed allowlisted non-secret settings, applies the old window's persisted configuration path, and updates existing UI controls. See `COVERAGE.md` for the allowlist and intentionally unavailable settings.
- `getTrainingSettings`, `getSkillSettings`, and `getProtectionSettings` — read the loaded character's whitelisted training/avoidance, skill, and protection configuration; `getSkillSettings` also returns the loaded character's eligible attack/buff skill IDs and names. Configured attack skills per rarity and buff IDs cap at 128 with `hasMore`; available skill choices cap at 512 and names are bounded. Training areas and rarity lists are capped at 128 with `hasMore` indicators; area names are control-character-cleaned and length-limited, numeric geometry is bounded, and script paths/arbitrary selected-buff names are withheld. Protection settings use a fixed field projection with threshold bounds.
- `setTrainingSetting`, `setSkillSetting`, and `setProtectionSetting` with `setting` and `value` — validate fixed scalar keys and UI-matching bounds, persist via the existing PlayerConfig save event, and refresh the related old-window view.
- `setTrainingArea` (`setting=current`, value radius; or `setting=coordinates`, value `x,y,radius`) — saves the active area's coordinates in the loaded character's current region; it never applies movement and requires the bot stopped.
- `setWalkbackScript` (`setting=file`, value relative script path or empty to clear) — selects only existing `.rbs` files contained under the bot's `Data\\Scripts` folder; paths are never returned.
- `setAttackSkills` (`setting` rarity index `0`–`9`, `value` comma-separated IDs) and `setBuffSkills` (`setting=skills`, `value` comma-separated IDs) — validate selections against the loaded character, require the bot stopped, persist ordered lists, and never cast immediately. Direct skill casts remain separate typed actions; stat-point allocation is available only through `prepareStatPoint` / `spendStatPoint` with a one-use confirmation.
- `startBot` — runs the same connection, bot, and character guards as the main Start/Stop button, in the same order. It is idempotent: an already-running bot is unchanged and produces no button side effects.
- `stopBot` — uses the same guards and is idempotent. On a real transition, the localized `StopingBot` notification is posted before `Bot.Stop()`, then the localized `Ready` status is posted after a successful stop.
- `pauseBot` / `resumeBot` — temporarily pause or resume bot ticks without stopping or disconnecting the session. Both require a connected agent server, initialized bot, loaded character, and running bot; repeated requests in the target state are idempotent.
- `showWindow` / `hideWindow` — show or hide the OasisBot main window on the UI thread; repeated requests are safe.
- `shutdown` — requests the existing safe app shutdown path (silent config save, managed-instance policy, no forced game-client kill). The bridge acknowledges first, then posts shutdown to the UI thread. It exits the bot process; use deliberately.
- `getSessionStatus` — returns credential-free General session state, including client running/process ID, clientless/gateway/agent state, login-pending state, and current character names.
- `startClient`, `startClientless`, `switchToClientless`, `disconnect`, `showClient`, and `hideClient` — fixed controls routed through General validation and existing flows. Startup commands acknowledge acceptance; asynchronous completion is reflected in `clientState` events.
- `startLogin` — uses only the locally selected saved account when automated login is enabled; credentials are never returned.
- `selectCharacter` — requires `characterName` and accepts only a name from the current server character list.
- `submitPromptResponse` — requires `promptId` and `response`; only a currently pending email-code prompt may accept a one-shot response. IDs expire after two minutes, responses are length-bounded, and invalid submissions are limited. Neither codes nor email addresses are included in prompt events. CAPTCHA remains in its existing local dialog; no challenge image or cookies are sent over the bridge.

Command messages accept only `version`, `type`, `requestId`, and `command`, plus `characterName` for `selectCharacter`, `promptId` and `response` for `submitPromptResponse`, `profileName` for profile commands, `botbaseName` for `selectBotbase`, `value` for `setProfileDialogPreference`, or `setting` and `value` for allowlisted setting commands including `setQuestTracking`, or `query` and optional `category`, `degreeFrom`, `degreeTo`, `gender`, and `rareOnly` for `searchItems`; all other fields are rejected. No generic execution or saved credentials are exposed.

For graphical startup, pass `--start-hidden` to initialize normally but hide the main window after it is shown, leaving the tray icon available. This does not suppress the startup splash, and is ignored in `--headless` mode.

Every command gets a `type: "response"`, matching `requestId`, and `success` flag. Errors identify the reason. UI translation and log/status publication are posted asynchronously to the UI context with a two-second timeout; when unavailable, the bridge uses English fallback text and includes a warning in the response/log. Bot lifecycle calls run on one serialized background worker, not on the UI or game packet thread.

Authenticated connections receive periodic `status`, `characterStats`, and `clientState` events (including initial snapshots), plus `characters`, redacted `prompt`, and `promptResolved` events, and updates from existing bot, character, HP/MP, session, and log events where available. A slow connection has a bounded event queue; old updates are dropped rather than blocking OasisBot. Writes time out and the pipe is reopened for the next client after a disconnect.

Example event and response shapes:

```json
{"version":1,"type":"event","event":"status","data":{"processId":1234,"characterLoaded":false,"characterName":"","botRunning":false,"botPaused":false,"botbaseName":""}}
{"version":1,"type":"event","event":"characterStats","data":{"characterLoaded":true,"characterName":"Example","health":1200,"maxHealth":1200,"mana":600,"maxMana":600}}
{"version":1,"type":"response","requestId":"abc","command":"getStatus","success":true,"data":{"processId":1234,"characterLoaded":false,"characterName":"","botRunning":false,"botPaused":false,"botbaseName":""}}
```

## Console test client

The console client is standalone and is deliberately not added to the application solution. On Windows with the .NET 10 SDK, run one scenario while OasisBot is running:

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --list
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --scenario wrong-token
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --scenario unknown-command
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --scenario oversized
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --scenario status-events
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --scenario session-status
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --scenario pending-prompt
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --scenario window-controls
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --scenario disconnect-during-updates
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command getStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command getInventory
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command getPartyStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command getQuestStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command getMapStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command getLureSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command getTradeSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command getStatisticsStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command getMultiCharacterStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command getServerInformation
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command getCommandCenterStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command getPythonPluginStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command getRecentLogs
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command getProfileStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command getBotbaseStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command getGeneralSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command getTrainingSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command getSkillSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command getProtectionSettings
# Profile and botbase operations (use the reversible sequence in TESTING.md before live selection/deletion):
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command createProfile --profile-name BridgeTest
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command selectBotbase --botbase-name RSBot.Training
# Run mutations only against a disposable profile with the bot stopped; see TESTING.md for full ordering and restoration.
# Example of a non-secret General plugin setting (valid range 0-9999):
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command setGeneralSetting --setting bot.queueLeft --value 30
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command setGeneralSetting --setting general.language --value en_US
# Stage 4 player-setting examples; only use a disposable character and restore prior values:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command setTrainingSetting --setting followDistance --value 7
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command setSkillSetting --setting resRadius --value 100
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command setProtectionSetting --setting useHpPotions --value true
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command getSessionStatus
# Start only in a safe test area; pause/resume require the bot to be running:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command startBot
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command pauseBot
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command resumeBot
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command stopBot
# Session/client controls; the session command response confirms acceptance, not completion:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command startClient
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command showClient
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command hideClient
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command startClientless
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command switchToClientless
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command startLogin
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command disconnect
# Prompts for the character name, then sends the allowlisted selection request:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command selectCharacter
# Prompts for a pending prompt ID and reads the email code without echoing it:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command submitPromptResponse
# Explicitly exits OasisBot after the safe-shutdown acknowledgement:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command shutdown
```

`wrong-token` checks generic rejection and server closure, `unknown-command` checks an explicit command error, `oversized` sends a frame above the limit and expects a protocol error, `status-events` checks initial snapshots plus `getStatus`, `session-status` checks the clientState snapshot and `getSessionStatus`, `pending-prompt` prints only the request ID, kind, and expiration for one pending prompt event, `window-controls` performs show/hide/show, and `disconnect-during-updates` reconnects after a mid-stream disconnect. `startBot`, `stopBot`, `startClient`, `showClient`, `hideClient`, `startClientless`, `switchToClientless`, `disconnect`, and `startLogin` are available with `--command`; use session-changing controls only in a safe test session. `selectCharacter` asks for the character name interactively. Run `pending-prompt` after a pending login prompt is created to display its redacted ID, then use that ID with `submitPromptResponse`. The scenario does not display email addresses or response data. `submitPromptResponse` asks for a pending prompt ID and then reads the confirmation code with `Console.ReadKey(intercept: true)`: the code is not echoed, accepted as an argument, printed in the response, or written to client logs. Run it in a real terminal, not with redirected input. `shutdown` exits OasisBot after acknowledging; invoke it only when you intend to close the app. Start hidden with `OasisBot.exe --start-hidden`; the splash screen still appears, then the main window hides to the tray.

The Windows Actions workflow runs `tests/RSBot.Bridge.Tests` against the real named-pipe server and production EventManager adapter, using fake runtime/UI collaborators for game state and side effects. These are CI integration tests, not tests in a running game. They cover command framing, authentication, size limits, fixed-field validation, response delivery, snapshots/events, lifecycle/window/session outcomes, prompt correlation and secret non-echo, shutdown acknowledgement, repeated commands, and reconnect. General-to-client execution, real dialog races, process visibility, and actual game transitions still need a local Windows verification; CAPTCHA stays local. Cross-user access denial cannot be verified by the same-user CI process.

## Lifecycle

The plugin interface has no dynamic unload callback. The bridge unsubscribes its event handlers, cancels pipe workers, closes the pipe, and removes its manifest on `AppDomain.ProcessExit`.

### Deferred Stage 7 execution boundary

For the user-closed Stage 7 checkpoint, Alchemy execution and Lure/Trade route/script editing or execution are **Deferred by me**, not Done. No dedicated route/script execution, Alchemy execution, or unimplemented destructive item/shop command is exposed. Generic bridge `startBot`, Command Center start, managed-instance start, and enabling `bot.startBot` autostart reject `RSBot.Alchemy`, `RSBot.Lure`, and `RSBot.Trade`; selecting one remains a saved/UI selection only. The local UI paths are unchanged. NPC purchase remains Blocked because exact pre-dispatch price is unavailable. See `COVERAGE.md` and the final local checklist in `TESTING.md`.
