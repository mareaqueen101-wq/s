# Bridge local Windows test checklist

Stage 7 is closed for this checkpoint with explicit user-directed deferrals and the NPC purchase Blocked. This checklist is written for a single disposable local Windows pass; it has not been executed. Never use a valuable character/account or place secrets in process arguments, shell history, logs, or screenshots.

## Final Windows checklist (authoritative order; written, not run)

This is the single ordered local Windows pass for the Stage 7 checkpoint. It is intentionally **not executed here**. Use only a disposable profile and test character/account. Record original values before changing them and restore them in the same section. The commands below cover only implemented bridge actions. Purchase is Blocked; Alchemy execution, Lure/Trade route/script editing and execution, and other unimplemented destructive actions are Deferred by me and have no bridge action route. Do not attempt alternate commands for them. The existing local UI remains available for those deferred operations.

If a command's response is lost or uncertain after an execute step, treat its one-use confirmation as consumed. Do not repeat it. Record skipped checks and the reason. This checklist supersedes the ordering of historical feature-specific sections below; those sections remain reference detail.

### 1. Connection and security

Start OasisBot normally with a disposable profile, wait for the bridge manifest, and set the actual process ID (do not use PowerShell's automatic `$PID`). Never display/copy the manifest token. Do not pass passwords, proxy credentials, email codes, CAPTCHA material, or chat text in command-line arguments.

```powershell
$oasisPid = 1234 # Replace with the disposable OasisBot process ID.
dotnet run --project tests\RSBot.Bridge.TestClient -- --list
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --help
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --scenario wrong-token
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --scenario unknown-command
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --scenario oversized
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --scenario disconnect-during-updates
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --scenario status-events
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getSessionStatus
```

Expected: `--list` shows the intended process and protocol version; `--help` lists the supported fixed commands. Wrong-token receives only the generic authentication rejection and the unauthenticated pipe closes. Unknown and oversized frames are rejected. The disconnect scenario reconnects and obtains status. Status/session snapshots are successful where state is available and contain no token, saved password, proxy credential, CAPTCHA, or email-code value. CI cannot establish cross-user ACL behavior; record any cross-user check as not run unless a separate local Windows account is available and authorized.

### 2. Window and shutdown

Do not use the shutdown check on the process needed for the rest of this pass unless you will restart OasisBot afterward. Shutdown exits the application; first save the disposable profile and ensure no unsaved settings remain.

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --scenario window-controls
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command showWindow
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command hideWindow
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command showWindow
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command shutdown
Wait-Process -Id $oasisPid -Timeout 30
```

Expected: the window scenario reports `PASS`; show/hide preserves the old UI/tray behavior; shutdown acknowledges safely and the process exits. Restart OasisBot normally with the same disposable profile before continuing, then re-run `--list` and set `$oasisPid` to the new process ID. If shutdown could interrupt a live session or unsaved work, skip it and record that reason.

### 3. Client and login

Run only with the disposable test session. Start a client only when none is already active. Use the locally selected saved account; never provide credentials to the test client. CAPTCHA remains in the local dialog.

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --scenario session-status
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getSessionStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command showClient
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command hideClient
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command showClient
# Run only if the disposable profile has no active client:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command startClient
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getSessionStatus
# Use only if the disposable session is prepared for clientless mode:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command startClientless
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getSessionStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command switchToClientless
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getSessionStatus
# Login uses the local account; CAPTCHA remains local. Respond only to a pending email-code prompt:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command startLogin
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --scenario pending-prompt
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command submitPromptResponse
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command selectCharacter
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getSessionStatus
```

Expected: session snapshots/events reflect completed transitions, not merely command acknowledgement. Character selection accepts only a currently available exact character. The prompt ID may be copied, but enter email codes only at the hidden interactive prompt; never store them in shell history, logs, or screenshots. Do not disconnect in this section; disconnect is listed in the final destructive/disruptive section.

### 4. Settings

Use a disposable profile and loaded test character with the bot stopped. Record the original profile, botbase, and every setting you will change. Run the bounded reads first:

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getProfileStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getBotbaseStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getGeneralSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getTrainingSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getSkillSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getProtectionSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getInventory
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getPickupSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getShoppingSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getPartyStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getQuestStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getMapStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getLureSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getTradeSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getAlchemySettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getStatisticsStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getMultiCharacterStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getServerInformation
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getCommandCenterStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getPythonPluginStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getRecentLogs
```

Expected: bounded whitelisted data only; names, paths, item identities, secrets, chat bodies, and arbitrary config text remain omitted as documented. Cached Statistics values may be unavailable if the UI has not refreshed recently. Do not infer an action from missing optional state.

On a disposable profile, use current legal values from these snapshots, then restore the exact originals immediately. These examples save configuration only; they do not start a botbase or execute routes/items:

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setTrainingSetting --setting attackWeakerFirst --value true
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setSkillSetting --setting resRadius --value 100
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setProtectionSetting --setting useHpPotions --value true
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setPickupSetting --setting pickupGold --value false
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setPartySetting --setting expAutoShare --value false
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setLureSetting --setting useNormalAttack --value false
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setLureSetting --setting radius --value 35
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setTradeSetting --setting buyGoods --value false
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setTradeSetting --setting buyGoodsQuantity --value 24
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setTradeSetting --setting maxTransportDistance --value 50
# Route-list selection only: use an in-range current index shown by getTradeSettings; no script runs.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setTradeSetting --setting selectedRouteListIndex --value 0
# Verify the saved values, then restore each exact original through the matching setter or old UI.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getTrainingSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getSkillSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getProtectionSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getPickupSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getPartyStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getLureSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getTradeSettings
```

Expected: valid values persist and refresh the existing controls; invalid keys/ranges, missing character, and running-bot mutations fail without changing state. For each deferred botbase, selection is allowed but bridge execution must be rejected; restore the originally selected botbase afterward:

```powershell
foreach ($deferredBotbase in @('RSBot.Alchemy', 'RSBot.Lure', 'RSBot.Trade')) {
    dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command selectBotbase --botbase-name $deferredBotbase
    dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command startBot
    # Expected for startBot: a deferred/unavailable rejection, with no bot start.
    dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setGeneralSetting --setting bot.startBot --value true
    # Expected for autostart: rejection; restore the original autostart value via the old UI if it was enabled.
}
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command selectBotbase --botbase-name '<original-botbase>'
```

Do not invoke any script, route runner, Trade/Lure execution, or Alchemy execution from the UI during this bridge checklist. The bridge's `startBot`, Command Center start, managed-instance start, and deferred-botbase autostart setter guard are expected to block those botbase starts through the bridge.

### 5. Reversible actions

Use only a safe test area and controlled test characters. Record original party/quest/settings state and restore it. Movement and skill commands are single dispatches; never retry after uncertain outcomes. Chat is externally visible: use only a controlled recipient and non-private test text, and never capture message contents in output.

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setQuestTracking --setting '<active-quest-id>' --value true
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getQuestStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setQuestTracking --setting '<active-quest-id>' --value false
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command selectTarget --setting 'ControlledVisibleMonster'
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command moveCharacter --setting '<small-x-offset>' --value '<small-y-offset>'
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command castSkill --setting '<learned-safe-buff-skill-id>'
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setPartySetting --setting expAutoShare --value false
# Restore the original value; party invite/leave/join only in a controlled disposable party:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command invitePartyMember --setting 'ControlledTestPlayer'
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command leaveParty
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getPartyMatchingPage --setting 0
# Use only a fresh selection ID returned for the controlled test party:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command joinMatchingParty --setting '<fresh-selection-id>'
# Optional, only to a controlled test recipient; the client prompts interactively and hides message input:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command sendChat
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --scenario watch-chat
```

Expected: each reversible operation is accepted only for current valid state and the controlled target. Party state and quest tracking should match the expected before/after values; the small move stays within the documented current-region limit; only the eligible skill is cast once. Chat output reveals no message body and obeys the rate limit. Skip a command if its target, current state, or safe restoration path is uncertain.

### 6. Destructive actions (last; explicit warnings)

**Warning:** these actions can permanently abandon a quest, remove a profile-list entry, remove a party member, spend an unrecoverable stat point, consume or lose inventory, sell an entire stack, consume a Global scroll, or disconnect a session. Run only on disposable state after all prior checks, with the bot stopped, after capturing observable pre-state. Run each prepare/execute pair once. Never rerun execute after timeout, lost response, or uncertainty. Skip anything not safe to lose.

Quest abandon (only a disposable active quest):

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getQuestStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command prepareQuestAbandon --setting '<active-quest-id>'
# Copy the returned confirmationId; execute once with the same exact quest ID.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command abandonQuest --setting '<same-active-quest-id>' --value '<confirmation-id>'
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getQuestStatus
```

Party kick (only an expendable controlled member of a disposable party, with current character as leader):

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getPartyStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command preparePartyKick --setting '<exact-controlled-member>'
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command kickPartyMember --setting '<same-exact-member>' --value '<confirmation-id>'
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getPartyStatus
```

Stat point (only one disposable character point; cannot be refunded):

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command prepareStatPoint --setting strength
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command spendStatPoint --setting strength --value '<confirmation-id>'
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getStatus
```

Character-bag item use/drop/sale (only expendable items; drop and sale affect the full stack, use consumes one):

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getInventory
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command prepareItemUse --setting '<safe-item-slot>'
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command useItem --setting '<same-slot>' --value '<confirmation-id>'
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getInventory
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command prepareItemDrop --setting '<expendable-full-stack-slot>'
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command dropItem --setting '<same-slot>' --value '<confirmation-id>'
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getInventory
# Requires one selected, current NPC and a disposable unwanted full stack:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command prepareItemSell --setting '<unwanted-full-stack-slot>'
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command sellItem --setting '<same-slot>' --value '<confirmation-id>'
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getInventory
```

Global chat (consumes exactly one normal Global scroll and sends externally visible text; final item-consuming operation):

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command prepareGlobalChat
# Enter a disposable test message at the hidden prompt; copy only the confirmation ID.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command sendGlobalChat --value '<confirmation-id>'
```

Expected for every confirmation: exact current target/quantity/state accepted once; stale, mismatched, expired, replayed, or changed-state attempts fail without dispatch. Capture inventory, gold, quest, party, stat, and scroll pre/post state as relevant. Do not retry after an uncertain outcome. Disconnect is disruptive: run it only after all other checks and only if losing the test session is acceptable.

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getSessionStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command disconnect
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getSessionStatus
```

Expected: the final session snapshot shows disconnected; skip if this could affect unsaved progress or anything beyond the disposable test session.

**Do not run:** NPC purchase (Blocked: exact pre-dispatch price is unavailable); Alchemy execution, Lure/Trade route or script editing/execution, pet/target item disposition, dismantle, repair execution, pet sell/store automation, Trade run/transactions, and any other destructive action marked **Deferred by me**. Those operations have no bridge action command. Do not use another bridge command as a workaround.

## Prerequisites and variables

Run from the repository root in PowerShell on Windows with the .NET 10 SDK and OasisBot available. Start OasisBot normally with a test profile and wait for its bridge manifest, then set its process ID:

```powershell
$oasisPid = 1234 # Replace with the OasisBot process ID; do not use PowerShell's automatic $PID variable.
dotnet run --project tests\RSBot.Bridge.TestClient -- --list
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --help
```

Expected: `--list` includes the selected process and protocol version 1; `--help` lists the supported commands/scenarios. If several bot processes are running, always provide `--pid`.

## Safe, non-destructive checks (run first)

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --scenario wrong-token
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --scenario unknown-command
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --scenario oversized
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --scenario status-events
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --scenario session-status
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --scenario window-controls
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --scenario disconnect-during-updates
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getSessionStatus
```

Expected: each scenario prints `PASS` and exits zero. In particular, `wrong-token` must receive the generic `Authentication failed.` response and then confirm that the unauthenticated pipe closes; a bare disconnect is a failure. The status commands print successful JSON responses. `window-controls` exercises OasisBot's own window; after the scenario, verify the old window/tray behavior is unchanged and restore the window to the user's preferred visible state.

## Authoritative Stage 3 profile, botbase, and General settings

Run the reads first. The General settings snapshot is intentionally redacted: it excludes proxy credentials, saved-account data, and CAPTCHA text.

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getProfileStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getBotbaseStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getGeneralSettings
```

Expected: each returns `success: true` with profiles/selected profile/startup-dialog preference, loaded/selected botbases/selectability, or the documented redacted settings snapshot. The reads do not mutate state.

Use a disposable profile and ensure the bot is stopped before these mutations. **Warning:** `bot.enableAutomatedLogin` changes future authentication behavior and may use the locally selected saved account; only test that toggle on a disposable profile. Record the current selected profile, botbase, client executable path, language, and `showProfileDialog` value from the read snapshots/UI before proceeding. Create a profile. Because a new profile has no client path, use the old profile UI to switch to it (decline any restart prompt), set its client path to the same valid executable used by the original profile (decline restart), then switch back to the original profile. The bridge intentionally refuses a profile switch with a different client path because the old UI asks whether to restart. After that preparation, select the disposable profile through the bridge before changing its settings. At cleanup, restore the original profile and startup-dialog preference, then delete the now-inactive disposable profile. Profile deletion removes only its list entry and never deletes files.

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command createProfile --profile-name BridgeTest
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getProfileStatus
# Select BridgeTest only after its client path matches the active profile; otherwise skip this live selection check.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command selectProfile --profile-name BridgeTest
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setProfileDialogPreference --value false
# Replace the example botbase with a loaded, safe botbase and record the original botbase for restoration.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command selectBotbase --botbase-name RSBot.Training
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setGeneralSetting --setting bot.queueLeft --value 30
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setGeneralSetting --setting bot.queueLeft --value 30
# Use a language code returned by getGeneralSettings / supported by the installed app:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setGeneralSetting --setting general.language --value en_US
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getGeneralSettings
# Restore the language value recorded from the initial snapshot:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setGeneralSetting --setting general.language --value 'original-language-code'
# Restore the original profile before cleanup (substitute the name recorded from the first snapshot):
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command selectProfile --profile-name 'original-profile-name'
# Restore the recorded startup-dialog preference, then remove BridgeTest only after confirming another profile is selected:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setProfileDialogPreference --value 'true'
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getProfileStatus
# Profile deletion is destructive to the shared profile list; use only an unselected disposable profile and keep this action at the end of the final local checklist.
$deleteConfirmation = dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command prepareProfileDelete --profile-name BridgeTest
# Copy the returned confirmationId from the prepare response; then execute exactly once.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command deleteProfile --profile-name BridgeTest --value "<confirmation-id>"
```

Expected: create and valid mutations return success; the repeated queue setting stays at 30; the profile preference and botbase are reflected by the next snapshots. Selection applies General/Global/Player configuration and fires the same profile/character reload events as the old window. Botbase selection fails while the bot is running or when no matching loaded botbase view exists. Invalid profile names, duplicate creation, and `deleteProfile` requests without a valid fresh `prepareProfileDelete` confirmation must fail without changing the profile list. A valid confirmation removes only the exact unselected non-Default profile-list entry and retains its user data. Unknown botbase names, non-boolean profile-dialog values, unsupported settings, out-of-range numbers, and invalid bind IPs must return failure without changing persisted values. Do not pass saved-account credentials or CAPTCHA values in arguments; those settings are not allowlisted.

The Stage 7 internal confirmation-store regression tests run only in Windows Actions with deterministic fake time; they verify the exact action/target/quantity/fingerprint binding, 30-second expiry, replay and mismatch rejection, and one-winner concurrent consumption. The quest-abandon, profile-delete, party-kick, stat-point, item-drop, and item-use fake-pipe tests use the real BridgeServer named-pipe validation/routing and production confirmation flow with fake state. Missing/unknown, expired, reused, mismatched target, changed state, and state changed during the final recheck must leave each fake action-call count unchanged. Duplicate preparation for the same exact operation is also rejected. CI never abandons a real quest, removes a real profile, kicks a real party member, spends a real stat point, drops a real item, or consumes a real item.

For the final disposable-character checklist only, first inspect `getQuestStatus` and select a quest that is safe to abandon. The destructive pair must be last, require a stopped bot, and be run once with the same quest ID:

```powershell
$prepared = dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command prepareQuestAbandon --setting "<active-quest-id>"
# Copy the returned confirmationId from the prepare response; do not reuse it.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command abandonQuest --setting "<active-quest-id>" --value "<confirmation-id>"
```

Expected: prepare succeeds only for a currently active quest with a connected character and stopped bot; execute succeeds once only if the exact quest state is unchanged and the ID is younger than 30 seconds. Verify afterward using `getQuestStatus`. Treat a lost/uncertain response as consumed and do not repeat the execute command. This live check belongs only in the final Windows checklist above; it has not been run.

The full current non-secret setting allowlist is `general.language`, `general.autoTheme`, `general.autoUpdate`, `general.showExitDialog`, `application.themeMode`, `application.showSidebar`, `application.showPythonPlugins`, `application.overlayEnabled`, `bot.enableLog`, `bot.clientType`, `bot.enableAutomatedLogin`, `bot.startBot`, `bot.useReturnScroll`, `bot.stayConnected`, `bot.trayWhenMinimize`, `bot.enableLoginDelay`, `bot.loginDelay`, `bot.enableWaitAfterDisconnect`, `bot.waitAfterDisconnect`, `bot.hideOnStartClient`, `bot.characterAutoSelect`, `bot.characterAutoSelectFirst`, `bot.characterAutoSelectHigher`, `bot.autoHidePendingWindow`, `bot.enableQueueLogs`, `bot.enableQueueNotification`, `bot.queueLeft`, and `bot.bindIp`. Booleans accept only `true`/`false`; theme mode is `auto`/`light`/`dark`; language must be installed; `clientType` must be a defined `GameClientType` name and can change only with no character loaded; `loginDelay` is 1–60 seconds, `waitAfterDisconnect` is 1–10 minutes, `queueLeft` is 0–9999, and bind IP must parse as an IP address. Automated-login enable affects future authentication, so do not change it on a normal account. Only use a disposable profile for changes that affect future login behavior. Authoritative Stage 3 is complete within this documented fixed-command boundary; all unavailable old-window features and their safety/state reasons are itemized in `COVERAGE.md`. Keep the restart-confirmation, credential/security, color/file-dialog, and coupled proxy/overlay flows in the existing UI. Stage 3 commit `7223bc68ff43bc0db46280528c6cc3ceea7cfa2d` passed Windows Actions run `52187406103` (Core 184/184; Bridge 17/17); run local/session checks only in the ordered final checklist above.

## Read-only managed multi-character profiles and configuration

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getMultiCharacterStatus
```

Expected: at most 128 instance/profile rows, `hasMore` for additional rows, and manager aggregates. Rows include safe saved profile and restart-policy metadata plus a curated protection/training/skill configuration summary. Account names, notes, character IDs, process names, local paths, training-area names/coordinates, and arbitrary configuration text are not returned. This command is read-only and must not start, stop, or change any managed instance.

Profile selection changes only one stopped managed character and requires an exact existing profile and a unique exact character name. In the final local checklist only, record the original profile, select a disposable profile, verify it in `getMultiCharacterStatus`, then restore the original profile before starting that instance. Never change a profile while the target is running or start it automatically from this command:

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command selectMultiCharacterProfile --setting "<exact-character-name>" --value "<exact-existing-profile>"
```

## Authoritative Stage 4 Training, Skills, Protection settings

Run the reads first; they do not mutate configuration. With no loaded character, each reports `statusKnown: false` and omits character settings. The training snapshot caps saved areas and each monster-rarity list at 128, advertises truncation, bounds geometry and display strings, and excludes local script paths and arbitrary selected-buff names. Skill configuration returns only the fixed schema, caps per-rarity/buff lists at 128 and available choices at 512, reports truncation, filters rarity keys to 0–9, and bounds mastery and skill display names. Protection settings use an explicit property allowlist and clamp percentages, counts, and timeouts to safe numeric ranges. Record the displayed values before testing and use a disposable character/profile. Ensure the bot is stopped before changing settings. Do not test automatic repair-hammer, stat-allocation, or item-consuming behaviors against a normal character.

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getTrainingSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getSkillSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getProtectionSettings
```

Example scalar setting requests (only use values suitable for the disposable character; restore the original values recorded in the snapshots):

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setTrainingSetting --setting attackWeakerFirst --value true
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setTrainingSetting --setting followDistance --value 7
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setSkillSetting --setting resRadius --value 100
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setProtectionSetting --setting useHpPotions --value true
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getTrainingSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getSkillSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getProtectionSettings
```

The following safe setup commands require a loaded character and a stopped bot. `getSkillSettings` lists the eligible IDs and names under `availableAttackSkills` and `availableBuffSkills`; replace the example IDs with IDs from those arrays. `setTrainingArea current` records the current position and given radius; `coordinates` uses local X,Y and radius in the loaded character's current region. Neither command applies movement. A walkback selection accepts only a relative `.rbs` file under `Data\Scripts`; the example passes a name, never an absolute path. Attack rarity indexes are 0–9; skill IDs must belong to this character. The bridge applies saved skill lists for future bot operation; `castSkill` is a separate immediate action restricted to ready non-attack buffs and is never automatically retried.

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setTrainingArea --setting current --value 50
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setTrainingArea --setting coordinates --value 123.5,456.75,50
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setWalkbackScript --setting file --value walkback.rbs
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setAttackSkills --setting 0 --value 123456,123457
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setBuffSkills --setting skills --value 123458
# Verify persisted settings before restoring the original snapshots:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getTrainingSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getSkillSettings
```

Use skill IDs that are actually learned by the disposable character, and restore the prior lists/area/script selection before starting the bot. Pass `--value ""` with `setWalkbackScript --setting file` to clear a script. Never put a full path in the request.

Expected: snapshots report `statusKnown: true` and only player configuration/current character data. Valid settings return success and appear in the next snapshot; repeating the same value is idempotent. Invalid booleans, unsupported keys, numeric values outside the old-window ranges, and writes without a loaded character must fail without changing persisted state. Player settings are saved through the existing player-config save event and refresh the corresponding old-window view. The setting allowlists are: Training booleans `attackWeakerFirst`, `dontFollowMobs`, `ignoreDimensionPillar`, `walkAround`, `returnToCenter`, `castBuffs`, `useMount`, `useSpeedDrug`, `useReverseScroll`, `berserkWhenFull`, `berserkOnMonsterRarity`, `berserkOnMonsterAmount`, `berserkAvoidance`, `assistantModeEnabled`, `assistantCombatEnabled`; numeric `minBerserkMonsterAmount` 2–10, `followDistance` 1–30, and `combatRadius` 1–50. Skills booleans `useSkillsInOrder`, `useDefaultAttack`, `castBuffsBetweenAttacks`, `castBuffsDuringWalkBack`, `castBuffsInTowns`, `useTeleportSkill`, `warlockMode`, `doNotAttack`, `acceptResurrection`, `resurrectPartyMembers`, `autoLearnMastery`, `learnMasteryWhenBotStopped`, `showAttacks`, `showBuffs`, `hideLowerLevelSkills`; numeric `resRadius` 1–100, `resDelaySeconds` 1–300, and `masteryGap` 0–9. Protection booleans `useHpPotions`, `useMpPotions`, `useVigorHp`, `useVigorMp`, `useUniversalPills`, `useAbnormalStatePotion`, `useSkillHp`, `useSkillMp`, `useBadStatusSkill`, `usePetHp`, `usePetHgp`, `autoSummonAttackPet`, `autoReviveAttackPet`, `returnOnFullPetInventory`, `checkDead`, `checkDurability`, `autoRepairWeaponWithHammer`, `checkInventoryFull`, `checkNoArrows`, `checkNoHpPotions`, `checkNoMpPotions`, `checkLevelUp`, `stopBotOnReturnToTown`, `increaseWhenBotStopped`, `checkShardFatigue`; thresholds `minHpPotionPercent`, `minMpPotionPercent`, `minPlayerHpVigorPercent`, `minPlayerMpVigorPercent`, `minSkillHpPercent`, `minSkillMpPercent`, `minPetHpPercent`, and `minPetHgpPercent` 1–100; `minHpPotionsLeft` / `minMpPotionsLeft` 0–9999; `deadTimeoutSeconds` 1–600; `shardFatigueMinToDc` 0–300. Raw walkback paths are never returned; script writes accept only existing in-folder `.rbs` files. Training-area writes only save active-area settings and do not invoke movement; named-area CRUD, movement/apply, and avoidance-group mutation remain unavailable. Attack/buff list writes accept only skills validated against the loaded character and never cast; imbue/teleport/resurrection/mastery selection remains unavailable. Manual STR/INT point spending is limited to the separately documented one-point confirmation flow in the final disposable-character checklist. See `COVERAGE.md` for the specific safety/state reasons.

## Prior read-only feature snapshots (retained work; not authoritative Stage 5)

These reads are safe to repeat and do not perform game actions:

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getInventory
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getPartyStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getQuestStatus
```

Expected: each returns `success: true` with a credential-free, read-only snapshot. Inventory returns gold/slot counts and item IDs/quantities; party returns membership and member summaries; quests returns active/completed IDs and objective metadata. Missing game state is reported in the snapshot, not interpreted as a successful action. No item, quest, or party mutation is performed.

## Authoritative Stage 5: Inventory, Items, Party, Quests, Chat, Map

Only the fixed read commands below are safe to repeat; they do not use items, move, send chat, join/leave parties, or abandon quests. Run them in the ordered final Windows checklist above. Stage 5's bridge suite uses fake state only.

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getInventory
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getPartyStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getQuestStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getMapStatus
```

Expected: success responses contain whitelisted bag identifiers/counts and slots, party membership/member summaries, active/completed quest metadata and tracked IDs, and the loaded character's map position/region/world/layer. If no character or game data is loaded, the snapshots say so; do not interpret missing data as an action success. There is no live inventory/party/map push subscription; query when a fresh snapshot is needed.

Target selection, movement, and skill casting belong in the reversible-actions section of the final local checklist; they are not run during CI. `moveCharacter` uses current-region local X/Y offsets and rejects positions beyond 150 units from the freshly read position. Calculate offsets from `getMapStatus`, choose a safe nearby point, and submit once. `castSkill` requires a learned skill from `getSkillSettings`; omit `value` for self or use a current party-member ID only for party-target buffs. The runtime rechecks state immediately before the one cast/move and never retries after timeout or uncertain response.

```powershell
# Final local checklist only; use a unique exact monster name currently visible in the game UI.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command selectTarget --setting "ControlledVisibleMonster"
# Replace with calculated local offsets within 150 units.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command moveCharacter --setting "<xOffset>" --value "<yOffset>"
# Final local checklist only; replace with an eligible, non-attack buff skill ID from getSkillSettings.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command castSkill --setting "<learned-buff-skill-id>"
# Only with a disposable session, a stopped bot, and one unique live nearby monster:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command castAttackSkill --setting "<learned-attack-skill-id>" --value "ControlledVisibleMonster"
# One explicitly named managed character; `value` must match exactly and the current state must allow the action.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command multiCharacterAction --setting stop --value "ControlledManagedCharacter"
```

To track or untrack a quest in the final local pass, first read `getQuestStatus` and use an ID listed under `activeQuests`. The command accepts only an active quest and explicit `true` or `false`; at most four may be tracked. Record tracked IDs before changing them and restore the prior selection. This only saves the UI tracking preference and refreshes the quest sidebar; it does not abandon, complete, or otherwise change the game quest.

```powershell
# Replace <active-quest-id> with an ID shown by getQuestStatus; don't submit a placeholder.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setQuestTracking --setting <active-quest-id> --value true
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getQuestStatus
# Restore after checking, if this ID was not originally tracked:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setQuestTracking --setting <active-quest-id> --value false
```

Expected: valid active-quest IDs save and appear/disappear in `trackedQuestIds`; repeating the current value is idempotent. Unknown/inactive IDs, malformed IDs, missing settings, non-boolean values, and attempts to exceed four tracked quests fail without a game action. The test suite checks fixed routing, invalid boolean, unknown-field rejection, and fake map/quest responses; only actual persistence/sidebar refresh and real game data require local verification.

No Stage 5 bridge command performs item use/equip/drop/buy, quest abandonment, unique targeting, or collision behavior changes; the later Stage 7 one-stack sell/drop/use routes are gated separately. `castSkill` is limited to the validated non-attack buff subset and `moveCharacter` to bounded current-region movement; both are in the reversible-actions section of the final local checklist. Party actions and bounded non-global chat have their own fixed APIs. Broader actions remain in the visible UI with its existing safeguards. In the final Windows checklist, do not run destructive or externally visible checks on a normal character; implemented sell/drop checks are last with disposable state and pre/post-state review, while Trade/Alchemy execution is Deferred by me and is not tested. See `COVERAGE.md` for each old-window feature and omission reason.

### Reversible Party settings and leave action

For the final local Windows checklist only (not during Stage 7), use a loaded disposable character with the bot stopped. Record the saved experience/item-share and invitation toggles from `getPartyStatus`, then test each fixed boolean and restore the original values. `leaveParty` and `invitePartyMember` are also deferred to that checklist and must only be tested with a disposable party and a controlled test character currently visible in-world. Leave affects only the current character; invite requires leader/invite permission and targets one unique exact visible name. Do not run either against a normal party or an uncontrolled player.

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getPartyStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setPartySetting --setting expAutoShare --value false
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setPartySetting --setting itemAutoShare --value false
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setPartySetting --setting allowInvitations --value false
# Restore the exact expAutoShare, itemAutoShare, and allowInvitations booleans recorded above.
# Only in a disposable test party, replace the literal with your controlled visible test player's exact name:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command invitePartyMember --setting "ControlledTestPlayer"
# Then verify current-party leave once.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command leaveParty
# For an approved disposable party test only, fetch a fresh page and use the returned selection ID within 30 seconds:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getPartyMatchingPage --setting 0
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command joinMatchingParty --setting "<selection-id-from-page>"
```

## Authoritative Stage 6: Lure, Trade, Alchemy, multi-character, Statistics, Command Center, Server Information, logs, Python

The following reads are fixed read-only queries; the final two config examples are stopped-bot boolean changes that only save settings for future use. Run during the ordered final local Windows checklist after the checkpoint's Actions gate passes. Use no Trade/Alchemy/Lure execution during these checks; those operations are Deferred by me.

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getLureSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getTradeSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getAlchemySettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getStatisticsStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getMultiCharacterStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getServerInformation
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getCommandCenterStatus
# In the final local checklist only, after confirming Command Center is enabled:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command commandCenterAction --setting show
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command commandCenterAction --setting area --value 50
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command commandCenterAction --setting buff
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getPythonPluginStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getRecentLogs
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getPickupSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command searchItems --query potion --category equipment --degree-from 1 --degree-to 15 --gender neutral --rare-only false
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getShoppingSettings
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setPickupSetting --setting pickupGold --value false
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setPickupFilter --setting addCharacter --value ITEM_POTION_HP
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setShoppingFilter --setting addStore --value ITEM_POTION_HP
# Only on a disposable profile: record the existing row/quantity from getShoppingSettings, then restore it after this set operation.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setShoppingListEntry --setting set:potion --value "PACKAGE_CODE_FROM_SNAPSHOT|10"
# Reapply the original setting value after recording it from getShoppingSettings.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setShoppingSetting --setting repairGear --value false
# Only on a disposable profile, after recording original values from the Lure/Trade snapshots.
# This saves the current position as Lure center without moving the character; restore the original center from the UI afterward.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setLureCenter
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setLureSetting --setting useNormalAttack --value false
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setLureSetting --setting stayAtCenterForSeconds --value 45
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setLureSetting --setting radius --value 35
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setLureSetting --setting selectedMonsterType --value Champion
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setTradeSetting --setting buyGoods --value false
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setTradeSetting --setting buyGoodsQuantity --value 24
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setTradeSetting --setting maxTransportDistance --value 50
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setTradeSetting --setting selectedRouteListIndex --value 0
# On a disposable profile only, after recording the original trace mode/name in the old UI.
# The client prompts for one exact visible non-self player's name and does not print it afterward.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command setTradeSetting --setting tracePlayerName
# Restore each exact original boolean immediately; these commands do not run the botbase or a trade.
```

Expected: Lure and Trade show persisted safe scalar summaries but never script/route paths or trace target names; Alchemy reports its current engine and bounded non-item-specific configuration only, with no item identities/slots or actions; statistics show current character counters and saved filter flags plus only fresh cached per-hour/session-gain values (character matched, at most 10 seconds old; the bridge query itself does not run calculators); multi-character reports a bounded sanitized roster/process/IPC snapshot plus safe saved profile settings without account names, notes, IDs, or configuration paths; server information is only this process's current server; Command Center reports its enable flag and five configured mappings; its typed action command accepts only start, stop, show, area, or buff, with an optional 5-100 radius only for area, and never evaluates caller-supplied command text. Area/buff require a connected, loaded character and stopped bot, and test the saved training-area/current-configured-buff behavior; never run buff against a normal character. Python reports saved enabled plugin names but does not claim runtime state; recent logs contain at most 100 bridge-observed messages with level/timestamp. `searchItems` accepts a 2-64 character literal query plus fixed category, degree-range, gender, and rare-only filters; it returns at most 50 reference-data matches sorted by code name with a `hasMore` indicator, and does not read or mutate character inventory. Valid categories are `all`, `equipment`, `weapon`, `armor`, `accessory`, `shield`, `stackable`, `quest`, `alchemy`, `ammo`, and `trading`; degree bounds are 0-15, and gender is `any` (the default), `neutral`, `male`, or `female`. `getPickupSettings` reports persisted pickup toggles and up to 512 sorted filter code names with their character-only flags. `getShoppingSettings` reports safe saved toggles, bounded sell/store filter codes, category counts, and up to 128 saved purchase code/quantity rows per old-window group with a `hasMore` flag; malformed entries are redacted, and no shop behavior executes. `setPickupSetting` accepts only a fixed boolean allowlist and requires a loaded character with the bot stopped; record the original `pickupGold` value from the snapshot, then restore that exact value immediately after the check. `setPickupFilter` accepts only `add`, `addCharacter`, or `remove`; `setShoppingFilter` accepts only `addSell`, `removeSell`, `addStore`, or `removeStore`. These filter commands require an existing reference item code and a stopped bot, save the rule, and do not execute item disposition. `setShoppingListEntry` accepts only `add`, `set`, or `remove` in `setting` with one of the five fixed old-window shop groups; it validates the exact package and group, requires a loaded character with bot/shop manager stopped, and changes saved quantities only. `setShoppingSetting` accepts only four fixed booleans and the same stopped-bot precondition. `setLureSetting` accepts fixed saved booleans, six bounded integers (`stayAtCenterForSeconds` 1–100, `numPartyMemberDead` 1–8, `numPartyMember` 1–8, `numMonsterType` 0–100, `numPartyMembersOnSpot` 1–8, `radius` 0–100), and `selectedMonsterType` from the exact visible rarity choices; `setTradeSetting` accepts its documented saved boolean allowlist, bounded integers `buyGoodsQuantity` (0–999999) and `maxTransportDistance` (1–100), plus `tracePlayerName` for one exact currently visible non-self player; that saves the name and switches to trace mode, but the name is never included in the response or snapshot. Both require a loaded character with the bot stopped, save through PlayerConfig, and refresh only their existing controls; record and restore the exact original target/mode through the old UI after testing. `setLureCenter` saves the connected living character's current position while the bot is stopped, preserves radius/active state, and does not move; record and restore the original center using the old UI. These commands configure future behavior only and do not execute a lure run, route, attack, transaction, or item use. Run filter mutations only on a disposable profile, record the original entries, and restore them before continuing. If values are unavailable, preserve `statusKnown` and do not interpret a missing optional value as an action result. `getRecentLogs` reports only the current process's bounded in-memory history, never archived files.

At the Stage 6 implementation snapshot there were no Stage 6 mutation commands. The final Stage 7 checkpoint keeps the fixed safe operations gated and records user-directed deferrals in `PLAN.md` and `COVERAGE.md`; do not treat the deferred route/script or Alchemy paths as implemented. Do not remotely execute arbitrary Command Center text, Python code, or arbitrary user commands. Optional disposable-session sell/drop/use checks are last in the final manual checklist with explicit item/gold pre/post-state captures; Trade/Alchemy execution remains Deferred by me and is not tested. The bridge suite uses fake runtime/snapshot collaborators and a synthetic log event; no live Lure, Trade, Alchemy, multi-character child process, Python plugin, login-server list, or archived log file is touched in CI.

## Stage 7 safe slice: chat receive and confirmed Global send

The bridge forwards the old Chat window's `OnMessageReceived` event as a bounded `chatReceived` event (`message`, `sender`, and `chatType`) and exposes `sendChat` for bounded, rate-limited non-global channels. `prepareGlobalChat` / `sendGlobalChat` require a connected living character with the bot stopped and bind the hidden message hash and current normal global-scroll item slot/fingerprint to a 30-second, one-use confirmation. The execute request rereads state and sends one packet only; mismatched, stale, expired, or replayed IDs are refused and never retried. Pipe fake-state tests verify message mismatch, item-state changes, replay, and response non-echo. The bridge does not persist or log chat content; Stage 7 is closed for this checkpoint with user-directed deferred work listed in `PLAN.md` and `COVERAGE.md`.

Run these live commands only as part of the final Windows checklist above, with a disposable test session. The test client reads chat text interactively with terminal echo disabled, so it is not placed in the process command line or printed to test output.

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --scenario watch-chat
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command sendChat
# Final disposable-session segment only: global chat consumes exactly one normal global scroll.
# The first command prompts for a hidden message and returns a one-use confirmation ID.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command prepareGlobalChat
# Enter the returned ID at this prompt, then re-enter the exact same message at the hidden prompt.
$confirmationId = Read-Host "Confirmation ID"
# Never retry this execute command if its outcome is uncertain.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command sendGlobalChat --value $confirmationId
```

Expected: the watcher prints only a generic event-received status within 60 seconds (no sender or message content); the interactive sender prompts for a supported type, recipient when private, and hidden message, then prints only accepted/rejected status. The server permits at most one send per second and does not retry. Before the final global-chat action, record the normal scroll's exact bag slot/count; after prepare, confirm only the matching one-use ID; after execute, verify one scroll was consumed and the message appeared once. Do not retry if the response is uncertain. Do not redirect terminal output to a file, paste private chat, or capture it in logs.

## Prior reversible bot controls (retained work; not authoritative Stage 5)

Use a disposable character/profile with an already selected botbase and stand in a safe area. Starting the bot may move, attack, or consume configured potions; do not run this sequence in a valuable or crowded session.

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command startBot
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command pauseBot
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command resumeBot
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command stopBot
```

Expected: all control responses succeed; `getStatus` reports `botPaused: true` between pause and resume, then `false`; stop leaves `botRunning: false`. If the botbase is not safe to run, skip this entire sequence and record it as not run.

## Client/session controls (only with a disposable test session)

Check state before each action and after its asynchronous state transition. These fixed session commands acknowledge acceptance; `clientState` / `getSessionStatus` provide follow-up state, so do not treat an acknowledgement alone as proof that the game operation completed.

```powershell
# Show/hide the game client, then leave it visible again.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command showClient
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command hideClient
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command showClient
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getSessionStatus

# Start a game client only if the test profile has no active client.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command startClient
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getSessionStatus

# Use only in the intended test flow; clientless transitions can change/disconnect the active session.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command startClientless
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getSessionStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command switchToClientless
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getSessionStatus

# Login uses only the locally selected saved account; no credentials are passed to this command.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command startLogin
# If prompted by the real login flow, use the local CAPTCHA dialog. For email confirmation:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --scenario pending-prompt
# Copy only the redacted prompt ID printed above; enter the email code in the hidden interactive prompt.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command submitPromptResponse
# Select only a character explicitly available in the current server character list.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command selectCharacter
```

Expected: each command returns a response with the matching command and success/failure result; session state events/snapshots reflect the resulting state. `submitPromptResponse` asks for the prompt ID and reads the email code without echo. It requires a real terminal and a currently pending email-code prompt; do not place codes in command arguments, shell history, screenshots, or logs. CAPTCHA remains local. `selectCharacter` prompts for a name and the bridge accepts only a current allowlisted character.

## Potentially disruptive actions — run last

**Warning: disconnecting can end the current game session and lose unsaved progress or items.** Only use the disposable test character after all earlier checks, and only when it is safe to disconnect.

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command disconnect
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getSessionStatus
```

Expected: the disconnect is accepted only when the General/session guards allow it, then `clientState` / `getSessionStatus` show the disconnected state. If not safe to lose the current session, skip this step and record it as not run.

## Implemented destructive checks for the final checklist

The following commands are implemented and CI-gated; they are optional local checks in the final destructive section above, not deferred implementation. Run only on disposable state with a stopped bot and observable before/after state; each execute request is one-shot and must never be retried after an uncertain response. The deferred Alchemy, Lure/Trade route/script, pet-item, dismantle, repair, and other unimplemented destructive operations have no bridge action command and must not be attempted through another route.

For party kick, use only a disposable test party where removal is safe. Confirm the current character is party leader and the exact target name appears once in `getPartyStatus`; then prepare and execute once:

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getPartyStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command preparePartyKick --setting "<exact-party-member-name>"
# Copy confirmationId from the prepare response; do not reuse it.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command kickPartyMember --setting "<same-exact-party-member-name>" --value "<confirmation-id>"
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getPartyStatus
```

Expected: prepare is rejected unless connected, stopped, and leader; execution succeeds once only if the party roster is unchanged and the member is still present. A lost or uncertain response is treated as consumed; do not repeat.

For stat points, use only a disposable character with one point available, record the current STR/INT and unspent-point values, and allocate at most one point per confirmation. This is destructive and belongs at the end of the final checklist:

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command prepareStatPoint --setting strength
# Copy confirmationId from the prepare response; execute exactly once.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command spendStatPoint --setting strength --value "<confirmation-id>"
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getStatus
```

Expected: one STR point is consumed and STR increases once, only if the connected character's level, available points, STR/INT values, and stopped-bot state remain unchanged. Use `intelligence` instead only if that is the intended allocation. Never retry after an uncertain response.

Profile-list deletion (only an unselected disposable profile; its user data is retained, but its profile-list entry is removed):

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getProfileStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command prepareProfileDelete --profile-name '<disposable-profile-name>'
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command deleteProfile --profile-name '<same-profile-name>' --value '<confirmation-id>'
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getProfileStatus
```

For item drop, use only an expendable disposable stack that is safe to lose, inspect `getInventory` before and after, and keep it at the very end of the destructive checks:

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getInventory
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command prepareItemDrop --setting "<slot>"
# Copy confirmationId from the prepare response; this drops the whole stack, not a partial quantity.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command dropItem --setting "<same-slot>" --value "<confirmation-id>"
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getInventory
```

Expected: only that exact full stack disappears if the slot/item/quantity/current properties are unchanged and the old item record allows dropping. Never retry after an uncertain response.

For plain item use, choose only a disposable, safe-to-consume item on a disposable character and inspect the exact slot/amount before and after. Run this after all other actions:

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getInventory
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command prepareItemUse --setting "<slot>"
# Copy confirmationId from the prepare response; execute exactly once.
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command useItem --setting "<same-slot>" --value "<confirmation-id>"
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getInventory
```

Expected: one plain use request is sent only while the exact item/stack/client state remains unchanged; do not retry when the response is uncertain. Target-item and pet-item use remain UI-only.

Any future bridge operation that sells, drops, trades, or performs alchemy on items or spends gold must appear **after all other checks** in a separate, explicit disposable-inventory test section with a warning and observable pre/post inventory and gold checks. No such destructive command should be run against valuable items or a normal account. Later stages must document exact commands and expected state before live validation.

## Stage completion record

For each stage, append the commit, existing files modified, CI run link/ID, and any locally skipped tests with reason. Live tests are performed once after Stage 7; record actual results and leave unrun risky checks clearly marked as skipped.


For the Stage 7 confirmed sell route, use only an unwanted full stack on a disposable character, with a currently selected NPC visible in range. Inspect `getInventory` and selected target before preparation; preparation itself does not sell anything.

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command prepareItemSell --setting "<bag-slot>"
# Review action, slot, quantity, and short-lived confirmation ID; then use it once:
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command sellItem --setting "<same-slot>" --value "<confirmation-id>"
```

Expected: only the entire confirmed stack is sent to the exact selected NPC state; no retry if the response is uncertain. Verify the resulting inventory and gold in the client. Never test with wanted items or a normal character. Keep all item disposition checks at the end of the final local checklist, in its documented order.

NPC item purchase is **not testable through the bridge** and has no command: the verified legacy request carries a shop tab/slot, quantity, and NPC ID, but the legacy reference/UI model provides no exact price quote before dispatch. Stage 7 therefore records purchase as Blocked instead of accepting an unpriced confirmation. Do not try to buy an item through any alternate bridge command or run a purchase against a live account.
