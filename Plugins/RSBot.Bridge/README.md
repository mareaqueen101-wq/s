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
- `startBot` — runs the same connection, bot, and character guards as the main Start/Stop button, in the same order. It is idempotent: an already-running bot is unchanged and produces no button side effects.
- `stopBot` — uses the same guards and is idempotent. On a real transition, the localized `StopingBot` notification is posted before `Bot.Stop()`, then the localized `Ready` status is posted after a successful stop.

Every command gets a `type: "response"`, matching `requestId`, and `success` flag. Errors identify the reason. UI translation and log/status publication are posted asynchronously to the UI context with a two-second timeout; when unavailable, the bridge uses English fallback text and includes a warning in the response/log. Bot lifecycle calls run on one serialized background worker, not on the UI or game packet thread.

Authenticated connections receive periodic `status` and `characterStats` events (including initial snapshots), plus updates from existing bot, character, HP/MP, and log events where available. A slow connection has a bounded event queue; old updates are dropped rather than blocking OasisBot. Writes time out and the pipe is reopened for the next client after a disconnect.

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
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --scenario disconnect-during-updates
dotnet run --project tests\RSBot.Bridge.TestClient -- --pid <OasisBot-process-id> --command getStatus
```

`wrong-token` checks generic rejection, `unknown-command` checks an explicit command error, `oversized` sends a frame above the limit and expects a protocol error, `status-events` checks the initial status and character-stat snapshots plus a successful `getStatus`, and `disconnect-during-updates` disconnects after receiving updates and reconnects to confirm the server remains usable. `startBot` and `stopBot` are also available with `--command`; use them only in a safe test session.

The Windows Actions workflow runs `tests/RSBot.Bridge.Tests` against the real named-pipe server and production EventManager adapter, using a fake runtime/UI collaborator for game state and side effects. These are CI integration tests, not tests in a running game. They cover command framing, authentication, size limits, command validation, response delivery, snapshots/events, lifecycle outcomes, repeat requests, and reconnect. Cross-user access denial cannot be verified by the same-user CI process.

## Lifecycle

The plugin interface has no dynamic unload callback. The bridge unsubscribes its event handlers, cancels pipe workers, closes the pipe, and removes its manifest on `AppDomain.ProcessExit`.
