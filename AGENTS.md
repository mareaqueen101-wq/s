# OasisBot

This repository contains an automation software (bot) for the game "Silkroad Online".

## Runtime & Build System

- Target Framework: `.NET 10 LTS` (`net10.0-windows` for WinForms/Windows projects and tests; `net10.0` for `RSBot.FileSystem` and `RSBot.NavMeshApi`).
- Platform: `x86` for managed projects; `Win32` for native C++ projects (`RSBot.Loader.Library` and `RSBot.XigncodeHost`).
- SDK pinned in `global.json`: `10.0.100` (`rollForward: latestFeature`, `allowPrerelease: false`; resolved to `10.0.405` on Windows CI; test runner: `Microsoft.Testing.Platform`).
- Local tools in `.config/dotnet-tools.json`: `csharpier` `1.3.0`.
- Build tool: `MSBuild.exe` (discovered dynamically via `vswhere.exe` in `scripts\build.ps1`; Visual Studio 2022/2026 with .NET 10 SDK and C++ x86/x64 build tools; resolved to `MSBuild 18.13.1.56102` on Windows CI).
- Debug flags: `/p:Configuration=Debug /p:Platform=x86`
- Release flags: `/p:Configuration=Release /p:Platform=x86`
- Solution to build: `.\OasisBot.sln`
- Build command: `.\scripts\build.ps1` (supports `-Clean`, `-Configuration`, `-DoNotStart`).
- For execution policy issues: `powershell.exe -ExecutionPolicy Bypass .\scripts\build.ps1`
- Test command (Windows with x86 .NET 10 Desktop Runtime; verified in CI run `49837452011` after `scripts\build.ps1 -Configuration Release -Clean -DoNotStart`):
  ```powershell
  $env:DOTNET_ROOT = "${env:ProgramFiles(x86)}\dotnet"
  $env:DOTNET_ROOT_X86 = $env:DOTNET_ROOT
  .\tests\RSBot.Core.Tests\bin\x86\Release\net10.0-windows\RSBot.Core.Tests.exe
  ```
- Format check: `dotnet tool restore && dotnet tool run csharpier check .`
- NuGet vulnerability audit: run `dotnet list <project.csproj> package --vulnerable --include-transitive --format json` per managed `.csproj` (excluding `SDUI\Examples\`), not against `OasisBot.sln` (native `.vcxproj` projects cause `dotnet list` to fail).

## Instructions

- Never edit `.sln`, `.csproj`, `.Designer.cs` and other auto-generated files without explicit confirmation from the user.
- Never use `dotnet build` for full solution builds containing native `.vcxproj` projects; use `MSBuild.exe` via `.\scripts\build.ps1`. Use `dotnet` for package management (`dotnet restore`, per-`.csproj` `dotnet list package --vulnerable`) and tool execution (`dotnet tool run csharpier`).
- Run `tests\RSBot.Core.Tests` via its compiled `Release|x86` executable (`bin\x86\Release\net10.0-windows\RSBot.Core.Tests.exe`) with scoped `DOTNET_ROOT` and `DOTNET_ROOT_X86` pointing to `C:\Program Files (x86)\dotnet`. Do not rely on `dotnet test --project ... --no-build` against the `scripts\build.ps1` output: `Platform=x86` outputs under `bin\x86\...` (causing `dotnet test` to miss the executable even with `-p:Platform=x86` in CI), and an x64 `DOTNET_ROOT` shadows the x86 host (`HRESULT: 0x800700C1`).
- Keep `Microsoft.Bcl.Cryptography` pinned to `10.0.16` in `OasisBot.csproj` and `RSBot.General.csproj` until `System.IdentityModel.Tokens.Jwt` / `Microsoft.IdentityModel.Tokens` transitively resolves a patched version for `CVE-2026-128145` (`GHSA-jhxf-6qff-p2jg`).

## Project information

Project has a modular structure.

| Name             | Directory                        | Description                                                          |
| ---------------- | -------------------------------- | -------------------------------------------------------------------- |
| `OasisBot`       | `.\Application\OasisBot`         | Main application                                                     |
| `Alchemy`        | `.\Botbases\RSBot.Alchemy`       | Handles in-game alchemy tasks                                        |
| `Lure`           | `.\Botbases\RSBot.Lure`          | Manages luring monsters                                              |
| `Trade`          | `.\Botbases\RSBot.Trade`         | Automates trading activities                                         |
| `Training`       | `.\Botbases\RSBot.Training`      | Default botbase, controls the character's training area and behavior |
| `Languages`      | `.\Dependencies\Languages`       | Translations                                                         |
| `Scripts`        | `.\Dependencies\Scripts`         | Contains the scripts used for townloops                              |
| `Docs`           | `.\docs`                         | Documentation for the bot that is hosted via `github.io`             |
| `Core`           | `.\Library\RSBot.Core`           | Core functionalities of the bot                                      |
| `FileSystem`     | `.\Library\RSBot.FileSystem`     | Manages file system operations                                       |
| `Loader.Library` | `.\Library\RSBot.Loader.Library` | A C++ library for loading the bot (Win32/x86)                        |
| `NavMeshApi`     | `.\Library\RSBot.NavMeshApi`     | Provides navigation mesh functionalities                             |
| `XigncodeHost`   | `.\Library\RSBot.XigncodeHost`   | Native C++ Xigncode host executable (Win32/x86)                      |
| `Chat`           | `.\Plugins\RSBot.Chat`           | Manages in-game chat                                                 |
| `CommandCenter`  | `.\Plugins\RSBot.CommandCenter`  | A central command center for the bot                                 |
| `General`        | `.\Plugins\RSBot.General`        | General purpose functionalities                                      |
| `Inventory`      | `.\Plugins\RSBot.Inventory`      | Manages the character's inventory                                    |
| `Items`          | `.\Plugins\RSBot.Items`          | Handles item-related operations                                      |
| `Log`            | `.\Plugins\RSBot.Log`            | Provides logging capabilities                                        |
| `Map`            | `.\Plugins\RSBot.Map`            | Displays the in-game map and related information                     |
| `Party`          | `.\Plugins\RSBot.Party`          | Manages party-related activities                                     |
| `Protection`     | `.\Plugins\RSBot.Protection`     | Implements protection mechanisms                                     |
| `Quest`          | `.\Plugins\RSBot.Quest`          | Automates questing                                                   |
| `ServerInfo`     | `.\Plugins\RSBot.ServerInfo`     | Retrieves and displays server information                            |
| `Skills`         | `.\Plugins\RSBot.Skills`         | Manages character skills                                             |
| `Statistics`     | `.\Plugins\RSBot.Statistics`     | Collects and displays statistics                                     |
| `Python`         | `.\Plugins\RSBot.Python`         | Python scripting plugin (pythonnet, x86)                             |
| `Core.Tests`     | `.\tests\RSBot.Core.Tests`       | Headless unit/regression tests (xUnit v3 + Microsoft.Testing.Platform) |
| `SDUI`           | `.\SDUI`                         | User interface library submodule (upstream targets `net8.0-windows`) |

UI is handled by the submodule `.\SDUI`. If you encounter any issues where it doesn't exist, the build script should automatically resolve it.

### Build structure

| Name           | Directory              | Description                                                         |
| -------------- | ---------------------- | ------------------------------------------------------------------- |
| `OasisBot.exe` | `.\Build\OasisBot.exe` | Main application executable                                         |
| `Data`         | `.\Build\Data`         | Where dependencies, botbases, plugins, townscripts etc. goes        |
| `User`         | `.\Build\User`         | Autologin info, user configs and available profiles                 |
| `Logs`         | `.\Build\User\Logs`    | Logs for each character and environment stored in a ISO dated file. |
