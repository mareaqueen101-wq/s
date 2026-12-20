# Bot Manager Deep Audit — Findings & Fixes

> Produced during the Phase 1–4 inspection of the Bot Manager feature (manager service,
> configuration window, runtimes, IPC, persistence). Each entry lists the root cause,
> the impact, and the fix implemented.

## Architecture summary (for reference)

- `Kernel.Initialize()` creates `BotManager` over `Configurations/BotManager.json` +
  `Configurations/Characters/<id>.json` (single source of truth for managed characters).
- `BotManager` owns one `BotInstance` per profile; each instance is backed by either
  `LocalBotRuntime` (AttachCurrent) or `ProcessBotRuntime` (child OasisBot.exe + Named Pipe IPC).
- The configuration window (`CharacterConfigDialog`, opened from `BotManagerForm`) edits a
  deep clone of the isolated `CharacterConfiguration` and hands it back via
  `ResultConfiguration`; `BotManagerForm` persists it through `BotManager.SaveConfiguration`.
- Persistence writes three places: isolated JSON, the legacy `User/<Profile>/<Server>_<Char>.json`
  mirror (what child processes load), and — for the currently logged-in character — the live
  `PlayerConfig` of this process.

## Problems discovered and fixed

### 1. Live session vs. isolated configuration drift (three-state inconsistency)
- **Root cause:** The original OasisBot UI (main `ConfigDialog`, plugin windows, party/inventory
  toggles) writes only `PlayerConfig` (memory + legacy `User/...` file). Nothing ever copied those
  values back into `Configurations/Characters/<id>.json`, and `RegisterCurrentCharacter` ignored its
  `currentSettings` argument for characters that already existed in the manifest.
- **Impact:** Opening Bot Manager → Configure showed stale values; saving pushed stale values over
  the user's newer edits (both into the legacy file and into the running bot via
  `PlayerConfig.ApplyProfile`). Start/Restart of an AttachCurrent instance could likewise revert
  the live session to old settings.
- **Fix:** `BotManager.SyncConfigurationFromLiveSession()` mirrors `PlayerConfig.Profile` into the
  isolated configuration whenever the requested character is the live session's AttachCurrent
  character (name + server + profile all match). It is invoked from `GetConfiguration()` (the read
  path used by Configure, Start, Restart and Copy-Cfg) and from `RegisterCurrentCharacter()` at
  login. Writes are skipped when the JSON already matches, so nothing churns.

### 2. Save success was reported before the running instance had the new settings
- **Root cause:** `BotManager.SaveConfiguration` fired the IPC `reload_config` for active child
  instances as a fire-and-forget task; the UI immediately reported "Saved isolated configuration".
- **Impact:** A failed reload (IPC timeout, rejected ack) was only visible in the per-character log;
  the status bar claimed success regardless.
- **Fix:** Added `BotManager.SaveConfigurationAsync()` returning a `CharacterConfigSaveOutcome`
  (persist result + `ReloadAttempted`/`ReloadSucceeded` + `AppliedToLiveSession`). The sync
  `SaveConfiguration` keeps its exact previous behaviour for batch callers, now sharing the same
  `PersistConfiguration` core. `BotManagerForm.ConfigureSelectedCharacter` runs the save through
  `RunBusyAsync`, disables the action buttons while saving, and reports one of three honest
  outcomes: applied to running instance / applied to live session / applies on next start — and a
  real error dialog when the push to the running instance fails.

### 3. Training "Areas" editor could resurrect, drop, or cross-overwrite areas on Save
- **Root cause:** Three conflicting writers for `TrainingConfig.Areas`:
  1. `OnSaveClick` wrote the primary-tab fields into `training.Areas[clamp(training.Index)]`
     (wrong index once the Areas list selection differs from `training.Index`);
  2. `SaveAdvancedConfig` replaced `training.Areas` from `_trainingAreas` only when non-empty;
  3. `RemoveSelectedArea` never refreshed the primary-tab controls, so the removed area's values
     stayed in the editor and were committed into whichever area became active — and removing the
     last area resurrected it on Save (the empty-list branch re-added it from the stale name field).
- **Impact:** Silent data loss / impossible deletion of training areas through the UI.
- **Fix:** Removed the duplicate writer in `OnSaveClick`; `SaveAdvancedConfig` now always applies
  `_trainingAreas` (empty list clears the stored areas and resets `Index`); `RemoveSelectedArea`
  reloads the primary-tab fields from the new active area (or clears them) and re-syncs the list
  selection.

### 4. Cancel did not distinguish saved from unsaved changes
- **Root cause:** No dirty tracking; Cancel/Escape/Alt+F4 discarded edits silently.
- **Fix:** Generic dirty tracking hooked after `LoadFromConfig` (TextBox.CheckedChanged/TextChanged,
  CheckBox.CheckedChanged, NumUpDown.ValueChanged, config ComboBoxes, plus explicit `MarkDirty()`
  for editor-state mutations that do not touch a hooked control: skill-matrix, areas, route lists,
  buff members). The header shows "Unsaved changes" while dirty, and closing with anything other
  than Save prompts "Discard unsaved configuration changes?" (No keeps the window open). Programmatic
  member-list field fills are suppressed so merely browsing never reports a false dirty state.

### 5. Wrong server metadata silently disconnected configuration from the runtime
- **Root cause:** `CharacterConfigStore.SyncToLegacyPlayerConfig` targets
  `User/<Profile>/<profile.ServerName>_<Char>.json`, but the child process loads
  `User/<Profile>/<game.JoinedServer>_<Char>.json`. `profile.ServerName` is user-typed metadata
  (manual Add Character) or `"Unknown"` (legacy imports without `_` in the file name), while the
  account's autologin data decides the real server.
- **Impact:** The child silently loaded default settings — the Bot Manager configuration never
  reached the running bot, with no error anywhere.
- **Fix:** `BotRuntimePollResult` now carries the telemetry `ServerName`. `BotInstance.ApplyPoll`
  detects a mismatch, corrects the profile's server in memory and raises `ProfileMetadataChanged`;
  `BotManager` persists the corrected manifest entry, re-syncs the legacy configuration under the
  real server name, pushes `reload_config` to the running child, and logs the correction into the
  character log. UI list then shows the real server.

## Independent Review (Round 2)

An adversarial re-review of the five fixes found five additional issues, all fixed:

1. **Fake success on rejected reload.** `SaveConfigurationAsync` derived `Success` only from
   error-message emptiness, so a runtime returning `Fail(..., "")` reported success while
   `ReloadSucceeded=false`. Success is now `!reloadAttempted || reloadSucceeded`, and
   `BotInstance.ReloadConfigAsync` normalizes every failure to a non-empty reason.
2. **Reload raced lifecycle transitions.** `ReloadConfigAsync` bypassed `_lifecycleLock`, so a
   save-time reload could interleave with start (process spawn/IPC handshake) or stop. Reloads
   now take the lifecycle lock around the runtime call (ApplyPoll stays outside it).
3. **Save during start/restart could be lost to the in-flight start.** The start consumed a
   configuration read from before the save, and a save landing in the stop gap skipped the
   reload entirely. `StartInstanceAsync`/`RestartInstanceAsync` now run
   `ReconcileStartedConfigurationAsync`: after a successful start they compare the store to the
   started configuration and push a reload when they diverged.
4. **Sync/save interleaving on the file layer.** Live-session sync, user saves, and telemetry
   corrections each did unguarded load-then-write pairs on the isolated/legacy files; a
   correction could re-write the legacy mirror with pre-save data. All three now share the leaf
   `_configWriteLock` (manifest/lifecycle locks are always released first — no ordering cycle).
5. **Batch apply hid reload failures.** `ApplyConfigurationToManyAsync` awaited nothing and
   reported "succeeded" while reload failures went only to the character log. It now awaits
   `SaveConfigurationAsync` per target and returns `Fail("Saved, but the configuration reload
   failed: ...")` for failed pushes.

New suite `tests/RSBot.Core.Tests/MultiCharPhase5Tests.cs` (12 tests, `[Collection("GlobalConfigIsolation")]`):
consecutive saves; save while stopping / restarting / starting (deterministic delay windows);
reload failure with empty and with real messages; batch reload-failure reporting; character
switching sync isolation; server metadata correction end-to-end (manifest + legacy re-sync +
fresh-manager reload) plus the cross-character guard; null-configuration/null-settings inputs;
live-sync strict no-op without a session.

Verified by analysis (not automatable without an OasisBot project reference, which AGENTS.md
forbids adding without explicit confirmation): dialog cancel-with/without-editing prompts,
dirty-tracking gating, areas editor single-writer semantics, and dialog reopen-after-failed-save
(store persists regardless of reload outcome — covered at BotManager level).

## Verification (completed)

- The local sandbox has no .NET SDK and no NuGet access (Linux; allowed hosts exclude Microsoft
  / dotnet feeds), so build/tests/format run through the repository's `Windows Build & Validation`
  workflow (`arena/**` push): csharpier check → Debug+Release x86 build → `RSBot.Core.Tests` suite.
- **Final CI run [50557793309](https://github.com/mareaqueen101-wq/s/actions/runs/50557793309)
  on `arena/2976d879-s` — all gates green**:
  - CSharpier format check: passed
  - Build Debug (x86 + native Win32): passed
  - Build Release (x86 + native Win32): passed
  - Core unit and regression tests (x86): **193 total, 193 succeeded, 0 failed, 0 skipped**
    (181 pre-existing + 12 new Phase5 reliability tests)
  - Plugin/bot load validation: Passed (bots=7, plugins=21)
- Earlier runs caught and fixed real issues: two CSharpier diffs (wrapped object initializer;
  Phase5 test layout), `CS0104` ambiguity for `Action` (`RSBot.Core.Objects.Action` vs
  `System.Action`) — all resolved in follow-up commits.
- Not verifiable in this environment: live UI behavior against a real Silkroad server (Windows
  desktop + game client required). Manual checks are listed in `docs/ui-validation-checklist.md`
  and `docs/phase4-live-validation.md`.
