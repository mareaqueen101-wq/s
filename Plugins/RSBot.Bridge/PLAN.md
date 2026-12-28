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

### Stage 7 — Close the whole-bot audit gaps

Use the user's approved old-window behavior as the scope. Inventory the actual old-window features and close the remaining Stage 3–6 gaps as well as the items already called "just not done yet"; do not silently narrow this stage. Preserve every existing UI path and its validation/save/apply semantics. The approved surface includes:

- Chat send and receive; party actions; quest abandon.
- Item use, move, drop, sell, buy, repair, plus pickup/shop filters.
- Stat points, skill casting, map movement, and targeting.
- Trade, Lure, and Alchemy setup and execution.
- Multi-character profiles and start/stop.
- Fixed, typed Command Center commands (never free-form remote command execution).
- Any remaining old-window actions in the audited areas needed to make `COVERAGE.md` accurate and complete.

Order implementation as small independently reviewable commits, progressing from read-only/status and reversible settings to non-destructive actions, then irreversible/item-losing behavior last. At each increment, update coverage, test-client support, and `TESTING.md`; run and pass the required Windows Actions gate for that commit before advancing. Each commit must report the commit/SHA, all changed files, CI run/results, coverage/omissions, and checks not run. Do not run live-session tests before the complete Stage 7 implementation, documentation, Actions gates, final audit, and final local checklist are finished.

#### Stage 7 security and behavior requirements

- Destructive or irreversible actions—including drop, sell, fusion, quest abandon, spending stat points, party kick, and delete—must use a two-step confirmation. The prepare step returns a short-lived, one-use confirmation ID bound to the exact action, target/item identity, quantity, and relevant current-state fingerprint. The execute step re-reads game state and rejects expired, reused, mismatched, or stale confirmations; state changes invalidate the ID. Consume the ID atomically before dispatch so concurrent or repeated requests cannot execute twice. Never automatically retry or repeat these actions, including after a timeout or uncertain response.
- Validate every item, entity, character, quest, party member, map coordinate, skill, shop operation, and other target against current game state immediately before dispatch. Use bounded inputs and explicit state preconditions; never treat caller-supplied names/IDs alone as proof that a target is still valid.
- Rate-limit chat sends; enforce the old-window message type/recipient rules and bounded text. Do not put chat contents in bridge logs, diagnostics, errors, test output, or persisted history. Receive only the old-window-visible message fields and apply bounded event delivery.
- Do not send saved passwords or proxy credentials; do not transport CAPTCHA challenges/responses. Do not expose arbitrary Python evaluation, arbitrary text commands, shell, filesystem, or generic packet execution. Command Center exposure must be a fixed typed allowlist with per-command validation, not its text parser or arbitrary chat-command forwarding.
- CI must use fake runtime/game collaborators and prove safe behavior without a live character/account/server. Tests must cover success, invalid input, stale targets, wrong state, failed dispatch, replay/retry/concurrency, confirmation expiry/one-use, rate limits, secret non-exposure, and regressions as applicable.

#### Stage 7 ordered work packages

1. Re-audit all 24 grouped areas against the old window and correct the whole-bot summary table and stale descriptions in `COVERAGE.md`; identify every remaining feature before implementation.
2. Add safe snapshots/events and remaining read-only/configuration surfaces (including chat receive without message-body logging), with tests/client/docs.
3. Add reversible and bounded interactions: chat send with rate limiting; movement/targeting and skill casting with fresh target/state validation; party join/invite/leave and quest progress; fixed typed Command Center commands; Lure/Trade/Alchemy setup; multi-character profile/status/start/stop operations with explicit per-target selection.
4. Add inventory and shop actions that are not item-losing, including use/move/buy/repair and pickup/shop filter configuration. Keep state validation and old-window semantics; classify any action that can consume or replace an item as destructive when warranted.
5. Add item-losing/irreversible actions last: drop, sell, fusion, quest abandon, stat-point spending, party kick, profile deletion, and any equivalent old-window operations. Implement the confirmation protocol and tests before exposing each action.
6. Update one final Windows local checklist with safe ordering, disposable profile/character requirements, explicit pre/post-state checks, and strong warnings for irreversible actions. Do not execute that live checklist during Stage 7.
7. Run a new whole-bot audit over the same 24 grouped areas. Every row must reflect implemented command/event and CI evidence, or a precise remaining reason; report totals and all omissions. Stage 7 is not complete until that audit and all required Windows Actions gates pass.

## Definition of done for every stage

- Every feature in the stage's old-window areas is listed in `Plugins/RSBot.Bridge/COVERAGE.md`, with its bridge command/event or the reason it is missing. Do not silently narrow the stage.
- Settings changes are validated, saved, and applied the way the old window applies them.
- Every added command is available in the bridge test client and documented in `Plugins/RSBot.Bridge/TESTING.md` with exact Windows commands, expected outcomes, and safe ordering.
- Tests cover success, invalid input, wrong state, failure, repeated requests, and security as applicable; all prior tests continue to pass in GitHub Actions.
- Before advancing, the required GitHub Actions gate passes pinned CSharpier formatting, Debug and Release builds, Core tests, and all bridge tests. Use the repository-pinned CSharpier. No temporary formatter-recovery workflow instrumentation.
- Each stage's implementation and documentation are in its own commit. Report the stage, commit, every existing file changed (for regression tracing), CI run, coverage, omissions/reasons, and checks not run.
- Preserve existing window behavior. Record changes to existing files for live-failure tracing.
- Do not run live-session tests until all of Stage 7 is finished, including its final audit and checklist. Keep a single final local Windows checklist; place risky sell/drop/trade/alchemy and other irreversible checks last with explicit warnings and pre/post-state checks. Stage 7 implementation and CI must not execute that checklist.
- For Stage 7, commit small increments and pass the required Windows Actions gate for each before advancing. An incomplete increment or a passing build does not establish feature completion.
- If an operation is blocked or unsafe, document it and its reason in `COVERAGE.md` and continue independent work. Do not wait for permission to do a large refactor, add a package, or make a security decision; do not silently remove approved scope.

## Existing work that does not satisfy these stages by itself

The earlier work titled “Stage 3” (test-client session controls), “Stage 4” (read-only inventory/party/quest snapshots), and “Stage 5” (pause/resume controls) remains in the repository and must be preserved. Those labels were based on a different plan and do not mark the corresponding stages in this plan complete. Reassess and extend the existing snapshots/actions as needed under the authoritative Stage 5 scope.
