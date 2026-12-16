# OasisBot Windows UI & Runtime Performance Validation Checklist

> **Important:** Automated Linux CI cannot render WinForms windows, measure live GDI handles, or test DPI scaling. Complete these checks manually on Windows 10/11 (x86 runtime) before signing off on runtime responsiveness or visual polish.

## 1. Opt-in Diagnostics (`UiDiagnostics`)

`RSBot.Core.UI.UiDiagnostics` is **disabled by default** in production (`UiDiagnostics.Enabled == false`) and holds at most `512` in-memory entries with **no** credentials, packets, config values, or session data.

Instrumented operations:
- `Startup`, `InitializeBot`, `LoadPlugins`, `LoadBotbases` (`SplashScreen`)
- `Main.Ctor`, `Main.Load`, `Main.RefreshTheme`, `Main.SelectBotbase({name})`
- `Main.OpenPluginWindow({name})`, `Main.OpenConfigDialog`
- `Character.UpdateStats`, `Entity.Select`
- `Inventory.Refresh`, `Party.Refresh`

To collect timings during a local Windows test session, enable `UiDiagnostics.Enabled = true` in a temporary debug hook or debugger watch window, exercise the scenarios below, and inspect `UiDiagnostics.GetSnapshot()`. Revert before committing.

### Aspirational Performance Targets (NOT verified measurements)
| Operation | Target | Status |
| --- | --- | --- |
| Simple page switch (`Main.SelectBotbase`) | < 150 ms | **Unverified on Windows** |
| Simple dialog open (`Main.OpenConfigDialog`, `ItemProperties`, etc.) | < 150 ms | **Unverified on Windows** |
| Immediate button feedback | < 50 ms | **Unverified on Windows** |
| Avoidable UI-thread blocking | <= 100 ms | **Unverified on Windows** |

## 2. Manual Windows Functional & Visual Matrix

- [ ] **Startup / Shutdown**: Launch `OasisBot.exe` (x86), wait for `Main`, close cleanly; confirm zero hung background processes, zero `ObjectDisposedException`, zero `InvalidOperationException` cross-thread exceptions.
- [ ] **Dark & Light Themes**: Verify readable contrast and crisp borders across `Main`, `ConfigDialog`, `AboutDialog`, `AccountsWindow`, `SoundNotificationWindow`, `PendingWindow`, `AutoFormParty`, `ItemProperties`, `SkillProperties`, `BuffProperties`, `EntityDetailsDialog`, `CreateTrainingAreaDialog`, `TrainingAreasDialog`, `RSBot.Alchemy`, and `RSBot.Quest`.
- [ ] **Live Theme Switch with Open Windows**: Open plugin windows (`Items`, `Inventory`, `Party`, `Quest`, `Skills`, `Map`), `AccountsWindow`, `SoundNotificationWindow`, `AutoFormParty`, and `PendingWindow`; toggle Dark <-> Light; confirm all open windows repaint cleanly and `"private"`-tagged controls keep custom colors.
- [ ] **Menu Rendering (`OasisMenuRenderer`)**: Open `menuStrip` and nested submenus (`File`, `View`, `Tools`, `Plugins`, `Bots`, `Language`, `Theme`, `About`) in both Dark and Light modes; verify checkmarks, arrows, hover states, and separators render cleanly with zero visual artifacts.
- [ ] **Navigation & Botbase Switching**: Rapidly switch between `Training`, `Alchemy`, `Lure`, and `Trade` 20+ times; verify no blank white frames, no stale visibility state (`WindowPageControl`), and no duplicate `OnEnterGame` subscriptions in Alchemy subviews.
- [ ] **Plugin Window Lifecycle**: Open, close, and reopen every plugin window 10+ times; confirm layout, controls, and theme stay intact.
- [ ] **Alchemy Settings**: Change selected item across Equip/Weapon/Shield/Accessory, switch between Enhance / Magic Options / Attributes; verify `AttributeInfoPanel` updates cleanly, `checkUseImmortalStones` resets (not Astral) when immortal stones are missing, and Magic Options text matches semantic Success/Error colors.
- [ ] **Items Search**: Run repeated item catalog searches (`Enter` in `txtSellSearch`); verify UI stays responsive while filtering runs on `Task.Run` and results populate cleanly with zero cross-thread errors.
- [ ] **Inventory & Party Refresh**: Trigger rapid inventory updates and party member HP/MP updates while viewing and while hidden; verify zero flicker, zero deadlocks, and accurate counts.
- [ ] **Quest Sidebar**: Track up to 4 quests, update progress, remove quests, and confirm reward tooltip shows `SPExp` and `Hwan` values properly.
- [ ] **DPI Scaling**: Repeat shell, dialogs, `Alchemy`, `Items`, `Party`, `Inventory`, and `Map` checks at **100%, 125%, 150%, and 200%** scaling (single and mixed-DPI monitors if available).
- [ ] **Resize & Minimum Size**: Resize `Main` down to minimum size and maximize; verify status bar, sidebar, and botbase views do not clip or overlap.

## 3. Resource, GDI, & Stability Checks

- [ ] **GDI Handles (Task Manager -> Details -> GDI objects)**:
  - Open/close `menuStrip` & submenus 50 times -> confirm flat handle count (`OasisMenuRenderer` replaces leaking `SDUI.Renderers.MenuRenderer`).
  - Open/close `ItemProperties` and `SkillProperties` 30 times -> confirm flat GDI/USER handle count (`Bitmap` + `DestroyIcon` fix).
  - Move across map sectors for 10+ minutes with `RSBot.Map` visible -> confirm flat GDI handle count (`CreateGraphics`, `_currentSectorGraphic`, `_cachedImages`, `RotateImage`, cached `Font` fixes).
  - Switch Alchemy items 30 times -> confirm flat HWND/GDI handle count (`AttributeInfoPanel` disposal + cached bold font fixes).
  - Add/remove tracked quests 30 times -> confirm flat HWND/GDI handle count (`QuestItem` disposal fix).
- [ ] **Memory Stability**: Monitor Private Working Set over a 30-minute idle + active bot session; confirm no monotonic growth.
- [ ] **Cross-Thread Exceptions**: Run under Debugger (`Debug` x86) with CLR exceptions enabled; confirm zero `InvalidOperationException` ("Cross-thread operation not valid") across `Application`, `Library`, `Plugins`, and `Botbases`.

## 4. Known `SDUI` Submodule Follow-ups (Not Modified Locally)

Submodule `SDUI` remains pinned at `a965d1943ba19e66171d82bab507f788f8d13f72`:
1. `SDUI/Renderers/MenuRenderer.cs`: 7 undisposed GDI allocations (`SolidBrush`, `Pen`, `GraphicsPath`) across `OnRenderSeparator`, `OnRenderToolStripBorder`, `OnRenderMenuItemBackground`, `OnRenderToolStripBackground`, `OnRenderImageMargin`. Mitigated for OasisBot's main `menuStrip` via `OasisMenuRenderer`. Remaining `SDUI.Controls.ContextMenuStrip` / `MenuStrip` instances inside plugins still use `MenuRenderer` until fixed upstream.
2. `SDUI/Controls/DoubleBufferedControl.cs`: unconditionally sets `WS_EX_COMPOSITED` (`0x02000000`). Validate scrolling/repaint smoothness in nested `ListView`/`TreeView`/`TabControl` views on Win10/Win11; propose an upstream opt-in flag rather than altering the submodule here.
3. `SDUI/Controls/WindowPageControl.cs`: invokes `SelectedIndexChanged` before toggling child `Visible` flags, does not wrap visibility changes in `SuspendLayout`/`ResumeLayout`, and leaves `_selectedIndex` stale after removing controls when non-empty. Already mitigated in `Main.SelectBotbase`.
