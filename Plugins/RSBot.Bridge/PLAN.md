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

#### Stage 7 ordered work packages and live checklist

Keep this checklist current in every Stage 7 increment. `Done` means code/docs/tests exist and that increment's Windows Actions gate passed; a plan entry or a successful build alone is not completion. Do not mark the final audit done until every implementation item is Done or a specific, approved policy boundary is recorded as Blocked and no item remains Open.

1. **Non-destructive reads, filters, and settings — OPEN (in progress).** Close remaining read-only/configuration gaps from the 24-area inventory: remaining Training/Skills/Protection and Lure/Trade/Alchemy setup; full safe logs; Command Center typed mapping/configuration; and other old-window read/settings features. Statistics live rates and session gains are now read from a bounded character-bound cache published by the normal Statistics-window refresh. Bounded item search now includes fixed category, degree, gender, and rarity filters. Pickup plus sell/store filters are now implemented as stopped-bot settings only. Completed pickup toggles/filter snapshot plus safe pickup boolean/filter mutations; these require a stopped bot, validate filter code names against loaded reference data, and save persisted settings. A shopping settings snapshot now also includes bounded saved purchase code/quantity rows per old-window group; shop execution remains open for the later action packages. Chat receive and the other bounded snapshots are already implemented. Preserve redaction, target/state validation, and old-window save/apply behavior.
2. **Reversible actions — OPEN (chat safe subset done).** Complete party invite/join/leave and reversible party settings; targeting, movement, skill casting, quest tracking/progress, fixed typed Command Center commands, and multi-character profile selection/start/stop with explicit per-target choices. Chat send/receive exists for bounded non-global channels with one-per-second rate limiting; verify any remaining old-window channel/recipient behavior. Every target must be freshly resolved against game state. Do not test against a live session.
3. **Trade and Lure setup/execution — OPEN.** Add only fixed old-window operations with fresh state checks and bounded parameters. Do not advance to item-losing actions until these pass their own commit gates and test/documentation updates. Alchemy setup/configuration may be read/set in package 1; Alchemy execution is reserved for the destructive package below.
4. **Two-step confirmation protocol — OPEN; must pass before any destructive action is exposed.** Implement and test short-lived one-use IDs bound to action, exact target/item and quantity, plus a current-state fingerprint. Reject stale/mismatched/expired/replayed IDs and concurrent duplicate use; consume atomically before dispatch. No automatic retry/repeat. Include expiry, state-change, quantity-change, replay, concurrency, failure, and non-echo tests.
5. **Destructive/item-losing actions — OPEN; implement last and only using the verified protocol.** Quest abandon, party kick, stat points, item drop/sell/buy and any item-consuming use, Global chat item consumption, profile delete, Alchemy fusion/enhance/material use, and any other irreversible old-window action. Validate current state immediately before dispatch. No live or real-account checks.
6. **Final Windows checklist — OPEN.** One consolidated disposable-profile/character checklist, safe ordering, exact commands and expected results, warnings, and observable pre/post-state checks. Place irreversible/item-losing actions last. Do not execute it during Stage 7.
7. **Final whole-bot audit — OPEN and gated on zero Open items.** Audit the same 24 grouped areas against the old window; every row needs an implemented command/event plus CI evidence or a precise approved Blocked reason. Report totals and omissions. Run this only after items 1–6 have no Open work and all required Windows Actions gates pass.

#### Stage 7 checklist

- [x] **DONE — Stage 7 plan, corrected 24-area in-progress table, and initial gap inventory.** Current in-progress count: 3 Implemented / 20 Partial / 1 Not implemented. This is not the final audit. Commit `88518f6` (plan) and `3112a30` (coverage table); Windows Actions runs `52269229496` and `52270012192` passed.
- [x] **DONE — bounded chat receive and rate-limited non-global chat send**, including pipe routes, test client, docs, fake-runtime tests, and message-content redaction from test-client output. Commits `dd85527`, `885ea15` (type-name build fix), and `8375594`; the final Windows Actions gate `52272900852` passed. Global chat remains Open until its item-confirmation flow exists.
- [x] **DONE SUBSLICE — pickup and shopping settings/filter reads plus safe mutations.** `getPickupSettings` / `getShoppingSettings`, `setPickupSetting`, `setPickupFilter`, and `setShoppingFilter` are allowlisted; mutations require a loaded character and stopped bot, filter code names resolve against loaded reference data, persisted settings save and refresh the old Items window, and the filter commands never dispatch item disposition. Fake-runtime tests cover snapshots, invalid operations/items/settings, and bot/character preconditions. Commits `9f50111`, `499f355`, `2ec364a`, `aee430b`, and `d7d37a2`; passing Windows gates include `52287859476` (30 Bridge tests), `52288494918` (31), `52289125244` (32), and `52289817771` (33), with Core 184/184 each.
- [x] **DONE SUBSLICE — bounded item reference search.** `searchItems` validates a literal 2–64 character query, returns at most 50 sorted reference matches with `hasMore`, and does not access inventory. Test client, docs, and fake runtime tests cover valid/short/control-character queries. Commit `e2a95e3`; Windows gate `52290478194` passed (Core 184/184, Bridge 34/34).
- [x] **DONE SUBSLICE — fixed item category/degree/gender/rarity filters.** Added allowlisted category selectors, 0–15 degree bounds, optional gender and rare-only filters, validation/default coverage, client flags, README/TESTING guidance, and coverage updates. Commits `b38076a` and `118bc39` (the first gate exposed a missing `System.Text.Json` import; fixed in the second commit). Windows gate `52311455940` passed: Debug/Release, Core 184/184, Bridge 34/34, formatting, package audit, artifact staging.
- [x] **DONE SUBSLICE — bounded saved shopping-list snapshot.** `getShoppingSettings` now returns up to 128 validated purchase package/item code and quantity rows for each of the five old-window groups; unknown or malformed saved rows are redacted and each group reports `hasMore`. Commit `e8d7032`; Windows gate `52312465939` passed: Core 184/184, Bridge 35/35, Debug/Release, formatting, package audit, staging.
- [x] **DONE SUBSLICE — saved shopping group rows and shopping toggles.** `setShoppingListEntry` adds/sets/removes only exact current shop items in the five fixed groups, saves with rollback, rebuilds the runtime buy list, refreshes the Items view, and requires a loaded character with bot/shop manager stopped. `setShoppingSetting` applies only four fixed booleans with save rollback and the same state guards. Neither command buys, sells, or stores items. Commits `33847f3` and `cba421b`; Windows gates `52313853309` (Bridge 36/36, Core 184/184) and `52314585547` (Bridge 37/37, Core 184/184) passed with Debug/Release, formatting, package audit, and staging.
- [x] **DONE SUBSLICE — cached Statistics rates and session gains.** The Statistics window publishes its existing calculator refreshes to a bounded scalar cache; Bridge reads only a fresh (≤10 second), character-matched snapshot and never calls calculators or advances their state. Cache invalidates on character load and Statistics view initialization. Commits `9ffe29c` and `94ce2e7` (the first gate exposed test assertions using PascalCase instead of the protocol's camelCase); Windows gate `52332077760` passed: Debug/Release, Core 184/184, Bridge 38/38, formatting, package audit, and staging. Reset remains unavailable.
- [x] **DONE SUBSLICE — managed multi-character profile/configuration and status read.** `getMultiCharacterStatus` now caps runtime/profile rows at 128 with `hasMore`, exposes safe bounded profile/restart metadata and curated protection/training/skill summaries, sanitizes display text, and omits IDs, account names, notes, paths, training-area details, and arbitrary config text. Commit `a115b73` plus compile fix `4c350a2`; Windows gate `52334014234` passed: Debug/Release, Core 184/184, Bridge 39/39, formatting, package audit, artifact staging.
- [x] **DONE SUBSLICE — bounded training/avoidance read hardening.** Replaced raw training/area/avoidance serialization with whitelisted values; area and monster-rarity collections cap at 128 with truncation flags, display text and geometry are bounded, and local scripts/arbitrary selected-buff names are omitted. Commit `ff55857`; Windows gate `52335225803` passed: Debug/Release, Core 184/184, Bridge 40/40, formatting, package audit, and artifact staging.
- [x] **DONE SUBSLICE — bounded skill-configuration read.** Replaced raw `SkillConfig` serialization with a fixed safe projection; rarity keys are allowlisted, configured rarity/buff collections cap at 128, available skills cap at 512, and mastery/skill display text is bounded. Commit `550bb6d`; Windows gate `52336219061` passed: Debug/Release, Core 184/184, Bridge 41/41, formatting, package audit, and artifact staging.
- [x] **DONE SUBSLICE — fixed protection-configuration projection.** Replaced raw ProtectionConfig serialization with a fixed property allowlist and clamps for percentage, count, point, and timeout values; added projection regression coverage and docs. Commit `b854178`; Windows gate `52337024645` passed: Debug/Release, Core 184/184, Bridge 42/42, formatting, package audit, and artifact staging.
- [ ] **OPEN SUBSLICE — stopped-bot Lure/Trade scalar settings.** Add only fixed reversible config mutations with loaded-character/stopped-bot guards, PlayerConfig save/apply behavior, UI refresh events, test-client/docs/coverage updates, and gate.
- [ ] **OPEN — Remaining non-destructive reads and settings** (work package 1).
- [ ] **OPEN — Reversible party, targeting/movement, skill-cast, quest-progress, typed Command Center, and multi-character actions** (work package 2).
- [ ] **OPEN — Trade/Lure setup and execution** (work package 3).
- [ ] **OPEN — Two-step confirmation protocol, tests, and common stale-state validation** (work package 4; must pass before destructive commands are exposed).
- [ ] **OPEN — Destructive actions: quest abandon, party kick, stat points, item drop/sell/buy and other consumption, Global chat, profile delete, Alchemy execution** (work package 5; use the verified protocol, commit and gate each small increment).
- [ ] **OPEN — Consolidated final Windows checklist** (work package 6; do not execute during Stage 7).
- [ ] **OPEN — New final audit**, run only after every other checklist item is Done and no item remains Open (work package 7).
- [ ] **BLOCKED — None identified.**

The standing forbidden boundary (saved passwords/proxy credentials, CAPTCHA transport, arbitrary Python or arbitrary text/shell/filesystem/packet execution) is not a Stage 7 implementation target. If the old-window inventory exposes a direct feature that crosses this boundary, record that precise item as Blocked and continue independent work.

**Stop conditions:** Do not stop to wait for user approval between small commits. Stop only if (1) a Windows Actions failure cannot be fixed or is demonstrably external infrastructure after reasonable retries; (2) a required behavior cannot be reconciled with the explicit safeguards or forbidden boundary after inspecting its old-window implementation; or (3) the repository/branch cannot safely accept changes on the current branch. For (1) or (2), record the exact failure/item as Blocked, keep independent work moving where possible, and do not claim Stage 7 complete. Never run live-session tests as a workaround.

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
