# Phase 4 Live Integration & Multi-Client Validation Checklist

This document defines the exact **live Silkroad client prerequisites and verification procedure** required before declaring OasisBot multi-character management production ready.

> **Important:** Automated unit tests and CI builds run **without** a Silkroad Online game server or client. Passing CI verifies compilation, formatting, IPC framing, concurrency guards, and lifecycle logic under simulated runtimes — it does **not** constitute live-client production sign-off.

## Prerequisites
- Windows 10/11 x64 host with .NET 10 Windows Desktop Runtime (x86) installed.
- Built Release artifact (`OasisBot-net10.0-windows-x86-Release`) unpacked to a writable directory.
- Silkroad Online client files and 2, 3, 5+ authorized test accounts/characters on a test or private server.
- Same Windows user account for parent Manager and child instances (IPC pipes enforce `PipeOptions.CurrentUserOnly`).

## 1. Live Data Pipeline Verification
The Bot Manager configuration window and its live-query action were removed in `8a155b7`, so these checks cannot run from the UI. The expected results are kept for reference:

| Scenario | Expected Result |
| --- | --- |
| Offline / before client launch | `HasLiveSession = false`; clear message stating no active game session; manual editing still works |
| Client connected, character select screen | `ClientConnected = true`, `HasLiveSession = false`; waiting-for-login message |
| Logged in (alive, idle) | Character name, server, level, HP/MP, `RegionId` + `(X, Y, Z)`, learned skills, inventory items, party list match in-game values |
| High-level character (120+ skills, 128+ items) | IPC query succeeds (up to 256 KB frame limit); `InventoryTruncated = true` and `INV 128/<total>` shown if >128 normal items |
| Dead character | `IsDead = true`; `[DEAD]` shown in Bot Manager location column |
| Teleporting | `IsTeleporting = true`; `[TP]` shown; no crashes or false empty snapshots |
| Empty party / zero skills | Genuine empty lists with `IsPartial = false` and no warning tags |
| Stale snapshot (>30s since query) | Status bar explicitly flips to `Stale: ... [STALE <age>s]` |

## 2. Multi-Client Isolation (2, 3, 5+ Simultaneous Clients)
Launch 2, then 3, then 5+ simultaneous child instances via **Bot Manager -> Start Eligible** (mixing GUI and Headless/Clientless where supported):
- Confirm each child has a distinct `User/Instances/<instanceId>/` directory containing isolated `Settings.json` and `Logs/`.
- Confirm `User/Profiles.json` is **not** modified by isolated child instances.
- Change a skill/town/route setting on Client A and save it, and confirm:
  - Client A receives `reload_config` over IPC and logs `"Configuration reloaded on active runtime."`
  - Clients B, C, ... keep their own configs untouched.
- Verify no cross-instance log mixing, mutex deadlocks, or `.corrupt` backup artifacts under concurrent saves.

## 3. Lifecycle & Failure Recovery
Test each workflow and record observed wall-clock timing:
- Individual Start, Pause, Resume, Stop on each client.
- Multi-select batch Start, Pause, Resume, Stop, Restart (verify confirmation dialogs on Stop Selected, Restart Selected, Stop All, Remove, Copy Cfg -> Sel).
- Duplicate launch prevention (attempt launching same `Character/Server/Profile` twice concurrently — second blocked with warning).
- `MaxConcurrentInstances` enforcement (set limit = 2, trigger Start Eligible across 4+ characters — max 2 active).
- Kill one child process via Task Manager (`taskkill /F /PID <pid>`):
  - Other instances stay `Running` / `Connected`.
  - Killed instance moves to `Error` -> auto-restarts up to `MaxRestarts` -> logs `"Auto-restart limit reached (X/X); manual restart required."` if limit exhausted.
- Close parent OasisBot while clients run:
  - Choose **Yes** -> parallel graceful shutdown completes in ~<=7s with zero orphaned child processes.
  - Choose **No** -> children keep running independently; reopen parent and verify clean state.

## 4. Real-Client Resource Measurements Template
Compare actual measurements against the Phase 3 synthetic IPC benchmark (`N=12`: start `3 ms`, avg ping `2.93 ms`, p95 `4.51 ms`, stop `1 ms`, dMem `+0.5 MB`, dThr `+0`, dHnd `+25`):

| Clients (`N`) | Startup (s) | Shutdown (s) | Total CPU (%) | Total RAM (MB) | Threads | Handles | Avg IPC Ping (ms) | P95 IPC Ping (ms) | Log Growth (MB/hr) | Crash Recovery (s) |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 2 | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ |
| 3 | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ |
| 5 | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ |
| 8+ | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ | _TBD_ |

## 5. Verification Separation
- **Automated unit & regression tests:** `RSBot.Core.Tests` (`MultiCharTests`, `MultiCharPhase2Tests`, `MultiCharPhase3Tests`, `MultiCharPhase4Tests`) — run in Windows x86 CI.
- **Simulated IPC / runtime tests:** Named Pipe loopback + `SimulatedRuntime` tests inside `RSBot.Core.Tests` — no Silkroad game server or client involved.
- **Live-client validation:** Manual execution of Sections 1–4 above against real Silkroad client sessions — **required** before declaring production readiness.
