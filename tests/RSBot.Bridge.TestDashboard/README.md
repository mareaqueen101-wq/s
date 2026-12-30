# RSBot Bridge Test Dashboard

A local .NET 10 dashboard for the existing RSBot Bridge. It does not modify or install bridge/bot code. The helper reads the bridge's current-user manifest, keeps its pipe token server-side, and serves the page only on `127.0.0.1` with a fresh per-launch session key, exact `Host`/`Origin` checks, and no CORS permission.

## Start the ready-to-run Windows artifact

1. Start OasisBot normally and wait for its bridge manifest.
2. Download and extract the `RSBot.Bridge.TestDashboard-win-x64` artifact from the Windows Build & Validation Actions run. Do not extract it into an untrusted/shared directory.
3. Run the single executable from the extracted folder:

   ```powershell
   .\RSBot.Bridge.TestDashboard.exe
   ```

   It binds only to IPv4 loopback, opens the default browser, and prints a local URL without the random session key. Keep the console open. Select the correct process ID in the page and click **Connect**. Do not run another named-pipe bridge client at the same time; the bridge currently accepts one active client.

4. When finished, close the browser tab and press **Ctrl+C** in the helper console. This shuts down the local server and discards its in-memory state.

The artifact is a self-contained `win-x64` single-file .NET 10 application; no .NET SDK/runtime installation is needed to run it. The default browser is opened automatically. If browser launch fails, use the one-time fallback URL printed by the helper while it is still running; its fragment carries only the dashboard session key, not the bridge token.

## Run from a repository checkout

From the repository root on Windows with the .NET 10 SDK:

```powershell
dotnet run --project tests\RSBot.Bridge.TestDashboard
```

This single command starts the helper and opens the browser. Optional `-- --pid <process-id>` preselects an instance; it does not connect automatically.

## Use and safety

- The catalog is a fixed, curated mapping of `Plugins/RSBot.Bridge/TESTING.md` (not runtime Markdown parsing, so document text cannot create commands) and follows its order: connection/security, window/shutdown, client/login, settings, reversible actions, destructive actions last.
- There is no “Run all” and no free-form bridge-command field. The server accepts only its fixed catalog test IDs and their declared inputs.
- A green/accepted bridge reply is not proof of an in-game effect. For actions that need visual/state confirmation, choose Pass/Fail/Skip after checking the game. Bridge rejections show a dashboard-generated safe error code and reason; raw bridge error text is withheld because it can contain private values. Failed report rows include the safe code only. Notes are fixed safe choices; free-form notes are intentionally absent from the report.
- Destructive actions are in their own final section. Each has a prepare command that obtains the bridge's short-lived one-use confirmation; the dashboard keeps that confirmation in helper memory, then requires a separate **Execute destructive step** click. It removes the confirmation before its one dispatch. An uncertain/lost reply is **never retried**. Shutdown and disconnect are explicitly click-confirmed disruptions.
- Email codes, prompt IDs, character/profile names, item/quest identifiers, recipient fields, and chat text use masked controls where text input is required. Inputs are not placed in browser storage or exported. Chat fields, names, tokens, codes, confirmation IDs, raw replies, and event bodies are excluded/redacted from the report and live view.
- Reports include test title, Pass/Fail/Skip, and a note chosen from fixed safe options. They contain no input values, process ID, bridge token, dashboard key, raw reply, code, chat, or account/character name.
- Purchase is Blocked; Alchemy execution, Lure/Trade route/script editing or execution, and other unimplemented destructive actions remain Deferred by me. The dashboard does not register routes for them.

## Tests

`tests/RSBot.Bridge.Tests` starts the dashboard against a fake bridge client. Tests cover Host/Origin/session-key rejection, catalog-only command dispatch, safe error-code classification and export, redaction/report exclusion, uncertain replies without retry, and the prepare → explicit click → single execute/no-retry destructive flow. No live bridge, game client, account, or credentials are required.
