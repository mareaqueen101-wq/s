# Bridge local Windows test checklist

This checklist is for the **single live Windows validation pass after Stage 6**. Until then, use GitHub Actions for formatting, Debug/Release builds, Core tests, and the named-pipe bridge suite; do not run the live sequence stage-by-stage. Use a disposable/local test profile and a safe game session. The test client reads the protected manifest; never copy or display its token.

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

## Stage 4 read-only feature snapshots

These reads are safe to repeat and do not perform game actions:

```powershell
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getInventory
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getPartyStatus
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid $oasisPid --command getQuestStatus
```

Expected: each returns `success: true` with a credential-free, read-only snapshot. Inventory returns gold/slot counts and item IDs/quantities; party returns membership and member summaries; quests returns active/completed IDs and objective metadata. Missing game state is reported in the snapshot, not interpreted as a successful action. No item, quest, or party mutation is performed.

## Stage 5 reversible bot controls (safe test area only)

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

## Deferred high-risk actions

Any future bridge operation that sells, drops, trades, or performs alchemy on items or spends gold must appear **after all other checks** in a separate, explicit disposable-inventory test section with a warning and observable pre/post inventory and gold checks. No such destructive command should be run against valuable items or a normal account. Later stages must document exact commands and expected state before live validation.

## Stage completion record

For each stage, append the commit, existing files modified, CI run link/ID, and any locally skipped tests with reason. Live tests are performed once after Stage 6; record actual results and leave unrun risky checks clearly marked as skipped.
