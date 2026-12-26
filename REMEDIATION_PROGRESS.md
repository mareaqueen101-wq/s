# REMEDIATION_PROGRESS

Source: COMPREHENSIVE_AUDIT_AND_REMEDIATION_PLAN.md (audited commit a8db439).
Branch: `arena/2976d879-s` (no new branch — session rule). Pushes allowed to this branch only (approved).
Backup ref of the pre-reset local branch: `refs/backup/arena-2976d879-pre-reset-3dd4b24` (3dd4b24).

## Approvals in force

- HEAD repaired to origin `a8db439` by mixed reset (done).
- CI: push to `arena/2976d879-s` allowed. Only `windows-build.yml` is push-triggered (contents:read; build/test/audit + artifact; no release, tag, publish or delete). `release.yml` and `clean_nightlies.yml` are workflow_dispatch only (`release.yml`'s schedule was removed in `a460958`); `docs.yml` is main-only. No force push, no merges, no manual runs.
- Test-first: a failing test is confirmed in CI before the fix. Nothing is "Fixed" until CI is green.
- SEC-02: no signing, no Authenticode enforcement. Updater is notify-only: shows the version and opens a release page of this fork (`mareaqueen101-wq/s`); never downloads or runs a file. Owner/repo is changed in one place (`ReleaseSelector.RepositoryOwner/RepositoryName`). The official project is not used.

## Status

| ID | Pri | Status | Commits | CI (green run) | Notes |
|---|---|---|---|---|---|
| SEC-01 | P0 | **Fixed; not live-verified** | de2c674 (tests), 0126997 (fix) | 51819683947 — 204/204 | DPAPI `OAS2` blob; legacy migration via temp+move; saves refused after a failed load; decrypt failures logged. See downgrade risk below. |
| SEC-02 | P0 | **Fixed; not live-verified** (UI not unit-tested; end-to-end needs a stable fork release) | a3df2aa, 2b335ff, 4fc976c (official-repo version); 8c05222 (test-first fork), fd04822 (fork fix) | 51821826163 — 226/226 (official); **51825398451 — 237/237 (fork fix, fd04822)** | Notify-only. No download, no installer execution, `Process.Start` only on a trusted fork release URL. Quiet when there is no release. Signed auto-update: **Deferred**. |
| DAT-02 | P2 | **Fixed** (by SEC-02 change) | 2b335ff | 51821826163 | `releases[0]` no longer used; highest stable version tag selected. Covered by ReleaseSelectorTests. |
| UX-02 | P3 | not touched (not in batches A–C) | — | — | Rides with DAT-02 in plan; `DateTime.Now` rate limit left as is. Open. |
| SEC-03 | P1 | **Fixed; not run (by design)** | f33b33c (test-first), 484374a (fix) | 51829029972 (test-first: 2 red as intended, plus CSharpier red on my formatting); **51829731818 — 244/244 green, CSharpier passed (484374a)** | `clean_nightlies.yml` pinned to `jay2610/delete-older-releases@727a6f47fc7e3cf1b88e817882b71d259b305098 # 1.0.0` (tag 1.0.0, verified commit). Job-level `permissions: contents: write`. Not run. See SEC-03 section. |
| SIL-02 | P1 | **Fixed; not live-verified** | 204d008 (test-first), 717bb25 (fix) | 51830458508 (test-first: 4 red, count-confirmed; one name visible); **51831303499 — 247/247 green, CSharpier passed (717bb25)** | `WithFileLock` returns bool and skips the action on timeout or mutex failure. Callers check the result. See SIL/DAT section. |
| SIL-01 | P1 | **Fixed; not live-verified** | 204d008 (test-first), 717bb25 (fix) | as SIL-02 (51831303499, 247/247) | `Config<T>.Save` returns true only when the lock was taken and the write succeeded. Failures log at Error. `PlayerConfig.Save` and `GlobalConfig.Save` do not announce success on failure. |
| DAT-01 | P1 | **Fixed; not live-verified** | 204d008 (test-first), 717bb25 (fix), c94eba8 (test-first, gap closure), bb4b212 (fix) | 51831303499 (247/247); gap closure: red 51832865533 (6 failed as intended), green 51833485600 (254/254, CSharpier passed) | Corrupt JSON: backed up and reset, as before. IO error on read is unreadable, not corrupt: no `.corrupt` backup, and saves are refused. A save after a failed read re-reads the file: `Config<T>` skips that one write; `Accounts` and the manifest merge by key; the character config refuses until a read succeeds. `ApplyProfile` does not fire the save event after a failed save. Newtonsoft `JsonException` caught by type. |
| DEF-03 | P1 | **Fixed (guards); audit NRE not reproduced**; checklist step 1 live-passed on `2548f65` | seam `335a9f7` (red, CI `51838666662`: 4 of 262 failed); fix `730a15f` (CI `51839131009`: 262/262) | 262/262 | `Area` is a struct, so the 'null Area' case is the default value. The real window is `Container.Bot` before `Register()`. See the DEF-03 / DEF-02 section. |
| DEF-02 | P1 | **Fixed (guard); not live-verified** | same commits as DEF-03 | 262/262 | Real window: `Bundles.Loop.Config` is null until `LoopBundle.Refresh()`. Guarded by `ShouldUseSpeedDrug`. |
| DEF-01 | P1 | **Fixed; not live-verified** | 0612178 (test), 55b45a6 (GetAttackers + docs), 7d74c4a + 864deb0 (test-first + test fix), 4151fca (fix) | 51823239655 (227/227, GetAttackers); 51826489642 + 864deb0 (3 red as intended); **4151fca — 242/242** | Locks on GetEntity overloads; events fired after the lock; TryGetEntities always-true documented; GetAttackers never null. |
| DEF-04 | P1 | **Fixed** (10 s window; no clearing on death or target change); live passed (checklist 4–5) | f915b0f (seam + red test), eda16be (failed: CS0102), aa8f101 (fix) | 51843002391 — 267/267 | `AttackingPlayer` expires 10 s after the last hit. See the DEF-04 section and the live-client checklist. |
| PERF-01 | P1 | **Fixed**; live passed (checklist 6–7) | e23fe1f (red), 391c228 (fix) | red 51843512793 (3 of 271 failed, named); **51844121345 — 271/271** | 1 s cooldown, non-blocking `EnterBerzerkModeAsync`, sync `EnterBerzerkMode` kept. See the PERF-01 section. |
| Finding 1 (walk toward (0,0) with no area loaded) | P1 | **Fixed**; live check passed (checklist 2–3 on `2548f65`, user report) | cd37c76 (seam, red), e7b841d (CSharpier fix to red test), 6958574 (fix) | red 51844747574 (3 of 277; benchmark flake plus 2 named); e7b841d 51845232528 (2 failed, both intended); **51845893739 — 277/277** | Resolved before release, per the open-finding rule. Code-level only; the live client must confirm. See the Finding 1 section. |
| Finding 2 (`Start` before `OnEnterGame`) | P2 | open | — | — | Record only. |
| Finding 3 (`Position.X == 0` treated as unconfigured) | P3 | open | — | — | Record only. The `IsConfigured` check adopts the same rule. |
| Finding 4 (clearing or deactivating the active area leaves the old area in use) | P2 | open | — | — | Record only. Re-checked in the rechecks section. |
| TEST-01 | P1 | **Fixed** (CI green); live passed (checklist 8) | 16926fc (rules and tests), 454b81e (`byte` fix), 35c1235 (docs), e11239a (benchmark in its own non-parallel collection) | **51901457260 — 293/293 green at e11239a** | T10: `BerzerkEntryRules` and `BuffCastRules` (16 pure tests). Bundles call the rules. No end-to-end `Invoke` test (needs a live `Player`); covered by the live checklist. |
| UX-01 / DEF-07 | P2 | **Fixed**; live check passed (batch A, user report) | 771faa2 (red), 1526195 (harness fix), c361487 (fix) | red 51909016714 (3 named); **51909535689 — 300/300** | A Start during a finishing worker waits for it to exit, then starts exactly one worker. Stop cancels a pending start and works with no botbase. See the batch A section. |
| DEF-05 | P2 | **Fixed**; live check passed (batch A, user report; the wrap itself was not observed directly) | 771faa2 (red), 60254b6 (fix) | red 51909016714 (`ElapsedSince_AcrossMaskedWrap_ReturnsRealDelta`: expected 200, actual -2147483448); **51909535689 — 300/300** | `Kernel.TickCount` (masked int) removed; `TickCount64` (long) used by all consumers in 12 files. |
| PERF-04 | P2 | **Fixed**; live check passed (batch A, user report) | 771faa2 (red), 5305230 (fix) | red 51908412233 (`ComponentUpdaterCadenceTests.Delay_WhenGameNotReady_IsIdleInterval`, named); **51909535689 — 300/300** | Updater waits 100 ms while `Game.Ready` is false, 10 ms otherwise. |
| PERF-02 | P2 | **Fixed**; live check passed (reported by the user, batch B) | 83abe9f (red), 2072521 (fix) | red 51911426157 (`SettleDeadlineTests.Start_HoldsUntilDeadline`, named); **51911930853 — 311/311** | Dismount and summon hold a 1 s tick deadline instead of `Thread.Sleep`. `Player.cs:734` is out of scope (recorded below). See the PERF-02 / PERF-03 outcome. |
| PERF-03 | P2 | **Fixed**; live check passed (reported by the user, batch B) | 83abe9f (red), b9f729e (fix) | red 51911426157 (`ErrorLogOnceTests.RepeatedError_IsLoggedOnce` and `DistinctErrors_EachLoggedOnce`, named; `MissingLootConfig_DoesNotPickUp` not confirmed by name); **51911930853 — 311/311** | Caught errors are logged once per distinct error (`Log.FatalOnce`). Pet pickup while stopped is kept, by design. See the PERF-02 / PERF-03 outcome. |
| DEF-06 | P2 | **Fixed**; live check passed (reported by the user, batch B) | c4f9e0a (red), 1edde60 (fix), bd9bae9 (test-only: lock the dispatched packet) | red 51912477865 (6 of 317; `RegisterHandler`/`RegisterHook` reds not confirmed by name in that run); 51912982007 (1 failed, a test defect: unlocked packet, fixed in bd9bae9); **51913447133 — 317/317** | Handler and hook lists are copy-on-write. Registration from inside dispatch no longer throws. See the batch B section. |
| SIL-03 | P2 | **Fixed**; live check passed (reported by the user, batch B) | c4f9e0a (red), 925fff2 (fix), 7de46e2 (doc) | red 51912477865 (3 named: `FlaggedPacketThread_DispatchesAsync`, `UnflaggedThread_WithPacketThreadName_DispatchesSynchronously`, `ParameterCountMismatch_IsLoggedOnce`; `ParameterCountMismatch_IsLoggedAsWarning` not named); **51913447133 — 317/317** | A parameter-count mismatch logs a warning once per listener and event. Async dispatch follows the `EventManager.IsPacketThread` flag, set by the packet loop. See the batch B section. |
| CODE-01 | P2 | **Fixed (hardening, not a reproduced bug)**; batch B live check passed (user report) | 2373e21 (red), 9f226e5 (fix) | red 51914966602 (`ContainerLockTests.Lock_HasNoSetter` and `Lock_IsNotNull_BeforeRegister`, both named, 2 of 319); **51915474555 — 319/319** | `Container.Lock` is get-only and created where it is declared. Assigned nowhere else. See the batch B section. |
| DAT-03 | P2 | **Fixed**; live check passed (user report) | a9e3125 (red), 8d92524 (fix) | red 51920806540 (3 named: `CharacterConfigMissingFileTests.LoadConfiguration_WhenFileMissing_WarnsWithCharacterPathAndDefaults`, `…_WarnsOncePerSession`, `MultiCharPhase4Tests.CharacterConfigStore_MissingConfiguration_DoesNotCreateCorruptBackup`); **51921256809 — 327/327 green** | A missing config file for a listed character warns once per session, naming the character and the file, and says default settings are in use. Write order unchanged and commented. |
| DOC-01 | P2 | **Fixed**; no live check needed | 8325330 (red), 3ae8d06 (fix) | red 51918013314 (`PlayerConfigSaveDoc_DoesNotClaimAnEditingScopeNoOp`, named); **51918497097 — 323/323 green** | `PlayerConfig.Save` doc states the real behaviour. The stale `<param>` tag is removed. |
| DOC-02 | P2 | **Fixed**; live check passed (user report) | 8325330 (red), 3ae8d06 (fix) | red 51918013314 (`LiveValidationDoc_DoesNotInstructTheRemovedConfigureDialog`, named); **51918497097 — 323/323 green** | The Configure window, its live-query action, the Config dialog status text, and the `Save Character Config` step (its button no longer exists) are removed from the doc. |
| DEP-01 | P3 | **Fixed**; live check passed (user report) | 8325330 (red), 3ae8d06 (fix) | red 51918013314 (`BuildScript_AsksBeforeStoppingProcesses_AndNeverPromptsWhenNonInteractive`, named); **51918497097 — green** | `build.ps1` asks before stopping `OasisBot`/`sro_client`. `-Force` skips the question. Non-interactive runs (redirected input) exit with a message and never prompt. See the batch C section. |
| DEP-02 | P3 | **Fixed; not live-verified** (release.yml is not on `main`, so the workflow path has not run) | 8325330 (red), 3ae8d06 (fix), 76a8c2b (correction) | red 51918013314 (`ReleaseCommitCheck_HandlesARepositoryWithoutTags`, named); **51919066064 — green** | The no-tags case is explicit. The no-tag rule is unchanged: only a manual run proceeds. See the batch C section. |
| DEP-03 | P3 | **Documented** (no code) | — | — | Submodule pin policy in the DEP-03 section. |

## SEC-02 — what was built (decisions applied)

- Release list: `https://api.github.com/repos/mareaqueen101-wq/s/releases?per_page=100` (fork; was the official project until fd04822).
- Eligible: `draft` and `prerelease` both present and explicitly `false`.
- Tag: optional leading `v`, then 1–3 numeric components. Anything else (date tags, `-beta`, text) is **skipped and logged** as a warning.
- Highest version wins (ties: later `published_at`). Array position is ignored.
- Notify only when strictly newer than the installed assembly version (4-part normalized).
- Page URL is built from the validated tag, never from the API's `html_url`, and must pass `IsTrustedReleasePage`: https, host github.com, port 443, no userinfo, exact prefix `https://github.com/mareaqueen101-wq/s/releases/tag/`, and a plain version tag. Official-project URLs are rejected (tested).
- No releases, or only drafts and prereleases: no update, no dialog, no error log. `Check()` returns false (tested for the selector; the dialog path is in the app project).
- The fork (`mareaqueen101-wq/s`) has **0 releases and 0 tags** (checked in batch C). The 2.10.1 and 2.10.0 stable releases belong to the official project and are not read after fd04822. The installed version is 2.10.1, so the first fork stable release must be above 2.10.1 (for example 2.10.2) to be offered.
- Nightlies (date tags, prerelease=true) are **not announced**. Deferred: nightly notices and same-day build identity.

## Release checklist (must be done before publishing this build)

- [ ] **SEC-01 downgrade risk:** a build older than this one reads `autologin.data` in the new `OAS2` DPAPI format, fails to decode it, shows an empty account list and, when accounts are next saved, **overwrites the protected file with an empty list**. Tell users: do not run an older build after this one without first copying `User\<profile>\autologin.data` aside. Also: DPAPI ties the file to the Windows user account; copying profiles to another user or machine needs the passwords re-entered.
- [ ] **Publish stable releases (release.yml dispatch) — BLOCKED, see Release-pipeline verification below.** Set `version` to the plain version, for example `2.10.2`. Do not add a `v`: `scripts/versioner.py` rejects it. **Uncheck `prerelease`**: the form defaults to checked, and a checked box publishes a prerelease that the updater ignores. **Correction (verified):** dispatching from `main` is wrong. It would push the version bump to `main` and build `main`, which has no source code. Dispatching from the working branch is also not possible until `release.yml` is on `main` (see the release blocker below). Do not publish.
- [x] **Tag matches the built commit — implemented in b6170e2 (CI 51834786471 green, 256/256); not dispatched, so verify on the first stable release that the tag points to the built commit (verified):** `release.yml` does not set `target_commitish`, so the tag is created at the default branch tip (`main`, `7896215`), not at the commit that was built. The approved change for this branch (set `target_commitish` to the post-bump SHA from `git rev-parse HEAD`, and fail before any push when dispatched from `main` without source) is implemented in `b6170e2` on this branch. It reaches `main` only with the release.yml move (see the release plan). Stays unchecked until a stable release shows the tag at the built commit.
- [ ] **Release blocker — `release.yml` is not on `main` (deferred by user decision):** GitHub only registers and schedules workflows from the default branch, so `release.yml` cannot be dispatched or scheduled until it is on `main`. Moving it onto `main` needs approval. When reached, list every workflow and schedule a merge would activate, and ask first.
- [ ] **Tag matches the app version:** `versioner.py` writes the same version to `OasisBot.csproj` (`AssemblyVersion` and `InformationalVersion`) and to `scripts/OasisBot.iss`, and the tag is the same input. After publishing, confirm the installed build reports the tag. Do not publish a stable version with a suffix such as `-rc1`: the updater skips non-plain tags and logs a warning.
- [x] **release.yml check (done):** it allows a stable release. `prerelease` is passed as `inputs.prerelease != 'false'`, so unchecking gives a stable release, and `tag_name` is the `version` input. Caveats: the `prerelease` default is checked; nothing beyond `versioner.py` validates the version; (the schedule was removed in `a460958`); and the version bump is pushed before the release step, so a failed release leaves that commit on the branch.
- [x] **No earlier tags (checked):** before the first version tag, `git describe` fails and `..HEAD` is empty. A dispatch with a version used to produce no `commit_log.md`, and the release step fails on a missing `body_path`. Fixed in `generate_changelog.ps1` (empty base uses the whole history; the file is always written). Scheduled runs do nothing until a tag exists, because `has_new_commits` is false. This clears after the first version release. The PowerShell script itself has not been run here (no `pwsh` in the sandbox); only its git commands were tested.
- [ ] **SEC-02:** releases are still unsigned. The updater only opens the release page; users install manually. Re-verify the page opens to the correct tag after the first stable release.
- [ ] **SEC-02 limitation:** only the first 100 releases are read. Once more than 100 releases exist, an older stable release could fall outside the list. Revisit (paginate or use `/releases/latest`) before that point.
- [ ] **Debug only:** `DebugEnvironment` still reads a localhost `update.json`. `scripts/mock_updater.py` marks its release `prerelease: true`, so the mock no longer triggers the prompt. Update the mock (not in scope; needs your OK) or test with a hand-written JSON.

## Branding follow-up (separate task — not changed for SEC-02)

Official-project links left unchanged on purpose. Each needs its own decision:
- Project metadata: `PackageProjectUrl` and `RepositoryUrl` in 24 `.csproj` files (for example `Library/RSBot.Core/RSBot.Core.csproj:10,12`, `Application/OasisBot/OasisBot.csproj:12-13`).
- About dialog: `Application/OasisBot/Views/Dialog/AboutDialog.resx:122,124,128`.
- Installer URL: `scripts/OasisBot.iss:5` (`AppURL`).
- Docs site: `docs/index.html`, `docs/01.html`, `docs/02.html`, `docs/assets/js/main.js`.
- README: `README.md:1,7-15,31`.
- Help links: `Dependencies/Languages/OasisBot/*.rsl` (`NoBotbaseDetectedDesc`, seven languages).
- Issue template: `.github/ISSUE_TEMPLATE/config.yml:7`.

Deliberately left as-is:
- Donate button: `Application/OasisBot/Views/Main.cs:125`.
- Credits and license notices: `README.md:94`, plus any credit text in the About dialog.
- NavLink data download (different repo, runtime data): `Application/OasisBot/OasisBot.csproj:61`, `Botbases/RSBot.Training/Bot/NavigationManager.cs:17`.
- SDUI submodule: `.gitmodules:3`.
- Changelog generator: fixed (see Release checklist), because it is the release pipeline's own request.

## DEF-01 — fixed (status and what changed)

- Commit ownership: `0612178`, `55b45a6`, `4151fca`, `d2825b7`, `5b2104d`, `7d74c4a`, and `864deb0` were all created in this session under the same git identity as the rest of this branch. They are kept by user decision and are not reverted.
- Done: `GetEntity` overloads take `_lock` (4151fca). `Parse` collects its seven `OnSpawn*` events under the lock and fires them after releasing it (4151fca). `TryGetEntities` keeps the always-true return, documented (55b45a6). `GetAttackers` returns an empty list instead of null (55b45a6).
- Tests (`SpawnManagerLockingTests.cs`): `GetEntity` by id and by condition wait for the lock (red on 864deb0, green on 4151fca). The event test confirms another thread can read during the spawn event (red on 864deb0, green on 4151fca). The `TryGetEntities` lock test passes on old and new code (control). The 5-second 8-thread add/remove/read stress test passes on old and new code, so it is a regression guard, not a test-first failure. The `GetAttackers` empty-list test passes on old and new code because the null branch can't run.
- Test seams added to `SpawnManager` (internal only, no behavior change): `LockForTesting`, `AddForTesting`. `InternalsVisibleTo RSBot.Core.Tests` in `RSBot.Core.csproj`.
- Test-first mistake caught and fixed: the first lock test did not check that its reader thread had started, so one test passed falsely. 864deb0 waits for the reader to start before checking that it is blocked. This is a test-only correction before the fix.
- Nuance: on the `Network.PacketProcessor` thread, `EventManager.FireEvent` already runs handlers on the thread pool. The move out of the lock therefore mainly protects synchronous callers. Production effect is smaller than the audit suggests.
- Caller review (21 call sites outside `GetAttackers`, plus 5 `GetAttackers` callers): none crash or act wrongly on an empty result. `PartyBuffingBundle.cs:46` ignores the bool, which is safe because `SpawnManager` always assigns `entities` before returning. If `TryGetEntities` ever returns null on failure, that line breaks.

## DEF-01 — original fix plan (kept for reference)

Re-verified against the code:
- `GetEntity<T>` (both overloads) and `TryGetEntityIncludingMe` read `_entities` without `_lock`.
- Both `TryGetEntities<T>` overloads take the lock, then return `entities != null`, which is always true.
- `Parse()` fires `OnSpawn*` events while holding `_lock` (`SpawnManager.cs` ~241–304).

Callers: 22 call sites outside `SpawnManager` (Training Target/PartyBuffing, Lure, PickupManager, LocalBotIpcHost, SpawnedBionic.GetAttackers, Map view, Party AutoParty, Python API). Many use `if (!TryGetEntities(...)) return …` or `if (TryGetEntities(...)) { foreach … }`.

Plan (proposed):
1. **Locks:** wrap the `GetEntity` overloads and `TryGetEntityIncludingMe`'s list access in `_lock`. `_lock` is a leaf lock; `Monitor` is reentrant, so `Parse` → `GetEntity` is safe.
2. **Return value:** do **not** blindly change to "any results". First review all 22 callers. If every caller behaves the same on an empty result (no log, no UI state), switch to `entities.Any()`-equivalent semantics and say so in the XML doc. If any caller depends on "true with empty set", keep the always-true return and fix the docs (the audit's stated fallback).
3. **Events:** `Parse` collects `(eventName, payload)` pairs inside the lock and fires them after leaving it. No event payload changes.
4. **Test T6 (DEF-01):** concurrent test — 8 threads for ~5 s doing add (via a test-only internal seam), remove, `GetEntity` and `TryGetEntities` enumeration → no `InvalidOperationException`. Needs `InternalsVisibleTo("RSBot.Core.Tests")` in `RSBot.Core.csproj` (authorized category) and a small `internal` add seam. Also a unit test that events fire after the lock is released.
5. Commit order: test-first (T6 + event-order test, expected to fail or be flaky-detected in CI), then fix.

Caller review (done, read-only):
- 21 call sites outside `GetAttackers` (not 19; corrected). All were read. Today none can crash or act wrongly on an empty result: `TryGetEntities` always returns true, so each runs on an empty enumerable. Notes: `PartyBuffingBundle.cs:46` ignores the bool, which is safe only because `SpawnManager` always assigns `entities` before returning; Pickup, Target, Lure, Map unique-sound reset, AutoParty, IPC, and Python all handle empty correctly.
- (Earlier, pre-check) 19 of 22 callers treat `false` as "nothing to do" (early return, `!TryGet`, or `if (TryGet)` around a foreach). Switching to "non-empty" would be safe for them, but they were not each audited for side effects.
- **Hard constraint:** `SpawnedBionic.GetAttackers()` (`SpawnedBionic.cs:188-192`) returns `null` when `TryGetEntities` is false. `TransportBundle.cs:192` does `bionic.GetAttackers().Count == 0` with no null check, so changing the return to false-on-empty would throw a NullReferenceException there. `AttackBundle.cs:110,121` and `EntityUpdateStateResponse.cs:46` also consume it. Any change to the return semantics must also change `GetAttackers` to return an empty list, not null.
- **Decision (user):** keep always-true and document it. Done in 55b45a6: `GetAttackers` returns an empty list instead of null; `TryGetEntities` XML docs now say the return is always true and the enumerable is never null.
- `GetAttackers` callers checked (5): `AttackBundle.cs:110` and `:121`, `TransportBundle.cs:192`, `EntityUpdateStateResponse.cs:46`. None use a null check or `?.`. All work with an empty list.
- Test `SpawnedBionicAttackersTests` (0612178): passes before and after the fix, because the null branch was unreachable. It locks the contract rather than catching a live bug. This does not meet the test-first rule for a failing test; said so here.
- Still pending approval: step 1 (locks on `GetEntity` overloads), step 3 (fire events after the lock), and T6 stress test with the internal add seam (needs `InternalsVisibleTo` for RSBot.Core.Tests).

## Release-pipeline verification (SEC-03 step, 2026-12-25)

Checked with read-only API calls and the docs. Nothing was dispatched, merged, or pushed to `main`.

- **Default branch `main`:** one commit, `7896215` ("Initial commit"), containing only `README.md`. No `.github/workflows`, no source. The working branch `arena/2976d879-s` is a descendant of `main` (167 commits ahead, 0 behind, verified after unshallowing).
- **Registered workflows:** the API lists only `Temporary CSharpier Format` and `Windows Build & Validation`. `release.yml`, `clean_nightlies.yml`, `docs.yml`, and `pull_request.yml` return 404. Per GitHub docs, `workflow_dispatch` and `schedule` only trigger when the file exists on the default branch, and scheduled workflows run only on the default branch. **So `release.yml` cannot be dispatched today, and its schedule cannot run.**
- **Dispatch from `main` (wrong):** `git-auto-commit-action` (v5) pushes to the current branch by default, so the version bump would land on `main`, and the build would use `main`'s README-only tree.
- **Dispatch from `arena/2976d879-s`:** the version bump is pushed to that branch (no `branch:` input). The build runs after the bump step, so the built commit is the bumped commit, not the dispatch SHA.
- **Release tag (wrong):** `softprops/action-gh-release` at `3bb12739` sends no `target_commitish` when the input is unset. GitHub's REST docs say that when it is omitted, the release uses "the latest commit on the default branch". So the tag would point at `main` (`7896215`), not at the built commit. Tag and built commit would differ on every release.
- **Done in b6170e2 (approved for this branch only):** `release.yml` reads the post-bump commit (`git rev-parse HEAD`) in a `release_target` step and passes it as `target_commitish`. It does not use `github.sha` (the pre-bump SHA). A `Refuse to release from main without source` step fails a `refs/heads/main` run without `Application/OasisBot/OasisBot.csproj`, before the version-bump push. Tests: `ReleaseWorkflowTests.cs` (red 253ab6c, 2 failed of 256; green b6170e2). Dispatch is still blocked until `release.yml` is on `main`.

**Decisions needed from you before the checklist is final:**
1. Accept the `release.yml` change above (tag the built commit), and approve the `target_commitish` edit.
2. Decide how `release.yml` reaches `main`. Chosen: the PR from this branch to `main`, merged by the user (merge commit). The schedule is removed, so no scheduled runs follow.

## SEC-03 — what was done

- `clean_nightlies.yml` is `workflow_dispatch` only. Its single step uses `jay2610/delete-older-releases@1.0.0`, which resolves to the lightweight tag `727a6f4…` (commit `727a6f47fc7e3cf1b88e817882b71d259b305098`, verified signature, Jay Patel, 2022-12-09). Pinned to that full SHA with `# 1.0.0`. The pinned code is what was read.
- Explicit job-level `permissions: contents: write`. Test: `tests/RSBot.Core.Tests/WorkflowSecurityTests.cs` (2 tests, reads the real file).
- **What it can delete (from the action's source at the pinned tag):** only GitHub **releases** (not tags, because `delete_tags` is unset) that are not drafts, whose stored `target_commitish` equals `master` (`INPUT_TARGET_BRANCH` unset, so the default is `"master"`), and whose `prerelease` is `true` (`delete_type: prerelease`). It keeps the newest 2 matches and deletes the rest. It reads only the first 100 releases.
- **Could it delete a stable release?** No. A stable release has `prerelease: false`, and the filter requires `true`.
- **Would it delete anything on this fork today?** Probably not. This fork's default branch is `main`, and `release.yml` creates releases with `target_commitish` = the default branch (`main`), not `master`. So no release matches. The action is inert until a `master` target exists. If you want it to act on this repo's nightlies, set `target_branch: main` in a separate change, and ask first.
- **Not run.** No dispatch. No release is published or deleted.

## SIL-02 / SIL-01 / DAT-01 — what changed

- `ConfigFileLock.WithFileLock` returns `bool`. On timeout or mutex-creation failure the action is skipped (fail closed) and a Warn is logged. The log path does not take the lock, so it cannot recurse.
- `TryWithFileLock<T>(…, out T result)` tells a skipped read from a real result. `WithFileLock<T>` keeps its shape for `DeleteConfiguration`, where default `false` means "not deleted".
- `Config<T>`: `Save()` returns `true` only when the lock was taken and `SaveInternal` returned `true`. `SaveInternal` logs failures at Error. `_loadFailed` is set when a load cannot read the file (IO, access, or lock skip). Saves are refused while it is set, until a load reads the file. Corrupt JSON (`Newtonsoft.JsonException`) keeps the previous backup-and-reset behavior.
- `PlayerConfig.Save` and `GlobalConfig.Save` do not show the success message or fire the save event when the write fails.
- `Accounts`: a skipped read disables saving (`_loadSucceeded` stays false). A skipped write is logged. `NavigationManager`: a skipped write returns false, with no success message. `CharacterConfigStore`: an unreadable manifest or character config is marked, and saves are refused until a read succeeds.
- **Test changed on purpose:** `ConfigTests.Save_WithBoundedLockTimeout_ProceedsAtomicallyWhenMutexHeld` asserted that a save proceeds while another process holds the mutex. That is the SIL-02 bug. It is now `Save_WithBoundedLockTimeout_SkipsWriteWhenMutexHeld` and asserts the write is skipped.
- New tests: `ConfigPersistenceTests.cs` (lock skip, Error log on failed save, locked-file load keeps data and blocks default overwrite).

**Not covered by a test (residual):**
- The mutex-creation failure branch (fail closed) has no test. There is no clean way to force `new Mutex` to throw in this environment.
- Fixed in bb4b212: `PlayerConfig.ApplyProfile` no longer fires `OnSavePlayerConfig` after a failed save.
- Retry residuals (bb4b212): a `Config<T>` save after a failed read skips that write and logs it. Edits made during the failure are replaced by the reloaded file, so the caller must save again. `Accounts` and the manifest merge by key, so a deletion made while the file was unreadable is not honored, and the entry comes back.
- `Log.Fatal` drops exception-file writes when the lock is skipped. The Warn is still logged.
- `BotManager.Load` can still run legacy-profile migration into an empty in-memory manifest when the manifest was unreadable. The save is refused, so nothing is overwritten, but the in-memory list is empty until a reload.

## DEF-03 / DEF-02 — fixed (guards behind test seams)

**Commits:** seam with current behavior and red tests `335a9f7` (CI `51838666662`: 262 total, 4 failed, build and CSharpier passed). Fix `730a15f` (CI `51839131009`: 262 total, 0 failed, formatting passed).

**Red (`335a9f7`), 4 of 262 failed:**
- Named: `ResolveArea_WithoutBot_ReturnsDefaultArea` (NRE in `TrainingBase.ResolveArea`, TrainingBase.cs:24).
- Named: `Tick_BeforeRegister_ReturnsWithoutThrowing` (NRE at TrainingBase.cs:35, a `Game.Player` read before any container check).
- Not named: the other two failing tests. The platform cut the annotation text. The count matches the expected set (`Start_BeforeRegister` and `ShouldUseSpeedDrug_WithoutLoopConfig`), but the names are unconfirmed.
- The `Tick` red is for a different reason than the container window: the test host has no `Game.Player`, and the test cannot build one. The test shows only that `Tick` reads `Game.Player` before it checks the container.

**Green (`730a15f`):** all 262 pass, including `Start_WithoutActiveArea_DoesNotThrow`. That test failed in `618f17f` for a reason I could not identify. I did not confirm the cause of that earlier failure. It now passes.

**What changed (`730a15f`):**
- `TrainingBase.ResolveArea(bot)` returns `default(Area)` when `bot` is null. `Area` and `Start()` use it.
- `TrainingBase.Tick()` returns first when `Container.Bot` is null, before any `Game.Player` read. Before this, a `Tick` during the window between `Running` and `Register()` threw each tick, and the `Tick` try/catch logged it with `Log.Fatal`.
- `Botbase.ShouldUseSpeedDrug(config)` returns `config?.UseSpeedDrug == true`. `Bundles.Loop.Config` is set only by `LoopBundle.Refresh()`, which runs from `Bundles.Reload()`.

**Behaviour changes to know about:**
- Before `Register()`, `Start()` now logs "configure the training area" and stops the bot. Before, it threw an NRE inside `RunAsync`, which logged `Log.Fatal` and ended the worker. The bot still stops, but the message is different.
- While `Loop.Config` is null, `Botbase.Tick` now runs its other bundles (protection, buff, loot, target, attack, movement). Before, the speed-drug NRE aborted the whole tick every time, so no bundle ran. Other `Loop.Config` reads are already null-safe. Note this for the retest.

**Audit claim "Area is null" (DEF-03): not reproduced.** `Area` and `Position` are structs. A missing area is `default(Area)`, where `Position.X` is 0. `Start()` already treats X == 0 as "not configured".

**Separate findings (not fixed, need a decision):**
1. `Start()` checks the area only when assistant mode is off. If assistant mode is turned on, the bot starts with no area loaded, and assistant mode is later turned off mid-run, `Tick` runs non-assistant navigation with a default area. `LoopBundle.CheckForWalkbackScript` then sends `CanUseDirectFallback` toward (0,0) if path planning fails. I did not reproduce this. It needs a live test.
2. `Start()` runs in `RunAsync` before `OnEnterGame` reloads the area. Pressing Start before the character enters the game, with an area already saved, can stop the bot with "configure the training area". This is possible from the code. Not verified in the UI. Pre-existing; this fix does not change it.
3. `Position.X` returns 0 whenever `XOffset == 0`, whatever the region. An area at world X exactly 0 is treated as unconfigured. This is an edge case; not verified.
4. `Botbase.Reload()` keeps the previous area when the active area is removed (`Botbase.cs:47-51`), so the bot still walks to the old area. Pre-existing.

**Not done (out of scope):** the single-snapshot read of `Container.Bot.Area` in `Tick`.

## DEF-04 — fixed (10 s attack memory)

**Commits:** seam and red test `f915b0f` (CI `51841931722`: 2 of 267 failed). Build failure `eda16be` (CS0102: the old `AttackingPlayer { get; private set; }` was still present). Fix `aa8f101` (CI `51843002391`: 267/267).

**Red, named from the stack frames:** `SpawnedBionicAttackingTests.AttackingPlayer_AfterMemoryWindow_IsFalse` (intended). The benchmark `MultiCharPhase3Tests.ScalabilityBenchmark_ConcurrentIpcChannels_MeasuresLatencyAndCleansUp` also failed in that run (N=1 avg ping 358.66 ms against `< 250`). It is not part of this change. See "Benchmark flake" below.

**Old behaviour (3dd4b24):** `StartAttackingTimer` set `AttackingPlayer = true`. The timer that should clear it was commented out, so the flag stayed true for the rest of the session.

**New behaviour:** `AttackingPlayer` is `TickSource() < _attackingUntilTick`. `StartAttackingTimer(duration = AttackMemoryMilliseconds)` sets the expiry, where `AttackMemoryMilliseconds = 10_000`. `TickSource` is internal and settable, defaulting to `Environment.TickCount64`. The dead timer code is gone. The `BerzerkBundle` doc is updated.

**Decision: no clearing on death or target change.** The request marked this optional. Clearing on death needs a hook in `EntityUpdateStateResponse`. Clearing on target change needs a hook in `TargetBundle`. Both widen the change, so I did not add them. The 10 s bound is the mitigation. The cost is that after a death the flag can stay true for up to 10 s. Check this on the live client.

**Consumers checked:**
- `BerzerkBundle.cs:40`: counts monsters with `AttackingPlayer` within 20 for the surrounded count. The count can include monsters for up to 10 s after their last hit.
- `MovementBundle.cs:37`: the movement block while attacked. This is now bounded at 10 s. Before, it was permanent.
- `TargetBundle.cs:144, 162, 189, 207`: target priority and avoidance. These use the same bound.
- Lure `TargetBundle.cs:17`: skips monsters with the flag set. Bounded at 10 s.
- `GetAttackers` (`SpawnedBionic.cs:188`): uses `TargetId`, not the flag. Not affected.

## PERF-01 — fixed (non-blocking berserk entry)

**Commits:** red `e23fe1f` (CI `51843512793`: 3 of 271 failed). Fix `391c228` (CI `51844121345`: 271/271).

**Red, named from the stack frames:** `BerzerkRequestGateTests.TryRequest_WithoutReply_DoesNotBlock` (510 ms, intended), `TryRequest_WithinCooldown_SendsOnce` (intended), and `TryRequest_WhenRequestFails_DoesNotThrow` (intended). The control `TryRequest_AfterCooldown_SendsAgain` passed in both runs, as expected.

**What changed:** `BerzerkRequestGate.TryRequest` allows one request per 1 s cooldown (`CooldownMilliseconds`). The cooldown starts with the attempt, so a failed request is not retried on the next tick. It does not wait on the reply. Faults are logged through `ContinueWith`, and a synchronous throw is caught. `Player.EnterBerzerkModeAsync(timeoutMilliseconds = 500)` uses `AwaitCallback(null, 0xB0A7)` and `AwaitResponseAsync`. `BerzerkBundle` checks `Berzerking` on the next tick.

**Sync `EnterBerzerkMode`:** kept. Its only caller is now the async path, so the grep was run before this change. The bundle no longer calls it directly.

**Not verified:** the packet bytes and the `AwaitCallback` constructor were compared against `Player.cs` and `AwaitCallback.cs` by reading only. The live client must confirm that the server answers `0xB0A7`.

## Finding 1 — fixed (no walk toward (0,0) when no area is loaded)

**Commits:** seam with unchanged behaviour `cd37c76` (CI `51844747574`, see below). Formatting fix in the test `e7b841d` (CI `51845232528`: 2 failed, both intended). Fix `6958574` (CI `51845893739`: 277/277).

**Red, named from the stack frames (`e7b841d`):** `AreaRulesTests.ShouldWalkBack_WithoutLoadedArea_IsFalse` (line 22) and `AreaRulesTests.ShouldWalkToCenter_WithoutLoadedArea_IsFalse` (line 30). The other four `AreaRulesTests` pass as controls. The `cd37c76` run also had the benchmark flake (3 failed in total).

**Paths confirmed by reading the code.** A default `Area` is at (0,0) with radius 0.
1. `LoopBundle.CheckForWalkbackScript` (walk back), with the `CanUseDirectFallback` path toward `areaPos`.
2. `MovementBundle.Invoke`, walk-to-centre. Called from `Botbase.Tick` in both modes (`Botbase.cs:144`).
3. `MovementBundle.Invoke`, the random wander around the area. With radius 0 it still picks a point near (0,0).

Path 2 and path 3 are the assistant-mode route in finding 1. `Start()` returns early in assistant mode, so no area check happens there.

**What changed:** `AreaRules.IsConfigured(area)` returns `area.Position.X != 0`, the same check `Start()` uses. `ShouldWalkBack` and `ShouldWalkToCenter` return false without an area. `MovementBundle` returns before the wander step when there is no area. The party-follow branch is unchanged.

**Not proven:** the bundle wiring has no unit test, because `Player` cannot be built in tests (see `681301f`). The fix is confirmed at the rule level and by code reading. The live client must confirm that the bot does not walk toward the origin.

**Finding 3 interaction:** a real area at world X == 0 is still treated as unconfigured. This is the same as before, and finding 3 stays open.

## Benchmark flake (mitigated, cause unproven)

`MultiCharPhase3Tests.ScalabilityBenchmark_ConcurrentIpcChannels_MeasuresLatencyAndCleansUp` asserts average ping `< 250 ms` over five rounds. It runs in the `GlobalConfigIsolation` collection, and unrelated test classes still run in parallel with it.

**Observed N=1 average ping:** 358.66 ms (`f915b0f`, failed), 114.40 ms (`391c228`, passed), 308.33 ms (`cd37c76`, failed), 0.87 ms (`6958574`, passed), 329.20 ms (`f24a92a`, failed; the commit only changes docs). The failing runs had p95 of 1014 ms, 1640 ms, and so on, which means one ping over 1 s out of five. N=4 and N=12 average about 2 ms. N=1 is the first case measured. The IPC path has no fixed delay. The benchmark's peer handler (`Phase3FakeHandler`) does not sleep.

**Hypothesis (unproven):** a cold start on the first case, or a runner stall from thread-pool starvation or CPU contention with parallel test classes.

**Change (approved by the user, `warm-up ping only`):** one untimed ping per channel before the measured rounds. The warm-up is excluded from the averages and the threshold. Its timings are logged, along with `maxPing` for each case, in the `[BENCH]` line. The threshold (`< 250`) and the averaging are unchanged.

**First logged run, `5c67a83` (CI `51897423126`, 277/277 green):** N=1 `warmup=1.0ms`, `avgPing=180.10ms`, `maxPing=893.69ms`. The slow ping came in a measured round, after a fast warm-up. So the cold-start hypothesis does not fit this case, and the stall hypothesis (runner or thread-pool) does. N=4, 8, and 12 had `maxPing` under 3 ms.

**Status:** mitigated, not fixed. One green run does not prove it. The 180 ms average is close to the 250 ms threshold. The next failure should be read from its `[BENCH]` line. If `warmup` is high, the cause is cold start. If `warmup` is low and `maxPing` is high, the cause is a stall. The user said not to raise the threshold if it fails again. The non-parallel collection was approved and is in place (see below).

**Non-parallel collection (approved, `e11239a`, CI `51901457260`, 293/293 green):** the benchmark moved, unchanged, to `IpcBenchmarkTests` in the `IpcBenchmark` collection, which sets `DisableParallelization = true`. It is no longer in `GlobalConfigIsolation`. The threshold, averaging, warm-up, and logging are unchanged. `Phase3FakeHandler` is `internal` so the moved test can use it. The `[BENCH]` lines in that run: N=1 `warmup=0.4ms avgPing=0.47ms maxPing=1.32ms`. N=4, 8, and 12 had `maxPing` 0.30 to 0.56 ms.

**Failing run, same benchmark, before the move (`454b81e`, CI `51900296582`):** N=1 `warmup=0.9ms avgPing=358.99ms maxPing=999.10ms`. The slow ping was in a measured round, not in the warm-up.

**Status: mitigated, not fixed.** The benchmark ran alone and passed once. The cause is unproven. The benchmark itself was never confirmed to be the stall's source, so do not treat one green run as a fix. If it fails while running alone, bring the `[BENCH]` lines, and that would rule out other test classes as the only cause.

## Live-client check of build 2548f65 (as reported by the user)

The user reports that all items of the live-client checklist passed on build `2548f65`. This is recorded as the user's report. The checklist items were not run by the agent.

## Live-client checklist (ordered handoff)

**Build to test:** CI run `51902009236` (commit `97788c2`, 293/293 green), artifact `OasisBot-net10.0-windows-x86-Release` (36.6 MB, x86, release). The same build was also produced by run `51901457260` (commit `e11239a`, 293/293 green). Download with `gh run download 51902009236 -n OasisBot-net10.0-windows-x86-Release -D <folder>`. Artifacts expire after 14 days. Later documentation-only commits do not change the app code, but check the run's SHA before you test. The `core-test-output` artifact (438 bytes) is the test log. I could not open it from the sandbox, so its contents are unverified.

**Where to look:** the app folder is the one containing `OasisBot.exe`. Below, `<app>` means that folder.
- UI log panel: Notify, Debug, and Warn lines. Debug lines appear only if the log level shows them.
- Status bar: `Walking to center`, `Walking around`, `Buffing`.
- Exceptions: `<app>\User\Logs\Exceptions\dd-MM-yyyy.txt`. Fatal errors are written here, with a stack trace.
- Multi-char instances: `<app>\User\Instances\<id>\Logs\`.

### Backup first (do this before running the new build)

1. Stop the bot from the UI and close the client. Do not kill processes.
2. Copy the whole `<app>` folder to a dated folder outside it, for example `OasisBot-backup-2026-12-26`. That includes `Configurations\`, `User\`, and `Data\`.
3. Copy each `<app>\User\<profile>\autologin.data` to a separate safe place. This is the critical file. The new build writes it in the `OAS2` DPAPI format. An older build reads an empty list and, on the next account save, overwrites the file with an empty list (SEC-01 downgrade risk). DPAPI also ties the file to your Windows user account.
4. Keep the current `User\Logs\Exceptions\` folder, so you can compare before and after.

### Checklist, in order

Each step lists the setup, the expected result, and what to send if it fails. For a failure, send the lines exactly as shown, with the time.

**1. DEF-03: Start with no training area.**
- Setup: a profile with no training area saved. Log in. Click Start.
- Expected: the bot does not start. The UI log shows `Please configure the training area before starting the bot!`. The bot stays stopped. Nothing is written for a `NullReferenceException` in today's Exceptions file. This is a changed start behaviour: earlier, the NRE in `RunAsync` logged `Log.Fatal` and ended the worker.
- If it fails: send the UI log lines from the Start click, today's Exceptions file, and whether the character moved.

**2. Finding 1: assistant mode with no area (the walk toward (0,0) path).**
- Setup: assistant mode on, no training area, Start. Watch 60 seconds.
- Expected: the training movement does not move the character toward the world origin. The status bar does not show `Walking to center` or `Walking around`. The UI log does not show `No walkback script found. Starting dynamic navigation...`. The party-follow movement in assistant mode is expected and is not this bug.
- If it fails: send the status-bar lines with times, the UI log lines, and the character's start and end coordinates from the Map plugin or the minimap.

**3. Finding 1 regression: with an area configured.**
- Setup: a saved training area. Walk the character outside the radius, then Start.
- Expected: `Walking to center` appears, and the bot returns to the area as before.
- If it fails: send the status-bar lines with times and the area's coordinates and radius.

**4. DEF-04: 10-second attack window.**
- Setup: a training area with monsters. Let a monster hit the character, then stop the fight (for example, the monster leaves or dies).
- Expected: after the last hit, the movement block and the priority effects end within about 10 seconds. Normal movement resumes after that. No effect lasts beyond about 10 seconds.
- If it fails: send the status-bar lines with times, the time of the last hit, and the time the bot resumed normal movement.

**5. DEF-04: death and resurrection.**
- Setup: die next to a monster, let the bot resurrect, and watch the next 30 seconds.
- Expected: the bot resumes its loop within about 10 seconds of resurrection. The stall is at most the attack window, not a permanent block.
- If it fails: send the status-bar lines with times, and the time between resurrection and the first attack or move.

**6. PERF-01 and berserk-in-combat: entry only with a living target.**
- Setup: enable berserk when full. Enable Debug in the UI log level. Keep the points full with no target, then select a living monster.
- Expected: no berserk entry while nothing is selected. With a living target, berserk is entered, and the requests are at most one per second. Normal runs show no `[Berserk] Entry request could not be sent` and no `[Berserk] Entry request failed` lines.
- If it fails: send the Debug lines around the entry attempt with times, whether berserk turned on, and the selected target.

**7. PERF-01: an unanswered berserk request does not freeze the bot.**
- Setup: observe step 6 with a poor connection if you have one. Otherwise, this step is observational.
- Expected: the UI stays responsive, and the bot continues.
- If it fails: send the UI log around the freeze with times.

**8. TEST-01 buffs during berserk.**
- Setup: enable `Cast buffs between attacks`. Enter berserk during a fight.
- Expected: buffs are cast between attacks while berserk is on. The UI shows `Buffing`, and the Debug log shows `Trying to cast buff: ...`. Buffs are not cast while the character is untouchable.
- If it fails: send the Debug buff lines with times and whether berserk was on.

**9. Smoke test.**
- Setup: a normal training loop for 10 minutes.
- Expected: no new entries in today's Exceptions file. The loop runs.
- If it fails: send today's Exceptions file.

**10. Observation only (findings 2 to 4, not fixed).**
- Start before entering the game with a saved area. This may show the same `Please configure...` message, which is pre-existing. Record it. Do not expect a fix.

### Rollback

1. Stop the bot from the UI and close the client.
2. Rename the new `<app>` folder to a name such as `OasisBot-new`. Do not delete it.
3. Copy the backup back to the original `<app>` path.
4. Put the saved `autologin.data` copies back in each `<app>\User\<profile>\` folder before you run any older build. This prevents the empty-list overwrite.
5. Start the older build. Check that the account list and the character configuration load.
6. Note that DPAPI works only for the same Windows user account.


## P2 batch A — lifecycle and timing (UX-01, DEF-05, PERF-04 fixed; PERF-02, PERF-03 proposed)

**Commits and CI:** red tests and seams `771faa2` (CI `51908412233`, see below). Harness fix `1526195` (CI `51909016714`: 3 named reds, shown below). Fixes `60254b6` (DEF-05), `5305230` (PERF-04), `c361487` (UX-01). CI `51909535689` on `c361487`: **300/300 green**, CSharpier passed, benchmark passed (`N=1 avgPing=0.39 ms`).

**Red, first run (`771faa2`, CI `51908412233`):** 4 failed. By name from the annotation: `ComponentUpdaterCadenceTests.Delay_WhenGameNotReady_IsIdleInterval` (`Idle delay was 10 ms`) and `BotLifecycleTests.Start_StopThenStart_WhileWorkerFinishing_EndsRunning`. The lifecycle failure was `First worker did not enter Botbase.Start` after 2 s. **That was a harness failure, not a valid red for UX-01.** The cause is unknown. It may be thread-pool scheduling under the parallel runner, but this is unproven. Commit `1526195` allowed 15 s and added state to the messages.

**Red, second run (`1526195`, CI `51909016714`, valid):** 4 failed, 3 named in the annotation:
- `TickDeltaTests.ElapsedSince_AcrossMaskedWrap_ReturnsRealDelta`: expected 200, actual -2147483448 (DEF-05 reproduced).
- `BotLifecycleTests.Stop_WithNullBotbase_StillStopsRunningWorker`: `Assert.False` failed, `Running` stayed true (UX-01 / DEF-07 reproduced).
- `BotLifecycleTests.Start_StopThenStart_WhileWorkerFinishing_EndsRunning`: `Running=False, StartCalls=1, WorkerTask=RanToCompletion` (UX-01 reproduced).
- The fourth failure is not in this annotation. The annotation was cut off. The idle-delay test was named as red in `51908412233`, and its code has not changed since.
- Passing guard: `Start_WhenAlreadyRunning_DoesNotStartSecondWorker` (green before and after the fix; it guards "never two workers").

**What changed:**
- UX-01 / DEF-07 (`Bot.cs`): `Start` during a worker that is still finishing sets `_startPending` and attaches a continuation to the worker task. The continuation starts exactly one new worker after the old one exits. `Stop` clears `_startPending`, returns early only when not running, and cancels the worker even when `Botbase` is null. `Botbase?.Name` and `Botbase?.Stop()` are null-safe.
- DEF-05: `Kernel.TickCount` (masked int, wraps about every 24.85 days) is removed. `Kernel.TickCount64` returns `Environment.TickCount64`. Stored tick fields and `ref` tick parameters are now `long` in 12 files: AttackBundle, ResurrectBundle, TargetBundle, Growth, Player (potion and pill ticks, `UsePotion` `ref long`), SkillInfo, SpawnedEntity (its field was already long), PendingWindow (`PrintTime` takes `long`), UseItemAtTrainplaceSubscriber, AutoPartyBundle, DurabilityLowHandler, and the Kernel loop. `Kernel.ElapsedSince(last, now)` computes the 64-bit delta, clamped to `int` for `Update(int)`. Public `Player._lastHpPotionTick` also became `long`. No other code referenced it.
- PERF-04: `Kernel.ComponentUpdaterDelay(gameReady)` is 10 ms when ready and 100 ms when not.

**Changes that need a new live check (batch A):**
1. Start, Stop, Start quickly from the UI and the CLI: exactly one bot runs, and actions are not doubled. Include clicking Start while the bot is still stopping.
2. Entering the game (not ready to ready): player position, HP, and buff timers update normally. The first update can now lag by up to 100 ms (PERF-04).
3. Normal-session timing is unchanged: potion reuse, skill cooldown display, resurrect delay, target blacklist expiry, party refresh, durability warnings. The 24.85-day wrap itself cannot be observed in a live session.
4. Optional: idle CPU with no game client should drop (PERF-04).

**Known remaining edge (not changed):** if `SetBotbase(null)` is called while the worker runs, `Botbase.Tick()` can throw. The worker logs it as Fatal and exits, which is safe. No caller does this today.

## PERF-02 / PERF-03 — proposals (no edits; awaiting approval)

**PERF-02 (`Thread.Sleep(1000)` on the bot worker).**
- Sites: `Botbase.Tick` after `Game.Player.Vehicle.Dismount()`, and `LoopBundle.Invoke` after `Game.Player.SummonVehicle()`. Both block the worker for a full second, so every other bundle waits.
- Proposed fix: replace each sleep with a deadline. On dismount or summon, set `_vehicleSettleUntil = Environment.TickCount64 + 1000`. Return early from `Tick` and `Invoke` while the deadline is in the future. Put the decision in a pure helper, `VehicleSettleRules.ShouldWait(now, until)`, so it can be tested.
- Test: a seam commit first, then a red test on the helper's deadline behaviour. The call sites cannot be unit-tested, because `Player` cannot be built in tests (`681301f`).
- Outside the audit row, not changed: `AssistantBot.cs:284` and `Player.cs:734` also use `Thread.Sleep`. **Question for you:** fold them into PERF-02 or record them as separate findings?

**PERF-03 (200 ms timer and `async void`).**
- `TrainingManager` creates `_pickPetTimer` (200 ms) in its constructor and never disposes it. `TrainingBase.Register()` creates one `TrainingManager` per process. So there is one timer today and nothing accumulates. The leak is theoretical.
- `OnPickPetTimerElapsed` has no try/catch. It reads `Bundles.Loot.Config.UseAbilityPet` after checking only `Bundles.Loop.Config`. `Bundles.Reload()` runs `Loot.Refresh()` before `Loop.Refresh()`, so on the normal path a non-null Loop config implies a non-null Loot config. The window is not reachable today. A guard is still cheap.
- `RunAbilityPet` is `async void`, but its body is already inside try/catch. Only the flag check before the `try` is outside it, and that check cannot throw.
- Proposed smallest fix: (a) null-check `Bundles.Loot.Config` and wrap the handler body in try/catch with `Log.Fatal`; (b) keep `RunAbilityPet` as `async void`, because its public signature is unchanged and its body is already guarded; (c) add no `Dispose`, because the timer lives for the process and nothing could call it.
- Test: a seam commit first. `internal static bool ShouldRunAbilityPet(LootConfig loot, bool loopConfigured, bool pickupRunning, ...)`, implemented with the current unguarded read. Then a red test that passes a null `loot` and expects `false` without throwing. The fix adds the null check.
- **Question for you:** approve the PERF-03 plan as written, including keeping `async void`?

## PERF-02 / PERF-03 — outcome (batch A, approved)

**Commits and CI:** red `83abe9f` → CI `51911426157`, 4 of 311 failed. Named: `SettleDeadlineTests.Start_HoldsUntilDeadline`, `ErrorLogOnceTests.RepeatedError_IsLoggedOnce`, `ErrorLogOnceTests.DistinctErrors_EachLoggedOnce`. **The fourth (`MissingLootConfig_DoesNotPickUp`) is not confirmed by name.** Its stack line is missing from the saved annotation. Fix PERF-02 `2072521`, fix PERF-03 `b9f729e` → CI `51911930853`: **311/311 green**, CSharpier passed, Release and Debug builds passed.

**PERF-02 (`2072521`):**
- `SettleDeadline` holds a 1000 ms tick deadline (`VehicleMilliseconds`) for dismount and summon. `Botbase.Tick` and `LoopBundle.Invoke` return early while it is in the future, and the sleep is gone. Protection and potions keep running. Stop clears the deadline.
- `AssistantBot.cs:284` is included. Its wait blocked the bot tick, so it now uses the same gate. The assistant summon path timing may change. This needs a live check.
- **Separated: `Player.cs:734` (`MoveTo` sleep).** It is out of scope for PERF-02 and stays as it is. Reason: Training, Trade, Lure, and Scripts use that wait as the arrival signal. Removing it changes those callers, so it needs its own proposal.

**PERF-03 (`b9f729e`):**
- `ErrorLogOnce` (new) remembers keys under a lock and clears at 256 keys. `Log.FatalOnce` logs the first occurrence of each distinct error (keyed by exception type and message).
- `PickupManager.RunAbilityPet` and `TrainingManager.OnPickPetTimerElapsed` use `FatalOnce`. The timer handler has a null guard and a try/catch. `ShouldPickUpWithPet` now also checks `lootConfigured`.
- **Pickup decision (reported to the user): pet pickup runs while the bot is stopped, by design.** The timer returns early when `Kernel.Bot.Running`, and `LootBundle.Invoke` covers pickup while running.

**Live checks (not yet reported by the user):**
1. Pet pickup while the bot is stopped still works.
2. Pet pickup while running is not doubled by the timer.
3. Assistant summon: timing feels normal. The 1 s wait now holds the tick for dismount and summon only.
4. The log shows a caught pet-pickup error once, not on every tick.

## P2 batch B — DEF-06, SIL-03, CODE-01 fixed

**Commits and CI:**
- Red `c4f9e0a` → CI `51912477865`: 6 of 317 failed. Named: `EventManagerDiagnosticsTests.ParameterCountMismatch_IsLoggedOnce`, `FlaggedPacketThread_DispatchesAsync`, `UnflaggedThread_WithPacketThreadName_DispatchesSynchronously`. **Not confirmed by name:** the two DEF-06 tests (`PacketRegistrationTests`) and `ParameterCountMismatch_IsLoggedAsWarning`. The saved annotation does not contain their names.
- DEF-06 fix `1edde60` (copy-on-write for `Handlers` and `Hooks`) and SIL-03 fix `925fff2` (once-per-listener warning, `IsPacketThread` flag set in `NetBase.ProcessPacketsThreaded`). Doc fix `7de46e2`.
- CI `51912982007` (`7de46e2`): 1 failed, `PacketRegistrationTests.RegisterHandler_FromInsideDispatch_DoesNotThrow`, with `Cannot SeekRead on an unlocked Packet`. **That was a test defect, not a fix defect.** Dispatch rewinds the packet after each handler, so the test packet must be locked. Fixed in `bd9bae9` (test-only).
- CI `51913447133` (`bd9bae9`): **317/317 green**, CSharpier passed, Release and Debug builds passed.

**Warning lines rose by 6 in both builds** (Release 800 → 806, Debug 802 → 808). The rise first appears at the red commit `c4f9e0a`. That commit's source change is the `IsPacketThread` seam only. The cause is **not determined**: the job logs are unavailable, and the saved annotations show no warning from the changed files. It is recorded here, not assumed to be harmless.

**DEF-06 (what changed):** `PacketManager.Handlers` and `Hooks` were `List<T>`, enumerated lazily by `Where` during dispatch. Adding a handler during dispatch changed the collection mid-enumeration. Now register and remove build a new list under a lock and publish it, so the list being enumerated is never modified. The types and public signatures are unchanged. Note: the `RegisterHook` test is expected to be red on the pre-fix code, but that red was not confirmed by name (see above).

**SIL-03 (what changed):** `EventManager` used the thread name `Network.PacketProcessor` to decide async dispatch. It now uses `IsPacketThread` (`[ThreadStatic]`), which `NetBase.ProcessPacketsThreaded` sets. A listener skipped for a parameter-count mismatch now logs a warning once per (event, listener). The `OnAddLog` event is excluded so the log cannot recurse.

**Live checks (batch B, not yet reported by the user):**
1. Logs show one warning per skipped listener, not one per event.
2. Nothing in the game client changes behaviour from the packet-thread flag. Packets still dispatch, and events fired on the packet thread still run.
3. Handlers and hooks registered and removed while the game runs do not crash the bot.

**CODE-01 (approved by the user; fixed as hardening, not a reproduced bug):**
- **Site:** `Botbases/RSBot.Training/Container.cs`, `public static object Lock { get; set; }`. It is assigned only in `TrainingBase.Register()` (`TrainingBase.cs:135`). It is read in `ConfigSubscriber.cs:24,27`, where it is null-checked and used with `lock`. `Container` is an `internal static class`, so "public" means internal to the assembly.
- **Hazard:** a second `Register()`, or any other assignment, replaces the lock while another thread may hold the old one. Two critical sections can then run together. No caller reassigns it today, so this is a hardening fix, not a reproduced bug.
- **Proposed fix (smallest):** `public static object Lock { get; } = new();` and remove the assignment in `Register()`. In `ConfigSubscriber.cs:24`, drop the `Container.Lock == null` clause, because the lock now always exists. `Container.Bot` stays settable. It is out of scope and recorded as a follow-up.
- **Test first:** `tests/RSBot.Core.Tests/ContainerLockTests.cs` (`2373e21`). `Lock_HasNoSetter` (reflection) and `Lock_IsNotNull_BeforeRegister`. Red in CI `51914966602`, both named (2 of 319). No `.csproj` edit: `RSBot.Training` already has `InternalsVisibleTo` for `RSBot.Core.Tests`, and the test project already references it.
- **Fix (`9f226e5`):** `Container.Lock` is `{ get; } = new();`. The assignment in `TrainingBase.Register()` is removed. The `Container.Lock == null` clause in `ConfigSubscriber.ReloadSettings` is removed. CI `51915474555`: **319/319 green**, CSharpier passed, Release 806 and Debug 808 warning lines (unchanged from the red commit).
- **Dependency check (before removing the null check, as you asked):** `Lock` was null only before `Register()`, and `Bot` was null in the same window. So `ConfigSubscriber` still does nothing before `Register()`, through `Container.Bot == null`. Nothing else reads `Lock` as a readiness signal (the grep found `ConfigSubscriber.cs:24,27` and `TrainingBase.cs:120`). No test calls `Register()` or `SubscribeEvents()`.
- **Behaviour change found (reported):** `TrainingBase.Stop()` does `lock (Container.Lock)`. Before `Register()`, that locked on null and threw `ArgumentNullException`. Now it runs the null-safe body: `Container.Bot?.` calls, then `Bundles.Stop()`, which uses null-conditional calls throughout. This removes a throw, and nothing was relying on it.
- **Hardening record:** no caller reassigns `Lock` today. The hazard is a second `Register()` replacing the lock while another thread holds the old one. The fix removes that path. It is not a reproduced bug.
- Out of scope, recorded as a follow-up: `Container.Bot` is still settable (`TrainingNullWindowTests` writes it).

## P2 batch B — live check (reported by the user)

The user reported that the batch B live checks passed, including the PERF-02 / PERF-03 list. The user did not name the build tested. The last code commit in batch B is `9f226e5` (CI `51915474555`, 319/319). Recorded as reported.

## P2 batch C — DOC-01, DOC-02, DEP-01, DEP-02 fixed; DAT-03 proposed; DEP-03 documented

**Red and fix:**
- Red `8325330`: `tests/RSBot.Core.Tests/DocsAndScriptConsistencyTests.cs`, four text checks. CI `51918013314`: 4 failed, all four named by the new per-test annotations (first use of the `windows-build.yml` change below).
- Fix `3ae8d06` (DOC-01, DOC-02, DEP-02, DEP-01). CI `51918497097`: 323/323 green, CSharpier passed, Release 806 and Debug 808 warning lines (unchanged).
- Correction `76a8c2b` (DEP-02). CI `51919066064`: 323/323 green.

**DOC-01:** `PlayerConfig.Save` documented an editing-scope no-op. The code has no such check (`8a155b7` removed the window). The doc now states the real behaviour: it logs, and fires `OnSavePlayerConfig` only when the write succeeded. The `<param name="file">` tag on a method with no parameters is also removed. (XML documentation is not generated, so the tag was not a warning.)

**DOC-02:** `docs/phase4-live-validation.md` section 1 is marked as no longer runnable from the UI. The Configure path, the "Config dialog live status bar" text, and the `Save Character Config` step are removed. That button no longer exists in code. The step now says "save it" and does not name a button. **Not re-verified:** whether a save still pushes `reload_config` to a running client. That is a live-check item.

**DEP-02 (verified by reasoning and a local git check; the workflow step was not run):**
- Before: `git describe --tags --abbrev=0` fails with exit 128 on a repository with no tags. The error is not checked. The change range `..HEAD` is empty, so `has_new_commits` is false for a scheduled run and true only for a manual run.
- A local test confirmed that `git log ..HEAD` returns 0 commits, and that `git describe` exits 128 with no tags.
- My first change treated a tagless repository as all-new history. That would have started scheduled releases on a tagless repo. `76a8c2b` restores the rule exactly: no tags means no change list, so only a manual run proceeds. Both paths are now explicit in the step.
- The fork has 0 tags (`gh api repos/mareaqueen101-wq/s/tags`), so this path applies to the fork today.

**DEP-01:** `build.ps1` now declares `[switch]$Force`. It lists the running `OasisBot` and `sro_client` processes. Without `-Force`: if input is redirected, it writes an error and exits 1; if interactive, it asks `[y/N]` and exits 1 on anything but yes. Nothing is stopped without a yes or `-Force`. CI runs the script with no such processes, so CI is unchanged. **Not run here** (no PowerShell on this sandbox). Live check: run `scripts\build.ps1` with OasisBot open, answer no, and confirm the bot keeps running.

**`windows-build.yml` (failed test names):** commit `e6482b7` changed only the Core test failure path. It parses the failed names from xUnit's `failed <name> (<time>)` lines (ANSI removed), prints one `::error title=Failed test` annotation per name (up to 50), and appends the full list to the job summary. The old combined message is still printed. `contents: read` is unchanged. Verified by CI `51918013314`: four separate `Failed test` annotations.

## P2 batch C — live checks (reported by the user)

The user reported these live checks as passed. Recorded as reported. The agent did not run them.

- **DEP-01:** `scripts\build.ps1` run with OasisBot open; answered no; the bot kept running. **Pass.**
- **DOC-02:** a save still pushes `reload_config` to the running client. **Pass.**
- **DAT-03:** a character's `Characters/<id>.json` was removed by hand. One named warning appeared with defaults in use. A newly added character did not warn. **Pass.**

Result: DEP-01, DOC-02, and DAT-03 are fixed and live-verified. DEP-02 stays not live-verified until release.yml is on `main`.

## DAT-03 — approved and fixed

**Approval (user):** approved as proposed, with three conditions: the warning names the character and the file path and says defaults are in use; "once" means once per app session; warn only for a missing file, and keep the unreadable and corrupt paths as they are. Check that a newly added character never warns.

**Red:** `a9e3125`, `tests/RSBot.Core.Tests/CharacterConfigMissingFileTests.cs` (4 tests). CI `51920806540`: 3 failed, named above. Two guard tests (saved character; empty file) passed, as intended.

**Test change (approved behaviour):** `MultiCharPhase4Tests.CharacterConfigStore_MissingConfiguration_DoesNotCreateCorruptBackup` asserted `Assert.Null(warning)` for a missing file. That is the silent behaviour DAT-03 changes, so the assertion now expects the warning. The no-backup assertion is unchanged.

**Fix (`8d92524`):** `CharacterConfigStore.LoadConfiguration`. The read lambda records whether the file is missing. A missing file returns defaults with the warning `Character config '<id>' has no file at '<path>': using default settings.` The warning is emitted only the first time a path is seen in this process (a static `ConcurrentDictionary` keyed by path). Empty, unreadable (`IOException`), and corrupt files keep their existing branches. `BotManager.AddCharacter` writes the config before the manifest entry, and the delete path removes the entry before the file. Both sites now carry a comment stating that order. Neither path calls `LoadConfiguration` before the first save.

**Checked:** the `BotManager` callers (`SyncConfigurationFromLiveSession`, `UpdateSettings`, and the sync for an updated character) log a non-empty warning with `Log.Warn`. The existing tests that load existing files are unaffected: the retry tests, the Phase3 concurrency test, and the MultiChar corrupt-file test.

**Live check:** a character whose `Characters/<id>.json` has been removed by hand shows one warning in the log, names the file, and runs on defaults. Adding a new character shows no warning.

**Not changed:** orphan config files are never deleted automatically. Reporting them is a follow-up.

## DAT-03 — original proposal (kept for reference)

**Audit claim:** a crash between the config write and the manifest write leaves the manifest pointing to a missing config, or the reverse.

**What the code does (checked):**
- Add (`BotManager.AddCharacter`): writes the config first, then adds to the manifest and saves it. A crash in between leaves an orphan `Characters/<id>.json` that no manifest entry references. The character is simply not added.
- Delete: removes the entry and saves the manifest first, then deletes the file (`DeleteConfiguration`). A crash in between leaves an orphan file.
- Settings update: writes the config only.
- Legacy migration: writes configs one by one; the manifest is saved afterwards by the caller. A crash leaves orphans only.
- So the audit's manifest-first case does not happen on these paths.

**The real residual gap:** `LoadConfiguration` returns default settings with **no warning** when a listed character's file is missing (`CharacterConfigStore.cs`, the `File.Exists` and empty-file paths). The character then runs on defaults, and a later save writes those defaults. This is the audit's "present but empty" case.

**Proposed fix (smallest):**
1. Keep the write order. Add a comment at each site that states the invariant (config before manifest on add; manifest before file on delete).
2. In `LoadConfiguration`, when the file does not exist, set `warning` to "Character config '<id>' has no file; default settings are in use." Still return defaults. Warn once per character per process, using the same once-per-key approach as `ErrorLogOnce`, so a repeated load does not spam the log.
3. Do not delete orphan files automatically. Reporting them is a follow-up; it is not in this change.
4. Confirm each `LoadConfiguration` caller logs a non-empty warning (the `BotManager` callers do). Check that a brand-new character is not loaded before its first save.

**Tests (test-first, using temp directories):** `LoadConfiguration_WhenFileMissing_ReportsAWarning` (red today: the warning is null), and `SaveThenLoad_ReportsNoWarning` (green; a regression guard).

**Decision needed:** approve steps 1–4, or close DAT-03 as "mitigated by the write order; residual warning only" with no code change.

## DEP-03 — submodule pin policy (documented)

- `.gitmodules` sets `branch = main` for `SDUI`. That is a hint for `git submodule update --remote`, not the build's pin.
- The build's pin is the gitlink in the tree: `a965d1943ba19e66171d82bab507f788f8d13f72`. CI uses `submodules: recursive`, which checks out the gitlink. The CI toolchain line prints the SDUI commit, and it matches the gitlink.
- Rule: move the pin on purpose. Run `git -C SDUI fetch`, then `git -C SDUI checkout <sha>`, then `git add SDUI`, and commit with the reason. Do not run `git submodule update --remote` before a release, and do not commit a moved pin without a CI run.

## CI warning count: batch B +6 — not identified

- Release went 800 → 806 and Debug 802 → 808 at `c4f9e0a`. The rise is in the first commit that added the batch B tests and the `IsPacketThread` seam.
- Every warning count so far is even. That fits MSBuild printing each warning twice (in the compile output and in the end-of-build summary), which would make six lines about three unique warnings.
- The CI annotations show at most 20 warnings per run, and the visible ones are existing `RSBot.NavMeshApi` warnings. The new ones are not among them.
- Job logs and build output are not reachable from this sandbox. Reading `EventManager.cs` (the seam), `EventManagerDiagnosticsTests.cs`, and `PacketRegistrationTests.cs` did not show a compiler-warning pattern. The test project has nullable disabled. An xUnit analyzer warning is possible but **unverified**.
- **Status: not identified, not fixed.** To identify it, run on a Windows machine: `msbuild OasisBot.sln /p:Configuration=Release /p:Platform=x86 | findstr /C:": warning "` and send the lines that do not mention `RSBot.NavMeshApi`. Note that `scripts\build.ps1` stops `OasisBot` and `sro_client`; use the msbuild command above to avoid that.

## Audit register (every audit ID, final status for this report)

Status key: **Fixed; live passed** (the user reported the live check); **Fixed; not live-verified** (CI only, or the live path cannot run yet); **Not reproduced** (the audit's bug did not reproduce; any hardening is noted); **Deferred** (decision in force); **Covered by X** (fixed through another ID); **Open**; **Not a defect** (INFO in the audit).

| ID | Pri | Status | Commits / note |
|---|---|---|---|
| SEC-01 | P0 | Fixed; not live-verified | `0126997`. The checklist has no migration step. Downgrade risk is in the release checklist. |
| SEC-02 | P0 | Fixed; not live-verified | `ec0f944`, `2b335ff`, `4fc976c`, `fd04822` (fork). Notify-only. An end-to-end check needs a stable fork release. |
| SEC-03 | P1 | Fixed; not run (by design) | `484374a`. Pinned to `727a6f47…`. Never run. |
| DAT-01 | P1 | Fixed; not live-verified | `717bb25`, `bb4b212`. |
| SIL-01 | P1 | Fixed; not live-verified | `717bb25`. |
| SIL-02 | P1 | Fixed; not live-verified | `717bb25`. |
| DEF-01 | P1 | Fixed; not live-verified | `4151fca` and related. `TryGetEntities` stays always-true (accepted, documented). |
| DEF-02 | P1 | Fixed (guard); not live-verified | `730a15f`. The real window is `Bundles.Loop.Config`. |
| DEF-03 | P1 | Fixed (guards); audit NRE **Not reproduced** | `730a15f`. `Area` is a struct, so the null case is the default value. The real window is `Container.Bot` before `Register()`. Checklist step 1 passed. |
| DEF-04 | P1 | Fixed; live passed (checklist 4–5) | `aa8f101`. 10 s window. No clearing on death or target change (decision). |
| PERF-01 | P1 | Fixed; live passed (checklist 6–7) | `391c228`. |
| TEST-01 | P1 | Fixed; live passed (checklist 8) | `16926fc`, `454b81e`, `35c1235`, `e11239a`. |
| UX-01 | P2 | Fixed; live passed (batch A) | `c361487`. |
| DEF-07 | P2 | Fixed with UX-01; live passed (batch A) | `c361487`. |
| DEF-05 | P2 | Fixed; live passed (batch A); wrap not observed directly | `60254b6`. |
| PERF-04 | P2 | Fixed; live passed (batch A) | `5305230`. |
| PERF-02 | P2 | Fixed; live passed (batch B) | `2072521`. `Player.cs:734` is out of scope and recorded separately. |
| PERF-03 | P2 | Fixed; live passed (batch B) | `b9f729e`. Pet pickup while stopped is kept, by design. |
| DEF-06 | P2 | Fixed; live passed (batch B) | `1edde60`, `bd9bae9`. |
| SIL-03 | P2 | Fixed; live passed (batch B) | `925fff2`. |
| CODE-01 | P2 | Fixed (hardening); audit bug **Not reproduced**; live passed (batch B) | `9f226e5`. |
| DAT-02 | P2 | Covered by SEC-02; not live-verified | `2b335ff`. `releases[0]` is no longer used. |
| DOC-01 | P2 | Fixed; doc only (no live check needed) | `3ae8d06`. |
| DOC-02 | P2 | Fixed; live passed (user report, batch C) | `3ae8d06`. |
| DAT-03 | P2 | Fixed; live passed (user report, batch C) | `a9e3125`, `8d92524`. Orphan files: no code path reports them; deletion is not automatic. |
| DEP-01 | P3 | Fixed; live passed (user report, batch C) | `3ae8d06`. |
| DEP-02 | P3 | Fixed; not live-verified | `3ae8d06`, `76a8c2b`. release.yml is not on `main`, so its path has not run. |
| DEP-03 | P3 | Open (pin policy documented; no code) | The gitlink pin is `a965d19`. A pin move is a deliberate step. |
| Finding 1 | own | Fixed; live passed (checklist 2–3, `2548f65`) | `6958574`. |
| Finding 2 | own | Open | `Start` before `OnEnterGame`. The "Please configure…" message is pre-existing. |
| Finding 3 | own | Open | `Position.X == 0` is treated as unconfigured. |
| Finding 4 | own | Open | If the active area is cleared or deactivated, `Botbase.Reload()` logs an error and keeps the previous `Area`. The walk-back check (`LoopBundle.cs:177-178`) keeps using it until restart. Changing to a different active area does update it. |
| ENH-01 | roadmap | Covered by SIL-01 and DAT-01 | |
| ENH-02 | roadmap | Deferred (out of scope per the DEF-04 decision) | |
| ENH-03 | roadmap | Covered by PERF-01 | |
| ENH-04 | roadmap | Deferred (signed updates; decision 3) | |
| ENH-05 | roadmap | Covered by SEC-01 | |
| ENH-06 | Wave 2 | Open (typed events); mismatch logging is covered by SIL-03 | |
| ENH-07 | roadmap | Open | Crash-restart policy. |
| ENH-08 | roadmap | Covered by DEF-05 | |
| SEC-04 | P2 (table) / Wave 3 (plan) | Open (plugins load with full trust, by design) | `PluginManager.cs:104`, `BotbaseManager.cs:94`. The two sources disagree on priority. |
| SEC-05 | P3 | Open (needs verification) | Predictable pipe names. |
| SEC-06 | P3 | Open | `DebugEnvironment` runtime flag unlocks loopback updates. |
| UX-02 | P3 | Open | Update rate limit uses local time. |
| UX-03 | §11 | Not reproduced (cosmetic) | `TrainingBase.Start()` calls `Stop()` and then ends. Nothing runs after it. The worker exits on the cancelled token before its first `Tick()`. A missing `return` is a code-clarity issue only. |
| UX-04 | §11 | Open (not reviewed) | |
| UX-05 | §11 | Open (not reviewed) | |
| API-01 | §12 | Open (not reviewed) | |
| API-02 | §12 | Open (not reviewed) | Heartbeat 10 s versus a 1 s telemetry interval. Possible false child failures under GC pause. |
| API-03 | §12 | Open (not reviewed) | |
| CODE-02 | P3 | Open | `Log.Fatal` used for recoverable errors. |
| CODE-03 | P3 | Open | |
| DAT-04 | §13 | Open | `Config<T>` creates and saves a default file when the file is missing. The character-store case is covered by DAT-03. |
| DAT-05 | INFO | Not a defect (no action) | PK2 Blowfish is game-format-mandated. |
| PERF-05 | Wave 3 | Open | Per-tick LINQ allocations. |
| PERF-06 | Wave 3 | Open | `DynamicInvoke` per listener. |
| PERF-07 | INFO | Not a defect (no action) | SDUI renderers are out of scope. |
| INC-01 | §17 | Fixed (root cause of DEF-04) | |
| INC-02 | §17 | Open | `SpawnedEntity.cs:292` TODO. Needs owner review. |
| INC-03 | §17 | Open | `Packet.cs` dispose TODOs. No leak today. |
| INC-04 | §17 | Open | Alchemy feature gap (documented). |
| INC-05 | §17 | Open | `Main.cs:119` TODO. Clarify or remove. |
| INC-06 | §17 | Open | Known limitation (ground teleporter positions). |
| INC-07 | §17 | Open | Known limitation (trade unstack and stuck detection). |
| INC-08 | §17 | Open | Confirm that the `MoveTo` IPC removal (`8a155b7`) is intended. |
| INC-09 | §17 | Open | Deliberate scope reduction; the roadmap decides whether to restore a settings editor. |
| INC-10 | §17 | Open (needs verification) | Runtime key writes into language files. Confirm inert in Release. |
| FEAT-01 | roadmap | Open (not started) | Per-character settings editor. |
| FEAT-02 | roadmap | Open (not started) | NDJSON session journal. |
| FEAT-03 | roadmap | Open (not started) | Watchdog auto-recovery. |
| FEAT-04 | roadmap | Open (not started) | Offline release-notes cache. |
| FEAT-05 | roadmap | Open (not started) | Headless CLI parity. |
| FEAT-06 | roadmap | Open (not started) | First-run consent page. |

**Other items not in the audit table:**
- `Player.cs:734` `MoveTo` sleep blocks the bot tick. Out of scope (PERF-02 decision). Open.
- Nightly notices, last-seen state, and same-day build identity: Deferred (decision 5).
- SEC-02 reads only the first 100 releases. Open (recorded in the release checklist).
- `_tmp_csharpier_format.yml`: GitHub still lists this workflow (id `456763214`). No file is on any current branch. It last ran on `arena/191c619f-s` (run `49842778049`, success, 2026-12-16). A merge of this branch does not bring it. Removing it is a user decision. Open.
- Batch B warning rise (Release 800 to 806, Debug 802 to 808): cause not identified. Open.
- Benchmark flake: mitigated, cause unproven. Open.
- `618f17f` `Start_WithoutActiveArea` failure: cause unknown. Open.
- `MissingLootConfig_DoesNotPickUp` not confirmed by name. `LoopBundle.cs:51` not verified live. Open.
- `Container.Bot` is still settable (tests write it). Open.
- `SetBotbase(null)` during a running worker makes `Tick()` throw. The worker logs Fatal and exits. No caller does this today. Open.
- `scripts/mock_updater.py` marks its release prerelease, so the Debug mock no longer prompts. Debug only. Open.
- Berserk buff limitation (TEST-01): may trigger on target selection before the first hit. Open.


## CI tooling — failed test names

`windows-build.yml`, Core test failure path (`e6482b7`): every failed test name is printed as its own annotation, and the full list is in the job summary. Verified by CI `51918013314`. `contents: read` is unchanged.

## Release plan (written, not executed)

No release, dispatch, merge, or `main` change has been made. Each step needs your approval first.

### Release blockers (ranked)

1. **release.yml is not on `main`.** GitHub registers and schedules workflows only from the default branch. Until it is there, the Release button does not exist and a dispatch cannot run. Needs your decision (see the plan below).
2. **The target-commit fix is only on this branch** (`b6170e2`). It arrives with blocker 1. Until a stable release shows the tag at the built commit, the checklist item stays open.
3. **The SEC-01 downgrade notice must be in the release notes.** Checklist item, not code. Older builds overwrite `autologin.data` with an empty list after the new build has written it.
4. **Version choice.** Use `2.10.2` or higher. The installed build is 2.10.1, and the updater offers only a higher stable tag.
5. **Unsigned installers are accepted** (decision 3). Users install manually from the release page.

After publishing, verify SEC-02 end to end (step 8). It is not a blocker to publish, but it is the only check of the updater's notify path.

### Exact steps to publish the first stable release (after blocker 1 is cleared)

1. Confirm the `main` commit to build. Check `git ls-remote origin refs/heads/main`. Confirm that the `windows-build.yml` run on that SHA is green (match `headSha`).
2. Confirm the fork has no `2.10.2` tag: `gh api repos/mareaqueen101-wq/s/tags`.
3. GitHub → Actions → **Release** → **Run workflow**. Set **Use workflow from** to `main`. Set `version` to `2.10.2`. Leave `version` without a `v` (`versioner.py` rejects it). **Uncheck `prerelease`** (it defaults to checked). Do not run from another branch.
4. What the run does: the guard passes because `main` has source. A manual run always proceeds, even with no tags. The run bumps `OasisBot.csproj` and `scripts/OasisBot.iss` to `2.10.2`, and pushes a `Version 2.10.2` commit to `main`. It builds the portable zip and the Inno Setup installer. It records the bump commit SHA and creates the release with tag `2.10.2` at that SHA.
5. Edit the release notes. Add the SEC-01 downgrade notice and the unsigned-install note. Keep the release marked as a stable release.
6. Verify the release: `gh release view 2.10.2 --repo mareaqueen101-wq/s --json tagName,isPrerelease,isDraft,targetCommitish,assets`. Expect `isPrerelease: false`, `isDraft: false`, and two assets (`OasisBot-Portable-2.10.2.zip`, `OasisBot-Setup-2.10.2.exe`). Check `git ls-remote --tags origin` shows `2.10.2` at the bump commit from step 4.
7. Verify the build: the installed app reports version `2.10.2` (`InformationalVersion`).
8. Verify SEC-02 live. On a 2.10.1 install, the updater should show 2.10.2 and open `https://github.com/mareaqueen101-wq/s/releases/tag/2.10.2`. It must not download or run anything. With no newer release, it stays quiet.
9. There are no scheduled runs (the schedule was removed in `a460958`). The updater ignores any prerelease a manual run might create.

### What moving release.yml to `main` would change (option B, chosen by the user)

**Correction (this turn):** the earlier note said the histories were unrelated. That was wrong. The clone was shallow, so `git merge-base` found nothing. After `git fetch --unshallow`, `main` (`7896215 Initial commit`) is an ancestor of the branch. The GitHub compare API agrees: `main...arena/2976d879-s` at `a87afe9` was `ahead_by` 235, `behind_by` 0. The PR (`#1`) at `ea2b8d1` has 237 commits and 1201 changed files (+153415 / -1; the `-1` is the `# s` line in `README.md`). No `--allow-unrelated-histories` is needed.

What the merge adds to `main`:
- All 237 commits of this branch, including the history of `arena/191c619f-s`.
- `README.md` changes from `# s` to the full OasisBot README. It links to the official project's site, Discord, issues, and releases. Those links are the branding follow-up; they were not changed.
- The `SDUI` submodule pointer (`a965d19`), all workflows, scripts, docs, and tests.

Workflows and triggers that would be active on `main` after the merge:
- **release.yml:** a manual dispatch only (Release button). **The schedule was removed in `a460958`**, so there are no scheduled runs.
- **windows-build.yml:** on every push to `main`, every PR to `main`, and dispatch. It is CI only and does not release.
- **pull_request.yml:** a build on every PR to `main`.
- **docs.yml:** on a push to `main` that changes `docs/**`. The merge itself adds `docs/`, so **the merge push triggers a Pages deploy.** Pages is not enabled on the fork (`/pages` returns 404), so the deploy is expected to fail until Pages is enabled.
- **clean_nightlies.yml:** dispatch only, pinned to `727a6f47…`. It keeps the 2 newest prereleases and cannot delete a stable release.
- **Schedules activated:** none.
- `_tmp_csharpier_format.yml` (registered by GitHub, no file on this branch) is unaffected.

**Undo:**
1. Revert the merge commit on `main` with a new commit (`git revert -m 1 <merge>`). Do not force-push `main`. This removes the workflows and the docs.
2. For an immediate stop with no file change: Actions → each workflow → **Disable workflow**.
3. Tags or releases created by a run are not reverted by a commit. Delete them by hand (`gh release delete <tag> --cleanup-tag --repo mareaqueen101-wq/s`).
4. If Pages was enabled, disable it in Settings.

**Decision needed:** none for the merge plan; the user will merge the PR. Option A (workflow file only) was not chosen. It would have left scheduled red runs, and the schedule is now removed.


## Release 2.10.2: failed run 51955194451 and the changelog step (2026-12-26)

**Corrections to the record**
- **Dispatch of run `51955194451`.** The user states that the assistant dispatched it from `main` ("Dispatching now"). The session notes this turn did not contain that dispatch, and the reply before this one said they showed none. Recorded as the user's account; not verified from the notes. GitHub confirms the run: `workflow_dispatch` on `main` at `28d6e9a`, created 2026-12-26T13:35:07Z, conclusion `failure`.
- **Changelog job in `6bd9bf3`.** The assistant added a `changelog-script` job to `windows-build.yml` without the user asking for it. Its commit message said the job would fail on the current script, for a reason that had not been checked: `generate_changelog.ps1` and the release call had not been read. Reverted in `e84114f`. The cancelled run was `51955893598`. `e84114f` run `51955989553` is green and has the Windows artifact.

**What the failed run did**
- Steps before "Create changelog" passed. That step failed with exit 1. The job log is not downloadable, and the annotation shows only the exit code.
- The "Version 2.10.2" step had already pushed `9421910` to `main`, changing only `Application/OasisBot/OasisBot.csproj` and `scripts/OasisBot.iss`. No build, tag, or release was created. Origin has no tags.
- Decision (user): do not revert `9421910`, and do not bypass the changelog step. Fix the script (Option 1).

**Diagnosis (not yet confirmed by CI)**
- `generate_changelog.ps1` calls `gh api repos/.../commits?per_page=100 --paginate` and pipes the output to `ConvertFrom-Json` inside a `try`. The paginated output is several JSON arrays in sequence. The history has 250 commits, so there are 3 pages. A parse failure reaches the `catch`, which calls `Write-Error`. Under the `pwsh` step's stop preference, that ends the step with exit 1.
- The fix would use `gh api --paginate --slurp`, which returns one JSON array of pages. An empty `commit_log.md` must fail the job.
- If the job passes on the current script, this diagnosis is wrong and work stops.

**CI result of the red test (`ebcebf7`, run `51957749827`, job `160643849500`) — diagnosis wrong**
- The "Create changelog" step failed with: `Cannot bind argument to parameter 'BaseSha' because it is an empty string.` The script stops at parameter binding: `[Parameter(Mandatory = $true)] [string]$BaseSha` rejects an empty string. The paging and parse logic never runs.
- The diagnostic step raised no error annotation, so `ConvertFrom-Json` parsed the paginated output. The paging theory is withdrawn. The step's printed lines are in the job log, which cannot be downloaded through the API here.
- The failed release run `51955194451` stopped at the same step. With no tags, `release.yml` passes `-BaseSha ""`, so the release hits this error before any build. The earlier entry "Fixed in `generate_changelog.ps1`" was wrong: the empty-base path was added but the mandatory attribute blocks it.
- Work stopped here, as the user required when the diagnosis is wrong. No fix pushed. Waiting for the user's decision.

### Changelog fix (2026-12-26): results by run

Test-first, each step on the branch. All runs are `Changelog script (real run, full history)` unless noted.

| Commit | Run | Result |
|---|---|---|
| `ebcebf7` (red test) | `51957749827` | Failed: `Cannot bind argument to parameter 'BaseSha' because it is an empty string.` Paging theory withdrawn (diagnostic step raised no error). |
| `c4223d3` (fix: `[AllowEmptyString()]`, still mandatory) | `51958724722` | Script passed. Check failed on the `|` subject. |
| `ce3ce24` (red tests) | `51958848643` | Red, each for its own reason: gh fallback wrote no warning; git failure did not fail the script; `|` entry altered. |
| `adf3071` (red: check shows the actual line) | `51958951969` | Actual line for `00967f5`: `- [Anchor Protection right-column groups Top](...)`. Subject truncated at `|`. Confirmed. |
| `8876147` (fix) | `51959058497` | Check passed (256 entries). Fallback passed. Git-failure step failed with no annotation. |
| `7b0cf91` (step ends after its checks; reports LASTEXITCODE) | `51959657693` | **All six steps pass.** 257 entries, 46,958 characters (limit 125,000). Git-failure notice: `LASTEXITCODE is 128`. |

- **Why the git-failure step failed in `8876147`:** the expected git failure leaves a non-zero `LASTEXITCODE`, and the runner's pwsh step ends with it. The assertion had passed. The step now exits 0 after its checks. The changelog script itself is unchanged on this point.
- **Fixes in `8876147`:** subjects are split at the first `|` (ConvertFrom-Csv cut `00967f5`); a failed `gh api` call warns and falls back to git author names (it was silent before); a failing `git log` throws (it wrote `No new commits` with exit 0 before).
- **Still mandatory:** `BaseSha` keeps `[Parameter(Mandatory = $true)]`, with `[AllowEmptyString()]` added.

### Re-run of 2.10.2 with the version already bumped (checked, not dispatched)

- `scripts/versioner.py --version 2.10.2` on the `origin/main` files (from `git archive`, in `/tmp`): no change. Files are LF in git; the check was on LF.
- `git-auto-commit-action` at `b863ae1` (`entrypoint.sh`): when `git status` is clean it prints `Working tree clean` and exits 0. It does not reach its `git fetch --depth=1`.
- Changelog on the re-run: the whole history (`HEAD`). CI shows 257 entries and 46,958 characters on this branch, under the 125,000 limit.
- **Risk for future version-bump runs (not fixed):** when files change (a bump), the auto-commit step runs `git fetch --depth=1`, which cut a full clone to one commit in a local test. The changelog that follows would list only the bump and the tip. The re-run is not affected. Fixing this needs `release.yml` on `main` (for example `skip_fetch: true`, or building the changelog before the bump). Needs a decision.

### Release notes (verified against the code; not committed)

- Corrected text: `/tmp/release-notes-2.10.2-corrected.md` (outside the repo). Corrections: berserk combat rule applies only to "when full"; buffs rule applies only with "cast buffs between attacks"; the "No training area" bullet removed (existing behaviour, not a fix); the update link is `/releases/tag/<version>`; "locked by antivirus" removed (unverified example); timer and dismount wording softened; the live validation guide bullet removed (the guide is not in the repo).

### Progress file tracking

- `REMEDIATION_PROGRESS.md` is kept as an untracked local copy (removed from the index in a later commit; `.git/info/exclude` on this clone). The PR's net diff does not include it. Its earlier commits remain in the branch history.

## Branch reset log

Each occurrence of the local branch ref or index falling back to the base commit `3dd4b24`. The rule: at the start of each turn, compare HEAD with origin. If they differ, verify the working tree byte for byte against origin, keep a backup ref, and only then reset.

1. **Earlier occurrence (details not preserved).** Recorded in the session memory as a "HEAD-reset recurrence". No date or SHA was kept.
2. **2026-12-19, prior turn.** The reflog shows a clone from `7896215`, then `checkout: moving from main to arena/2976d879-s` at `3dd4b24`. The local branch was at `3dd4b24`, while the working tree and origin were at `f24a92a`. The check compared all 1183 origin blobs with the working tree (all identical, no extra files). Then `git reset origin/arena/2976d879-s` (mixed) to `f24a92a`. **No backup ref was created before this reset.** This did not follow the rule. Because the tree was verified, no work was lost.
3. **2026-12-19, an earlier turn.** At the start, HEAD equalled origin (`9a8620e`) and the tree was clean. No reset was needed.
4. **2026-12-19, next turn.** The local branch was at `3dd4b24` again, and origin was at `2548f65`. 107 files showed as changed. Verification: 1188 origin blobs compared byte for byte with the working tree (all identical, SDUI submodule excluded, no extra files). Backup refs were created **before** the reset: `refs/backup/arena-2976d879-pre-reset-2548f65` (origin commit) and `refs/backup/arena-2976d879-localhead-3dd4b24` (the stale local HEAD). Then `git reset origin/arena/2976d879-s` (mixed). Status is clean at `2548f65`.

Backup ref before any future reset: `git update-ref refs/backup/arena-2976d879-$(date +%s) HEAD`.

## Rechecks (this turn, after the batch C report)

- **History claim corrected.** The clone was shallow, so `git merge-base origin/main HEAD` returned nothing. After `git fetch --unshallow origin`, `origin/main` (`7896215`) is an ancestor of the branch. The compare API shows `main...arena/2976d879-s` at `a87afe9`: ahead 235, behind 0. The PR at `ea2b8d1` has 237 commits and 1201 changed files. The earlier "unrelated histories" statement was wrong and is withdrawn.
- **schedule removed (`a460958`).** `release.yml` is manual dispatch only. `ReleaseWorkflowTests.Release_IsManualOnly_WithNoScheduleTrigger` asserts no `schedule:` and no `cron:`. CI run `51927130655` was in progress at this entry; see the log entry for the result.
- **Finding 4 re-checked.** Trigger: the active area is cleared or deactivated (not changed to another area). `Botbase.Reload()` (`Botbases/RSBot.Training/Bot/Botbase.cs:45-61`) then logs "No active training area found!" and returns without clearing `Area`. Two readers disagree: the walk-back check uses the stale `Container.Bot.Area` (`LoopBundle.cs:177-178`), while `NavigationManager.CalculatePathToTrainingArea` reads the live active area and returns null. Result: the bot can keep walking to the removed area's position until restart. A different active area is picked up correctly.
- **UX-03 re-checked.** `TrainingBase.Start()` (`TrainingBase.cs:99-112`) ends after the `Kernel.Bot.Stop()` branch, so no code runs after `Stop()`. `Kernel.Bot.Stop()` sets `Running = false` and cancels the token. `Bot.RunAsync` calls `Botbase.Start()` once, then its loop checks the cancelled token before any `Tick()`. So the audit's stated concern does not occur. Status: not reproduced. A `return` would be a clarity change only, not a fix.
- **Release notes drafted:** `release-notes/2.10.2.md`. The workflow sets the release body to `commit_log.md`, so after the run, replace the body with this file.

## Log
- Rechecks (this turn): unshallowed clone; history claim corrected (main is an ancestor, 235 ahead, 0 behind). schedule removed from `release.yml` (`a460958`). Finding 4 and UX-03 re-checked (see Rechecks). Release notes drafted (`release-notes/2.10.2.md`). PR to `main` opened for the user to merge.
- P2 batch C live checks reported by the user: DEP-01 pass, DOC-02 pass, DAT-03 pass. Recorded as reported. Audit register rebuilt so every audit ID has a status. Release plan and release.yml-to-main plan written (not executed). Stale notes corrected: fork release state (0 releases, 0 tags) and the target-commit line. CI on `2917c8b` (`51921747830`) green. No code changes, no dispatch, no merge, no release.
- P2 batch C, DAT-03 (2026-12-26): approved by the user with three conditions (see the section). Red `a9e3125` → CI `51920806540`: 3 named failures. Fix `8d92524` → CI `51921256809`: **327/327 green**, CSharpier passed, warning lines unchanged. One existing assertion changed on purpose (`MultiCharPhase4Tests`, missing file now warns). No reset in this turn.
- P2 batch C (2026-12-26): batch B live checks recorded as reported by the user. `e6482b7`: failed test names printed per test in `windows-build.yml`. Red `8325330` → CI `51918013314`: 4 failed, all named, all shown as separate annotations. Fix `3ae8d06` → CI `51918497097`: 323/323. Correction `76a8c2b` (DEP-02, keeps the no-tag rule) → CI `51919066064`: 323/323. Warning +6 not identified (see its section). DAT-03 proposed, awaiting approval. DEP-03 documented. The reflog shows no reset this turn.
- P2 batch B, CODE-01 (2026-12-26): approved by the user with conditions (verify the test reference, init where declared, confirm nothing depends on the null `Lock` before `Register()`, record as hardening). Red `2373e21` → CI `51914966602`: 2 of 319 failed, both named. Fix `9f226e5` → CI `51915474555`: **319/319 green**, CSharpier passed, warning lines unchanged.
- P2 batch B (2026-12-26): HEAD matched origin at the start (the push was a fast-forward). Reflog shows no reset this turn. **No new reset occurrence.** Red `c4f9e0a` → CI `51912477865` (6 of 317). Fixes `1edde60`, `925fff2`, doc `7de46e2` → CI `51912982007` (1 test defect). Test fix `bd9bae9` → CI `51913447133`, **317/317 green**. Warning lines rose by 6 from the red commit (cause not determined). CODE-01 proposed, not edited.
- PERF-02 / PERF-03 log: the PERF-02 fix is `2072521` and the PERF-03 fix is `b9f729e`. The earlier note that combined them under `b9f729e` was wrong.
- P2 batch A (this turn, 2026-12-19): branch state: HEAD `40c8904` matched origin when batch A started. The reflog shows no reset after `40c8904` (occurrence 4 was before that commit). **No new occurrence in batch A.** Red `771faa2` → CI `51908412233` (harness failure on the lifecycle test; see batch A). Harness fix `1526195` → CI `51909016714` (valid reds: `ElapsedSince_AcrossMaskedWrap_ReturnsRealDelta`, `Stop_WithNullBotbase_StillStopsRunningWorker`, `Start_StopThenStart_WhileWorkerFinishing_EndsRunning`). Fixes `60254b6`, `5305230`, `c361487` → CI `51909535689`, 300/300 green.
- CI note: the push-run for `40c8904` (docs-only, `51908033092`) shows `cancelled`. It was superseded by the next push (`771faa2`). It was not re-run and is not a test result.
- Artifact download for `core-test-output` fails at the blob layer (`51909016714` run). Annotations used instead.
- DEF-04: seam and red `f915b0f` (CI `51841931722`: 2 of 267 failed, named: `AttackingPlayer_AfterMemoryWindow_IsFalse` and the benchmark flake). Build failure `eda16be` (CS0102). Fix `aa8f101` → CI `51843002391`, 267/267.
- PERF-01: red `e23fe1f` → CI `51843512793`, 3 of 271 failed (named: `TryRequest_WithoutReply_DoesNotBlock`, `TryRequest_WithinCooldown_SendsOnce`, `TryRequest_WhenRequestFails_DoesNotThrow`). Fix `391c228` → CI `51844121345`, 271/271.
- Finding 1: seam `cd37c76` → CI `51844747574`, 3 of 277 failed (2 intended AreaRules reds plus the benchmark flake). CSharpier fix to the test `e7b841d` → CI `51845232528`, 2 failed (both intended by name). Fix `6958574` → CI `51845893739`, 277/277.
- `Start_WithoutActiveArea` (read-only check, no rerun): the only test writers of `Kernel.Bot` and `Container.Bot` are in `TrainingNullWindowTests`, which is in `GlobalConfigIsolation`. No other test reads them. `EventManager.InvokeSafely` catches listener exceptions and logs them with `Log.Fatal`, so it does not rethrow. `Dispose` restores both statics. The cause of the earlier `618f17f` failure is still unproven. The collection isolation (`e99ce8c`) has been green since.
- Benchmark flake: `f24a92a` (docs only) CI `51847026058` failed on N=1 (329 ms, p95 1640 ms). User decision: warm-up ping only, threshold unchanged, log warm-up and max ping. See its section.
- Branch state, 2026-12-19: the local branch ref and index had been reset to the base commit `3dd4b24` while the working tree and origin were at `f24a92a`. Before any reset, all 1183 origin blobs were compared byte for byte with the working tree, and no extra files were found. Then `git reset origin/arena/2976d879-s` (mixed). Status is clean at `f24a92a`.
- Benchmark warm-up `5c67a83` → CI `51897423126`: 277/277 green. Logged N=1 warm-up 1.0 ms, max measured ping 893.69 ms. Points to a stall, not cold start. Status: mitigated.
- Benchmark flake, see its section. Not fixed; options await a decision.
- DEF-03 / DEF-02 seam: `335a9f7` (red, CI `51838666662`: 4 of 262 failed; named: ResolveArea null, Tick null). Fix `730a15f` (CI `51839131009`: 262/262, formatting passed). Replaces the earlier blocked decision. Option chosen by the user: test seam, with limits.

- Phase 0 complete. Repair: backup ref, mixed reset to a8db439 verified, status clean.
- Workflow read: only `windows-build.yml` is push-triggered; no release/publish/delete.
- SEC-01: test-first `de2c674` → CI 51819121716 failed 4 (2 messages seen: marker assertions; other 2 inferred from count). Fix `0126997` → CI 51819683947 green, 204/204.
- SEC-02: releases checked — stable: 2.10.1 (newest, 2026-10-11) and 2.10.0; all others are prereleases (dated).
- SEC-03: test-first `f33b33c` → CI 51829029972 failed (both new tests red as intended; CSharpier red on my formatting, not the tests). Fix `484374a` → CI 51829731818 green, 244/244, CSharpier passed.
- SIL-02/SIL-01/DAT-01: test-first `204d008` → CI 51830458508 failed 4 (count-confirmed; one name visible: the contended save). Fix `717bb25` → CI 51831303499 green, 247/247, CSharpier passed.
- Docs: `58630da` → CI 51831795087 success. `6a6211e` → CI 51830246297 **cancelled** (docs-only; not re-run, reason not confirmed).
- DAT-01 gap closure (Gap A: ApplyProfile; Gap B: retry after failed read; IO-as-corrupt in character store): red `c94eba8` → CI 51832865533 failed 6 of 254 (intended). Annotations show by name: `ApplyProfile_WhenSaveFails_…`, `Save_AfterFailedRead_…`, and `Save_AfterFailedLoad_…`. The other three are not visible in the truncated annotations and are not confirmed by name. Fix `bb4b212` → CI 51833485600 green, 254/254, CSharpier passed, warnings 798/800 (no new).
- DEF-03 / DEF-02 attempts (all reverted, see the section): `681301f` test-first CI `51835566808` (2 failed, the Tick one is a fake-player harness failure). `4bacc83` fix CI `51836161815` build failed (Area is a struct). `618f17f` reworked tests CI `51836735995` (3 failed). `406ddaf` probes: all three passed, CI failure from probe formatting. Reverted to `321266a` versions.
- Release target: test-first `253ab6c` → CI 51834160149 failed 2 of 256 (intended; both `ReleaseWorkflowTests`). Fix `b6170e2` → CI 51834786471 green, 256/256, CSharpier passed, warnings 798/800 (no new). Not dispatched.
- Release-pipeline verification (read-only): see the section above. `release.yml` not registered on the default branch; tag would point to `main`; version-bump target is the dispatch branch.
- SEC-02: test-first `a3df2aa` (stub) → CI 51820754742 failed 9 (exactly the 9 behavior tests). Fix `2b335ff` → CI 51821302774 failed 1 (test used exact-type `Assert.Throws`; `JsonReaderException` is a subclass). Test fix `4fc976c` → CI 51821826163 green, 226/226.
- 2026-12-26 (release 2.10.2): progress file restored from `b74949b` (the user had deleted it on `origin` in `481a0d2`); the restore is on this branch only. Corrections and the failed run are in the section "Release 2.10.2: failed run 51955194451". No dispatch, no release, no merge in this entry.
- 2026-12-26: changelog fix results recorded (table above). Release notes corrected in `/tmp` (not committed). Progress file kept local. PR to `main` opened for the user to merge. No dispatch, no merge, no release.
