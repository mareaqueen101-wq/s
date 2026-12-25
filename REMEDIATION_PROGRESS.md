# REMEDIATION_PROGRESS

Source: COMPREHENSIVE_AUDIT_AND_REMEDIATION_PLAN.md (audited commit a8db439).
Branch: `arena/2976d879-s` (no new branch — session rule). Pushes allowed to this branch only (approved).
Backup ref of the pre-reset local branch: `refs/backup/arena-2976d879-pre-reset-3dd4b24` (3dd4b24).

## Approvals in force

- HEAD repaired to origin `a8db439` by mixed reset (done).
- CI: push to `arena/2976d879-s` allowed. Only `windows-build.yml` is push-triggered (contents:read; build/test/audit + artifact; no release, tag, publish or delete). `release.yml` and `clean_nightlies.yml` are workflow_dispatch/schedule only; `docs.yml` is main-only. No force push, no merges, no manual runs.
- Test-first: a failing test is confirmed in CI before the fix. Nothing is "Fixed" until CI is green.
- SEC-02: no signing, no Authenticode enforcement. Updater is notify-only: shows the version and opens a release page of this fork (`mareaqueen101-wq/s`); never downloads or runs a file. Owner/repo is changed in one place (`ReleaseSelector.RepositoryOwner/RepositoryName`). The official project is not used.

## Status

| ID | Pri | Status | Commits | CI (green run) | Notes |
|---|---|---|---|---|---|
| SEC-01 | P0 | **Fixed** | de2c674 (tests), 0126997 (fix) | 51819683947 — 204/204 | DPAPI `OAS2` blob; legacy migration via temp+move; saves refused after a failed load; decrypt failures logged. See downgrade risk below. |
| SEC-02 | P0 | **Fixed** (UI not unit-tested) | a3df2aa, 2b335ff, 4fc976c (official-repo version); 8c05222 (test-first fork), fd04822 (fork fix) | 51821826163 — 226/226 (official); **51825398451 — 237/237 (fork fix, fd04822)** | Notify-only. No download, no installer execution, `Process.Start` only on a trusted fork release URL. Quiet when there is no release. Signed auto-update: **Deferred**. |
| DAT-02 | P2 | **Fixed** (by SEC-02 change) | 2b335ff | 51821826163 | `releases[0]` no longer used; highest stable version tag selected. Covered by ReleaseSelectorTests. |
| UX-02 | P3 | not touched | — | — | Rides with DAT-02 in plan; `DateTime.Now` rate limit left as is. |
| SEC-03 | P1 | pending | — | — | |
| SIL-02 | P1 | pending | — | — | |
| SIL-01 | P1 | pending | — | — | |
| DAT-01 | P1 | pending | — | — | Newtonsoft `JsonConvert` (not System.Text.Json). |
| DEF-03 | P1 | pending | — | — | |
| DEF-02 | P1 | pending | — | — | |
| DEF-01 | P1 | **Fixed** | 0612178 (test), 55b45a6 (GetAttackers + docs), 7d74c4a + 864deb0 (test-first + test fix), 4151fca (fix) | 51823239655 (227/227, GetAttackers); 51826489642 + 864deb0 (3 red as intended); **4151fca — 242/242** | Locks on GetEntity overloads; events fired after the lock; TryGetEntities always-true documented; GetAttackers never null. |
| DEF-04 | P1 | pending | — | — | |
| PERF-01 | P1 | pending | — | — | |
| TEST-01 | P1 | pending | — | — | Test project now references RSBot.General (SEC-01) and RSBot.Core (ReleaseSelector). |
| UX-01 / DEF-07 | P2 | pending | — | — | |
| DEF-05, DEF-06, SIL-03, PERF-02, PERF-03, PERF-04, CODE-01, DAT-03, DOC-01, DOC-02, DEP-01, DEP-02, DEP-03 | P2/P3 | pending | — | — | Propose smallest fix + test before editing where the audit has no §21 instruction (DAT-03, PERF-02, PERF-03, CODE-01). |

## SEC-02 — what was built (decisions applied)

- Release list: `https://api.github.com/repos/mareaqueen101-wq/s/releases?per_page=100` (fork; was the official project until fd04822).
- Eligible: `draft` and `prerelease` both present and explicitly `false`.
- Tag: optional leading `v`, then 1–3 numeric components. Anything else (date tags, `-beta`, text) is **skipped and logged** as a warning.
- Highest version wins (ties: later `published_at`). Array position is ignored.
- Notify only when strictly newer than the installed assembly version (4-part normalized).
- Page URL is built from the validated tag, never from the API's `html_url`, and must pass `IsTrustedReleasePage`: https, host github.com, port 443, no userinfo, exact prefix `https://github.com/mareaqueen101-wq/s/releases/tag/`, and a plain version tag. Official-project URLs are rejected (tested).
- No releases, or only drafts and prereleases: no update, no dialog, no error log. `Check()` returns false (tested for the selector; the dialog path is in the app project).
- Latest stable release on the repo today: **2.10.1** (published 2026-10-11, not a prerelease); previous stable 2.10.0. Installed version is 2.10.1, so the current build is not offered an update.
- Nightlies (date tags, prerelease=true) are **not announced**. Deferred: nightly notices and same-day build identity.

## Release checklist (must be done before publishing this build)

- [ ] **SEC-01 downgrade risk:** a build older than this one reads `autologin.data` in the new `OAS2` DPAPI format, fails to decode it, shows an empty account list and, when accounts are next saved, **overwrites the protected file with an empty list**. Tell users: do not run an older build after this one without first copying `User\<profile>\autologin.data` aside. Also: DPAPI ties the file to the Windows user account; copying profiles to another user or machine needs the passwords re-entered.
- [ ] **Publish stable releases (release.yml dispatch):** set `version` to the plain version, for example `2.10.2`. Do not add a `v`: `scripts/versioner.py` rejects it. **Uncheck `prerelease`**: the form defaults to checked, and a checked box publishes a prerelease that the updater ignores. Dispatch from `main`: the release tag is created on the default branch, so a dispatch from another branch would tag the wrong commit.
- [ ] **Tag matches the app version:** `versioner.py` writes the same version to `OasisBot.csproj` (`AssemblyVersion` and `InformationalVersion`) and to `scripts/OasisBot.iss`, and the tag is the same input. After publishing, confirm the installed build reports the tag. Do not publish a stable version with a suffix such as `-rc1`: the updater skips non-plain tags and logs a warning.
- [x] **release.yml check (done):** it allows a stable release. `prerelease` is passed as `inputs.prerelease != 'false'`, so unchecking gives a stable release, and `tag_name` is the `version` input. Caveats: the `prerelease` default is checked; nothing beyond `versioner.py` validates the version; a scheduled run publishes date-tag prereleases, which the updater ignores; and the version bump is pushed before the release step, so a failed release leaves that commit on the branch.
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

## Log

- Phase 0 complete. Repair: backup ref, mixed reset to a8db439 verified, status clean.
- Workflow read: only `windows-build.yml` is push-triggered; no release/publish/delete.
- SEC-01: test-first `de2c674` → CI 51819121716 failed 4 (2 messages seen: marker assertions; other 2 inferred from count). Fix `0126997` → CI 51819683947 green, 204/204.
- SEC-02: releases checked — stable: 2.10.1 (newest, 2026-10-11) and 2.10.0; all others are prereleases (dated).
- SEC-02: test-first `a3df2aa` (stub) → CI 51820754742 failed 9 (exactly the 9 behavior tests). Fix `2b335ff` → CI 51821302774 failed 1 (test used exact-type `Assert.Throws`; `JsonReaderException` is a subclass). Test fix `4fc976c` → CI 51821826163 green, 226/226.
