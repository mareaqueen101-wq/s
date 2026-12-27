# Bridge implementation plan

This is the controlling plan for the remaining bridge work. Reread this file before starting each stage. Stage numbering below is the user's authoritative numbering; earlier work that was called Stages 3–5 but implemented different feature groups is retained as useful code, but **does not count toward completion of these stages**.

## Stages

### Stage 3 — Profiles, botbase selection, General settings

Inventory every feature in these areas that exists in the old window. Expose each through fixed safe bridge commands/events, or list it in `COVERAGE.md` with the specific reason it is missing. Settings mutations must validate input, save, and apply using the old-window behavior. Every added command must be in the test client and `TESTING.md`.

### Stage 4 — Training, Skills, Protection

Read and change settings in these areas. Inventory the old-window features and account for every one in `COVERAGE.md`. Mutations must validate, save, and apply as the old window does. Add test-client and `TESTING.md` support for each command.

### Stage 5 — Inventory, Items, Party, Quests, Chat, Map

Read data and perform the actions supported by the old window. Account for every old-window feature in `COVERAGE.md` as a command/event or a reason for omission. Add test-client and `TESTING.md` support for each command. Destructive or irreversible actions require explicit safety checks and must be ordered last in the final local checklist.

### Stage 6 — Lure, Trade, Alchemy, multi-character, Statistics, Command Center, Server Information, full logs, Python plugins

Implement only fixed, safe operations. Do not expose arbitrary code execution. Account for every feature in these areas from the old window in `COVERAGE.md`, with a command/event or specific omission reason. Add test-client and `TESTING.md` support for each command.

## Definition of done for every stage

- Every feature in the stage's old-window areas is listed in `Plugins/RSBot.Bridge/COVERAGE.md`, with its bridge command/event or the reason it is missing. Do not silently narrow the stage.
- Settings changes are validated, saved, and applied the way the old window applies them.
- Every added command is available in the bridge test client and documented in `Plugins/RSBot.Bridge/TESTING.md` with exact Windows commands, expected outcomes, and safe ordering.
- Tests cover success, invalid input, wrong state, failure, repeated requests, and security as applicable; all prior tests continue to pass in GitHub Actions.
- Before advancing, the required GitHub Actions gate passes pinned CSharpier formatting, Debug and Release builds, Core tests, and all bridge tests. Use the repository-pinned CSharpier. No temporary formatter-recovery workflow instrumentation.
- Each stage's implementation and documentation are in its own commit. Report the stage, commit, every existing file changed (for regression tracing), CI run, coverage, omissions/reasons, and checks not run.
- Preserve existing window behavior. Record changes to existing files for live-failure tracing.
- Do not run live-session tests until after Stage 6. Keep a single final local Windows checklist, and place risky sell/drop/trade/alchemy checks last with explicit warnings and pre/post-state checks.
- If an operation is blocked or unsafe, document it and its reason in `COVERAGE.md` and continue independent work. Do not wait for permission to do a large refactor, add a package, or make a security decision; do not silently remove scope.

## Existing work that does not satisfy these stages by itself

The earlier work titled “Stage 3” (test-client session controls), “Stage 4” (read-only inventory/party/quest snapshots), and “Stage 5” (pause/resume controls) remains in the repository and must be preserved. Those labels were based on a different plan and do not mark the corresponding stages in this plan complete. Reassess and extend the existing snapshots/actions as needed under the authoritative Stage 5 scope.
