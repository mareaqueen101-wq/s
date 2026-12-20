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
- Offline without local skill reference data, skill images cannot be resolved (icons come
  from the skill records of a previous login in this process); names fall back to the
  dialog's live-data snapshot and finally to a raw `Skill #id`, and entries are preserved
  on save. Adding new skills requires the edited character's live skill book (original
  behavior); the imbue/resurrection/teleport/mastery selectors are disabled without it.
- Party matching controls (form/change/delete entry, join, paging, refresh, search) and
  "leave party" require a live session and are disabled without one; auto-party settings
  remain editable offline because they persist configuration.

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
