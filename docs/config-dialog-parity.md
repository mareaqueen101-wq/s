# Configure Character — Original UI Parity Audit

Scope: the Bot Manager **Configure Character** window was rebuilt to host the original
OasisBot configuration views directly, each bound to an isolated per-character editing
scope. This document is the tab/control inventory and completeness audit required by the
parity task.

## Architecture

- `PlayerConfig.BeginScope(workingCopy)` (Library/RSBot.Core/Config/PlayerConfig.cs) starts a
  thread-bound editing scope: `PlayerConfig.Profile` resolves to the character's isolated
  copy on the dialog thread, and `PlayerConfig.Save()`/`SaveSilent()` become no-ops so the
  original views' save calls cannot touch the live session file. Network/bot threads keep
  resolving the live configuration, so a running bot is unaffected.
- The dialog hosts **fresh view instances** obtained through the new
  `IPluginView.CreateView()` / `IBotbaseView.CreateView()` default interface members
  (default = shared singleton; the 11 hosted views override it with `new Views.Main()`).
  The main window's singletons are never reparented.
- Views implement the new `IConfigurationReloadable` contract
  (`ReloadFromConfiguration()`), invoked on the first visit of each tab of a dialog so
  cached instances always display the character currently being edited.
- Views are cached for the application lifetime (same lifetime as the original
  singletons), detached from the dialog's tab pages before disposal, and event
  subscriptions are guarded by the existing disposal-aware `SafeUi` marshaling.
- Runtime-mutating manager entry points reachable from view handlers are scope-guarded so
  an edit in the dialog never changes the live bot's runtime state:
  `SkillsManager.ApplyAttackSkills/ApplyBuffSkills/SetImbueSkill/SetResurrectionSkill/SetTeleportSkill`,
  `ShoppingManager`/`PickupManager` loads in the Items view, and the Training view's
  live-area display (shows the scoped copy's configured active area instead).
- Dirty detection: hand-held fields use control hooks; hosted-view edits are detected by
  `CharacterConfiguration.SettingsEqual` (serialized shape compare) of the working copy
  against the snapshot taken at open. Cancel discards the copy; OK flushes the hand-held
  fields and returns the copy as `ResultConfiguration` (persisted by the existing
  `BotManager.SaveConfigurationAsync` flow).

## Tab / control inventory (original → dialog)

| Original tab (source) | Model property | In dialog | Load path | Save path | Isolated |
| --- | --- | --- | --- | --- | --- |
| General (RSBot.General/Views/Main) | GlobalConfig / ProfileManager (global account data) | Excluded (global, not character-scoped) | — | — | n/a |
| Skills — player skills, active buffs, General/Advanced setup: attacking skills per rarity (the skill matrix), buff order, imbue/resurrection/mastery/teleport pickers, show/hide flags (RSBot.Skills/Views/Main + SkillsManager) | `Profile.Skills.*` | Hosted tab "Skills" | `ReloadFromConfiguration` → `LoadSettings` + `LoadSkills` chain; unresolved skill IDs kept visible as `Skill #id` when offline/foreign | `SkillsManager.SaveSkills` → scope (Save no-op); runtime applies scope-guarded | Yes |
| Protection — potions, vigor, skills, status, hammer, death/durability checks, auto stats, pet (RSBot.Protection/Views/Main) | `Profile.Protection.*` | Hosted tab "Protection" | `ReloadFromConfiguration` → `OnLoadCharacter` chain | view `Save()` → no-op in scope | Yes |
| Party — town party, town buffs: groups, buffing members, auto-party list, command list (RSBot.Party/Views/Main + PartyManager) | `Profile.Party.*` | Hosted tab "Party" | `ReloadFromConfiguration` → `OnLoadCharacter` | `PartyManager.Save*` → scope | Yes |
| Inventory — auto sort, use-at-trainplace, auto-use purpose + sub-tabs (RSBot.Inventory/Views/Main) | `Profile.Inventory.*` | Hosted (grouped: Inventory + Quests) | `ReloadFromConfiguration` → `Main_Load` | handlers → scope | Yes |
| Items — shopping (enable/repair/sell/store + sell/store lists), pickup (gold/rare/blue/quest/equips/everything + filters) (RSBot.Items/Views/Main) | `Profile.Shopping.*`, `Profile.Pickup.*` | Hosted tab "Items" | `ReloadFromConfiguration` → `LoadSettings` | handlers → scope; manager loads scope-guarded | Yes |
| Map — minimap, unique auto-select, collisions (RSBot.Map/Views/Main) | `Profile.AutoSelectUniqueOnMap` | Hosted tab "Map" | `ReloadFromConfiguration` → `Main_Load` | handler → scope | Yes |
| Statistics — display toggles (RSBot.Statistics/Views/Main) | `Profile.Statistics.*` | Hosted (grouped: Statistics + Alarms) | `ReloadFromConfiguration` → `LoadSettings` | handler → scope | Yes |
| Alarms — sound paths per unique (original editor: RSBot.General SoundNotificationWindow, a global window) | `Profile.Alarms.*` | Hand-rolled "Alarms" sub-tab (adapted from SoundNotificationWindow for per-character editing) | `LoadFromConfig` | flushed on Save | Yes |
| Chat — live log/send (RSBot.Chat/Views/Main) | none (runtime only) | Excluded (runtime operation, not configuration) | — | — | n/a |
| Chat commands — Yes/No/Rush/Greeting/Smile, command center, last whisper (profile fields; the original exposes no view for them, CommandCenter edits `EnableCommandCenter`) | `Profile.Commands.*`, `EnableCommandCenter`, `LastWhisper` | Hand-rolled tab "Chat" (the only editor of these fields) | `LoadFromConfig` | flushed on Save | Yes |
| Quest tracking (original: runtime quest sidebar QuestSidebarElement) | `Profile.Quests.TrackedQuests` | Hand-rolled "Quests" sub-tab (raw ID editor; sidebar remains the runtime path) | `LoadFromConfig` | validated + flushed on Save | Yes |
| Training botbase — settings, areas dialog, avoidance, walkscript, berserk, assistant (Botbases/RSBot.Training/Views/Main + TrainingAreasDialog) | `Profile.Training.*`, `Profile.Avoidance.*` | Hosted botbase tab (Training) | `ReloadFromConfiguration` | `ApplyTrainingArea`/dialog `Save()` → scope | Yes |
| Lure botbase (Botbases/RSBot.Lure/Views/Main; LureConfig facade) | `Profile.Lure.*` | Hosted botbase tab (Lure) | `ReloadFromConfiguration` → `LoadConfig` | facade → scope | Yes |
| Trade botbase (Botbases/RSBot.Trade/Views/Main; TradeConfig facade) | `Profile.Trade.*` | Hosted botbase tab (Trade) | `ReloadFromConfiguration` → `ReloadView` | facade → scope | Yes |
| Alchemy botbase (Botbases/RSBot.Alchemy/Views/Main) | none on the profile (global engine settings) | Info tab (no character-scoped section — same as the previous dialog) | — | — | n/a |
| Log (RSBot.Log), PyPlugins (RSBot.Python), CommandCenter, ServerInfo, Quest sidebar | runtime / own windows | Excluded (runtime-only or not part of the configure surface) | — | — | — |

## Hand-rolled sections removed (now covered by original views)

Skill matrix, town party/buff editors, training settings/areas, lure area, trade routes,
pickup/inventory lists, map unique checkbox, statistics toggles — all previously duplicated
in the dialog and now provided by the hosted original views (the dialog's
`CharacterConfigDialog.Advanced.cs` partial was deleted).

## Regression tests

`tests/RSBot.Core.Tests/ConfigurationScopeTests.cs` (6 tests): scope redirects Profile and
restores on end; `Save`/`SaveSilent` neutrality inside the scope (live file untouched);
nested `BeginScope` throws; scope is thread-local (other threads keep the live
configuration); idempotent/foreign-copy-safe `EndScope`; `SettingsEqual` dirty-detection
round-trip. Combined with the existing MultiChar suites (isolation, cancel, switching,
legacy migration, missing optional values, live-data unavailable) for the dialog-adjacent
flow.

## Known limitations

- No Windows/game environment here: runtime hosting of the views (tab rendering, live
  refresh) is verified by CI compile + tests only; screenshots are not available from this
  sandbox.
- A character with an empty party-group list gets the original's "Default" group created
  on first load, which correctly flags the dialog as dirty even without further edits.
- Skill entries resolve their icon from local reference data when available, otherwise
  from the dialog's live-data snapshot (`IconFile` read straight from the media PK2), and
  finally stay text-only (`Skill #id`); entries are preserved on save. Adding new skills
  requires the edited character's live skill book (original behavior); the
  imbue/resurrection/teleport/mastery selectors are disabled without it.
- Party matching form/change/delete entry, join and "leave party" require the manager
  process's own live session and are disabled without one; list browsing, paging, refresh
  and search are additionally served from the edited character's instance while a
  Configure Character dialog is open (see below); auto-party settings remain editable
  offline because they persist configuration.

## Post-delivery defect fixes (offline functionality)

Reported: NullReferenceException on training-area actions, missing skill names/images,
non-functional selected-skill lists and party matching.

- **Root causes**: hosted views dereferenced `Game.Player`, `Kernel.Bot.Botbase` or
  runtime-only controls without a session; the Skills reload kept configured entries as
  unresolved `Skill #id` rows with no name/image resolution; the dialog never published
  its live-data snapshot to the hosted views.
- **Live data publishing**: `IpcLiveGameDataPayload` now carries position offsets and
  region sector (`PosXOffset`, `PosYOffset`, `RegionSectorX`, `RegionSectorY`); the dialog
  publishes each successful query to `LiveDataHub.Current` (cleared when it closes) and
  auto-queries on open so the status line and hosted views reflect reality immediately.
- **Training**: "Get current position", the areas dialog's "create from current position"
  and `OnSetTrainingArea` read the configured character's snapshot while scoped (never a
  different logged-in character's position) and no-op honestly without one; the script
  command append is skipped unless a botbase is actually running.
- **Skills**: configured attack/buff entries resolve through the live skill book → local
  reference data (real name, level, icon) → snapshot name → raw id; the skill source list
  is rebuilt from the snapshot when reference data exists; selector combos reset and
  disable without a skill book; fixed `comboTeleportSkill` never receiving `EndUpdate`
  (its items could not render) and an unscoped write to `SkillManager.TeleportSkill`.
- **Party**: matching/join/leave/paging controls reflect `Game.Ready` and the click
  handlers guard the session; configuration toggles keep working offline.
- **Lure**: "Set center" reads the snapshot while scoped and is disabled without a
  position source (was an unguarded `Game.Player.Position`).
- **Tests**: payload position-field JSON round-trip and the `LiveDataHub`
  publish/clear contract (`MultiCharPhase4Tests`).

## Post-delivery defect fixes 2 (headless manager + live instance session)

Reported: with a character open in headless mode and its live session connected, the
Skills source list, attack/buff lists, Inventory, Map, Statistics and Party matching all
stayed empty even though the status line said "connected".

- **Root cause**: every game-dependent control resolved state from the *manager
  process's* own runtime (`Game.Player`, `Kernel.Bot`, `Game.Ready`, blocking
  `AwaitCallback` packet 0x706C), which has no session in headless mode — the dialog's
  live-data snapshot only ever carried a handful of fields, so there was nothing to
  render from.
- **Protocol**: `IpcSkillInfo` gained `IsAttack`/`IsImbue`/`IsLowLevel`/`MasteryName`/
  `MasteryLevel`/`IconFile` (computed on the instance, where the character's mastery list
  and reference data live); `IpcItemInfo` gained `IconFile`/`OptLevel`/`IsEquip`/
  `RarityName`; the payload gained `InventoryCapacity`, `Angle` and `Statistics`
  (`IpcStatisticInfo`). New command `get_party_matching` (`IpcCommandTypes.GetPartyMatching`)
  returns `IpcPartyMatchingPayload` (page/page count/party count + `IpcPartyEntryInfo`
  rows) through the same request/response envelope as `get_live_data`.
- **Providers**: plugins register instance-side capture functions in
  `IpcCommandProviders` during `Initialize` — `RSBot.Party` (server request 0x706C via
  `PartyMatchingBundle`, honest failure without a session) and `RSBot.Statistics`
  (calculator values). The command chain mirrors `get_live_data` through
  `LocalBotIpcHost` → `BotIpcClient` → `BotIpcServer` → `ProcessBotRuntime`/`LocalBotRuntime`
  → `BotInstance` → `BotManager`; the dialog receives a `PartyMatchingRequester` delegate
  from the Bot Manager and publishes it on `LiveDataHub` for the scoped session.
- **Skills**: the source list rebuilds entirely from the payload (mastery group headers
  from `MasteryName`/`MasteryLevel`, items with payload levels, icons loaded from the
  media PK2 by `IconFile` — no local skill database required); configured attack/buff rows
  resolve live book → reference data → payload (name/level/icon) → raw id, and the
  add-to-attack/buff flows understand payload-built source rows (`OfflineSkillReference`
  tags) including the overlap rule; `SaveAttacks`/`SaveBuffs` accept all three tag shapes.
  The party-member cast menu no longer dereferences a null `Game.Party`.
- **Inventory**: with no session in this process, the normal-inventory tab fills from the
  payload (slot, name+opt level, amount, rarity, media-PK2 icon, bold for
  "use at training place", honest free-slot count from `InventoryCapacity`); other
  categories show an honest empty state; the configuration toggles work for payload rows;
  "sort" is disabled without a session (it is a runtime operation).
- **Map**: the render path now resolves its center position from the live player or,
  scoped, from the payload (`Region` + offsets, region id decoded through the explicit
  layout `Region(ushort)` — never re-seeding X/Y); sector tile loading, object centering,
  the position/region labels and the player marker all run without `Game.Player`; entity
  marker images load lazily from the media PK2; entity/party grids stay honestly empty
  (no spawn data over IPC) and click-to-move remains session-gated.
- **Statistics**: rows prefer the payload values (matched by calculator name) and fall
  back to this process's local calculators (zeros when headless); `ReloadFromConfiguration`
  refreshes them immediately instead of waiting for the 1 s timer.
- **Party matching**: the list, paging, refresh and local search work while scoped — the
  view requests pages through `LiveDataHub.PartyMatchingRequester` (instance IPC) and
  renders with the existing `ShowPartyList` path (`PartyEntry` carries explicit
  `MaxMember`/`SettingsText` because `PartySettings.MaxMember` derives from packet-only
  state); form/change/delete/join stay session-gated (they are write operations against
  the manager's own connection). Without a snapshot the list stays honestly empty.
- **Tests**: payload skill/item/statistic JSON round-trip, `IpcPartyMatchingPayload`
  round-trip, `get_party_matching` message envelope, and provider default/throwing
  capture contracts (`MultiCharPhase4Tests`).

## Per-character isolation (acceptance 3)

Defect: with one character attached (live session in the OasisBot process) and another
character running headless, edits made in the headless character's Configure dialog took
effect on the attached character, while the dialog displayed the headless values.

Demonstrated root causes and fixes:

- **Party view load pushed the editing copy into the shared runtime**
  (`Plugins/RSBot.Party/Views/Main.cs` `LoadSettings` called `Bundle.Container.Refresh()`,
  which rebuilds the process-wide runtime config from `PlayerConfig.Profile` — the
  isolated copy on the dialog thread). The load now reads `PlayerConfig.Profile.Party.*`
  directly (same fields the bundles are built from) and never touches the shared runtime.
- **Every party setting write refreshed the shared runtime**
  (`PartyManager.SetParty*` / `SaveAutoPartyPlayerList` / `SaveCommandPlayersList` /
  `SetFollowMaster` → `Bundle.Container[.AutoParty].Refresh()`), rebuilding the live
  session's auto-party config from the editing copy and — via
  `ApplyPartySettingsFromConfig` — overwriting the attached session's live
  `Game.Party.Settings`. All runtime refreshes now route through scope-aware helpers
  (`RefreshBundleRuntime` / `RefreshAutoPartyRuntime`) that skip while
  `PlayerConfig.IsScopeActive`; the profile write itself still happens (isolated copy).
- **Items shopping toggles wrote the shared `ShoppingManager` unguarded**
  (`checkShoppingSetting_CheckedChanged`); the handler now always writes the profile and
  only updates `ShoppingManager` outside an editing scope (also fixed the
  `StorePetItems` profile field reading the wrong checkbox).
- **Headless child processes never re-applied a reloaded profile** —
  `PartyPlugin.OnLoadCharacter` and `ItemsPlugin.OnLoadCharacter` were empty, so the IPC
  `reload_config` path (`PlayerConfig.Load` + `OnLoadCharacter()` loop) did not rebuild
  the party runtime nor re-apply shopping/pickup settings. Both now apply the profile to
  their runtime state; `PartyPlugin` additionally subscribes to `OnSavePlayerConfig`
  (fired only on unscoped threads — `PlayerConfig.Save()` is a no-op while scoped) so an
  attached-character save applies its own party runtime live.
- **Dialog save closed the editing scope before the form finished closing**
  (`OnSaveClick` called `EndScope()` before `Close()`), leaving a window in which hosted
  view events could still fire after the scope ended and write into the live profile of
  the other character. The scope now ends in `OnFormClosing` after `DetachHostedViews()`,
  so unwinding control events stay isolated.
- **Hardening**: `AutoPartyBundle.ApplyPartySettingsFromConfig` null-guards `Game.Party`
  (headless manager has no party instance); `LureConfig.UseHowlingShout` no longer
  dereferences `Game.Player` when offline (keeps the stored value, applies the race
  restriction only while a session runs).
- **Verified paths (unchanged, confirmed)**: `SyncToLegacyPlayerConfig` writes the
  profile-scoped file only; `GetConfiguration`/`PersistConfiguration` persistence gates
  are correct for headless; no view captures `PlayerConfig.Profile` in fields; Skills
  (`ApplyAttackSkills`/`ApplyBuffSkills`, `TeleportSkill`) were already scope-guarded.
- **Tests**: `ConfigurationScopeTests.SequentialEditingSessions_DoNotCrossWrite_BetweenCharacters`
  — two sequential dialog sessions with different working copies: each session sees only
  its own copy, drafts never cross, and neither the live profile nor the live file is
  touched by scoped saves.

Limitations: the dialog/plugin wiring itself cannot be automated from the test project
(the test assembly does not reference OasisBot); plugin-level fixes are covered by the
scope contract tests plus the Windows CI build/regression run, not by a live two-character
session (requires the Windows/game environment).

## Per-character isolation, round 2: live-session cross-talk (acceptance 3 follow-up)

Defect report: with one character attached (live session in the OasisBot process) and a
second character in headless mode, the headless character's Configure dialog showed the
attached character's inventory, map position and entity grid, and some toggles changed
the attached character's live behavior.

Demonstrated root causes and fixes (the Skills tab already implemented the correct
pattern — "the snapshot wins unless the local session belongs to the edited character" —
the other views did not):

- **Inventory**: `UpdateInventoryList` preferred the local session whenever
  `Game.Player.Inventory` existed, so the attached session's items were shown for every
  character's dialog. It now uses the local fill only when the published snapshot
  confirms the local session belongs to the edited character
  (`LiveDataHub.CanUseLocalSession`); otherwise it serves the edited character's
  snapshot (tab 0) with an honest empty state for categories that have no IPC source.
  Live inventory row updates (`OnInventoryUpdate`) are likewise suppressed while
  editing another character so the attached session's events cannot overwrite the
  snapshot rows.
- **Map**: `TryGetCurrentPosition` returned the local player's position whenever
  `Game.Player` existed (both characters rendered at the attached session's
  coordinates). Position now prefers the local session only when it belongs to the
  edited character, then the snapshot, then honestly reports unavailable.
  `PopulateMapAndGrid` (entity grid + entity markers + destination/walk-script/area
  overlays) is skipped entirely while editing another character — spawn data has no
  IPC source, so the grid stays honestly empty instead of showing the attached
  session's surroundings. Click-to-move is gated the same way (it previously acted on
  the attached session because `Game.Ready` was true), as is the debug navmesh render.
- **Map collision toggle**: `checkEnableCollisions` wrote the process-global
  `Kernel.EnableCollisionDetection` (a proxy over the *selected* profile's
  GlobalConfig), so toggling it in one character's dialog immediately changed the
  attached character's movement behavior and persisted into the attached profile's
  global file. The preference is now a per-character nullable override
  (`PlayerConfigProfile.EnableCollisionDetection`; null keeps the legacy global
  behavior for untouched characters): the dialog always writes the profile, updates
  the process-global toggle only outside an editing scope, and `MapPlugin` applies the
  profile value on character load and on `OnSavePlayerConfig` (fired only on unscoped
  threads — `Save()` is a no-op while scoped), covering both the attached save path and
  the headless child's `reload_config`.
- **Auto-select uniques timer**: enabling the checkbox wrote the profile correctly but
  also armed `timerUniqueChecker` against the attached session (sounds / unique
  selection in the other character's game). The timer is now armed only when the local
  session belongs to the edited character.
- **Skills**: hardened the snapshot/local branch so a failed or pending live query can
  no longer fall through to the attached session's skill book, and payload skill/mastery
  names now resolve through local reference data first (an instance may capture names
  before its text table is ready, in which case `GetTranslation` returns the raw key —
  this was the "1" placeholder visible in the headless dialog's skill list).
- **Party**: the roster refresh displayed the attached session's party in the other
  character's dialog and armed leave/banish/join/form/delete against it. The roster is
  now cleared (honest empty — no roster over IPC) and every matching write control and
  handler is gated on `CanUseLocalSession`; the matching LIST keeps working through the
  snapshot/requester as before.
- **Protection**: the bad-status/HP/MP skill combos were filled from the attached
  session's skill book; they now resolve the edited character's book from the snapshot
  through local reference data (same offline resolution as the Skills tab). The stat
  point "Run" button allocates on the live session — it is disabled and guarded while
  editing another character (cancel of a previously started run still works).
- **Statistics**: rows without a snapshot value fell back to the attached session's
  local calculators; they now show an honest "—" while editing another character
  without a snapshot value.
- **Chat**: sending a message is gated on the local session belonging to the edited
  character, so the dialog can never send as the attached character.
- **Central guard**: `LiveDataHub.CanUseLocalSession` — true outside an editing scope
  (main window behavior unchanged), and inside a scope only when the published snapshot
  confirms the local session's character matches the edited character.
- **Tests**: `ConfigurationScopeTests.CollisionPreference_RoundTripsThroughClone_AndLegacyJsonStaysNull`
  — legacy JSON deserializes the new override as null (backward compatible) and the
  clone/equality path carries the override (save/cancel/switch + live-sync change
  detection).

Limitations: the tab visuals themselves cannot be automated from the test project (no
OasisBot reference); plugin/view fixes are covered by the scope-contract tests plus the
Windows CI build/regression run. A live two-character session (Windows/game
environment) is required to confirm the rendered inventory/map/party states.

## Per-character isolation, round 3: training area (acceptance 3 follow-up)

The Training tab could display and then save the attached character's area into a
headless character's profile ("set area on the headless character applies the attached
character's area"):

- **Root cause 1 (display)**: `PlayerConfig.IsScopeActive` is thread-static, but the
  view's `OnSetTrainingArea`/`OnLoadCharacter` handlers were invoked directly from bot,
  script, Python, CommandCenter, and network-pool threads — the scope check failed
  there and the unscoped branch filled the coordinate fields with
  `Kernel.Bot.Botbase.Area` (the attached character's runtime area). Both handlers now
  marshal to the UI thread (`BeginInvoke`) before the scope check, so an open dialog
  always resolves from its own character's configuration.
- **Root cause 2 (stale fields)**: with no area configured for the edited character the
  scoped handlers returned early and left the previous character's coordinates on
  screen; `btnApplyArea_Click` then persisted them. The scoped handlers now clear the
  fields instead (`ClearTrainingAreaFields`), and Apply refuses empty fields.
- **Root cause 3 (reverse leak)**: `Botbase.Reload` (subscribed to
  `OnSetTrainingArea`) and `ConfigSubscriber.ReloadSettings` (subscribed to
  `OnSavePlayerConfig`) read `PlayerConfig.Profile` — on UI-thread fires during another
  character's dialog that resolves to that character's working copy and pushed it into
  the attached session's live botbase/bundles. Both now skip when
  `PlayerConfig.IsScopeActive && !LiveDataHub.CanUseLocalSession` (same guard shape as
  the round-2 Map collision fix), so same-character saves still apply live.
- **Freshness**: `LiveDataHub.SnapshotRefresher` (wired by the dialog, cleared on
  close) lets `btnGetCurrent_Click` and the areas dialog's create action re-query the
  edited character's live position on demand, so a position set after the dialog
  opened is the character's current one; without a provider the last known snapshot is
  kept and callers decide honestly from `HasLiveSession`.
- **Tests**: `MultiCharPhase4Tests.LiveDataHub_RefreshSnapshotAsync_UsesRefresher_AndKeepsLastSnapshotWithoutOne`
  — refresher is used while wired (publishes the fresh snapshot) and the last known
  snapshot is kept when no dialog is open.

Limitations: confirming the rendered two-character Training flow needs a live
Windows/game session; the isolation contract itself is covered by the scope tests and
the Windows CI build/regression run.

## Per-character isolation, round 4: party buffing skill list (acceptance 3 follow-up)

The Party tab's Buffing sub-tab showed the attached character's buff skill book in
another character's dialog ("buffing window appears as Shi's window when Moriaa's
dialog is open"):

- **Root cause**: `LoadPartyBuffSkills` built the left-hand buff skill list (mastery
  group headers + skills) directly from `Game.Player.Skills` — the manager process's
  live session — for every caller, including an open Configure Character dialog. Both
  screenshots show identical panels because both dialogs read the same local session.
  Groups, party members, and member buffs were already profile-scoped; only this list
  was not.
- **Fix**: the loader now picks its source with the same shape as the Skills tab —
  the configured character's own live-data snapshot while another character is
  edited (`PopulatePartyBuffSkillsFromSnapshot`: which skills the character knows
  comes from `IpcLiveGameDataPayload.KnownSkills`, while reference-derived filters
  — party-target flag, the additional march/holy-spell groups, buff limits, names —
  resolve against this process's local skill database, the same data the instance
  uses), the local session outside a scope or for the attached character's own
  dialog, and an honest empty list when neither source belongs to the edited
  character. Item tags stay `SkillInfo`, so add/remove buff and member-buff
  resolution are unchanged. The snapshot fill clears the list and its groups first,
  so repeated refreshes (dialog load, Query Live Data, add/remove buff) rebuild
  instead of stacking duplicate sections.
- The hide-lower-levels filter uses the payload's `IsLowLevel` (computed on the
  edited character's instance against its own mastery levels) instead of
  `SkillInfo.IsLowLevel()`, which reads the local session's masteries.
- **Limitation**: plugin views are not referenced by the test project, so this is
  covered by the Windows CI build/regression run; confirming the rendered
  two-character Buffing tab needs a live session.

## Per-character isolation, round 5: headless inventory names and Map tab parity

Two headless-only defects in the Configure Character dialog (both correct while
attached to the edited character's own session):

- **Inventory names rendered as "1"**: headless instances start through
  `BotCL.Initialize`, which called `ReferenceManager.Load()` without a translation
  index, so `RefText` read language column 0 — the `Service` column — for every
  string; each `GetTranslation` returned "1" and that placeholder went into the
  live-data payload's `IpcItemInfo.Name`. Fixed twice over: `BotCL` now applies
  `GlobalConfig.Profile.TranslationIndex` exactly like the UI loader (and
  `LanguageTab` defaults to -1 so an unset manager can never silently read column
  0), and the dialog's payload rows resolve the item name from this process's own
  reference data first, falling back to the payload name and then `Item #id`,
  never showing the "0"/"1" placeholders.
- **Map tab showed only the background image**: the snapshot path previously
  cleared the grid and skipped all markers ("the live-data snapshot carries no
  spawn data"), the player-arrow image load could fail silently in a manager
  process, and map clicks were gated on a local session. Now:
  - `IpcLiveGameDataPayload.MapEntities` carries nearby spawns (monsters/uniques,
    players, party, NPCs, COS, portals — name, type label, level, position,
    captured on the instance within the same 150/50 distance gates the live
    render uses, capped at 160), and the dialog fills the grid and draws the
    shared minimap markers from it, honoring the same combo filter.
  - `EnsureEntityImages` initializes the media archive on demand and falls back
    to drawn stand-ins for missing sign files, so the player arrow always
    renders (rotation still only from a live movement state — never fabricated).
  - Click-to-move is forwarded over a new `move_to` IPC command
    (`IpcMoveToPayload` → `IBotIpcCommandHandler.MoveTo` → `Player.MoveTo` on the
    owning instance) through `LiveDataHub.MoveToRequester`, wired by the dialog
    like the snapshot refresher; the local-session path is unchanged.
- **Tests**: payload round-trip covers `MapEntities` (kind enum included) and a
  Phase 3 pipe test asserts `move_to` forwards the target position and returns
  the handler's ack. The dialog views themselves are not referenced by the test
  project, so rendered confirmation still needs a live headless instance.

### Round 5.1 — headless Map tab hardening (empty grid / missing arrow)

Field report: the headless dialog for a character in a sparse area rendered the
sector and position text but no grid rows, no markers, and no player arrow,
while an attached-area character's dialog showed all three. Fixes:

- **Grid rows**: the capture no longer applies the 150-unit gate to rows (the
  live map lists every spawn regardless of range; only the party list keeps its
  50-unit gate). The snapshot render re-applies the live 150-unit *marker* range
  against the edited character's own snapshot position, so markers and rows now
  match the attached behavior exactly.
- **One bad spawn cannot empty the snapshot**: each entity kind is captured in
  its own guarded section — a failure marks the payload partial and records a
  warning instead of abandoning the remaining kinds.
- **The player arrow always survives**: `PopulateMapAndGrid` is isolated from
  the draw tick (a grid exception can no longer abort the tick before the
  arrow is drawn), and `EnsureEntityImages` can no longer leave the marker
  image array null — it falls back to drawn stand-ins on any load failure.
- **Honest, diagnosable status**: the dialog's live-status label now shows the
  capture summary (`N map entities`, skills, party, inventory) plus any
  partial-capture warnings, so a screenshot of the label explains an empty
  grid directly. A payload deserialized without the `MapEntities` field
  guarantees a non-null empty list (regression test).
