# [OasisBot](https://silkroad-developer-community.github.io/OasisBot/)

Free, open source Silkroad Online bot for everyone to use!

Join our [Discord server](https://discord.gg/FEmNcz7QwP) for updates, announcements and discussions.

[![GitHub Issues](https://img.shields.io/github/issues/Silkroad-Developer-Community/OasisBot?label=Open%20Issues)](https://github.com/Silkroad-Developer-Community/OasisBot/issues)
[![downloads](https://img.shields.io/github/downloads/Silkroad-Developer-Community/OasisBot/total?label=Total%20Downloads)](https://github.com/Silkroad-Developer-Community/OasisBot/releases)
[![downloads-latest](https://img.shields.io/github/downloads/Silkroad-Developer-Community/OasisBot/latest/total?label=Latest%20release)](https://github.com/Silkroad-Developer-Community/OasisBot/releases/latest)

| Links                                                                                                                                                                                                                  |                                            |
| ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------ |
| [![release-latest](https://img.shields.io/github/v/release/Silkroad-Developer-Community/OasisBot?label=Latest%20Stable&style=for-the-badge)](https://github.com/Silkroad-Developer-Community/OasisBot/releases/latest) | Latest stable release                      |
| [![release-all](https://img.shields.io/badge/Latest%20Release-Nightly-FF0000?style=for-the-badge)](https://github.com/Silkroad-Developer-Community/OasisBot/releases)                                                  | Nightly releases for most recent features  |
| [![docs](https://img.shields.io/badge/OasisBot-Docs-FF00FF?style=for-the-badge)](https://Silkroad-Developer-Community.github.io/OasisBot)                                                                              | Documentation, tips & tricks and tutorials |

## Building

OasisBot targets **.NET 10 LTS** (`net10.0-windows` for WinForms/Windows projects and tests; `net10.0` for `RSBot.FileSystem` and `RSBot.NavMeshApi`), built as `x86` with native C++ `Win32` projects (`RSBot.Loader.Library` and `RSBot.XigncodeHost`). The external `SDUI` submodule currently targets `net8.0-windows` upstream and is referenced without modifying it locally.

- SDK pinned in `global.json`: `10.0.100` (`rollForward: latestFeature`, `allowPrerelease: false`; resolved to `10.0.405` on Windows CI)
- Local tools pinned in `.config/dotnet-tools.json`: `csharpier` `1.3.0`
- Visual Studio Build Tools: MSBuild with `.NET desktop development` and `Desktop development with C++` (x86/x64)

You can run the following commands for setup on Windows 10/11 *(the `winget` commands below are not executed in CI, which uses `actions/setup-dotnet`, `dotnet-install.ps1`, and the preinstalled Visual Studio C++ tools on `windows-latest`)*:

```shell
winget install Microsoft.DotNet.DesktopRuntime.10 --architecture x86 --force --accept-package-agreements --accept-source-agreements
winget install Microsoft.DotNet.SDK.10
winget install Microsoft.VisualStudio.BuildTools --override "--wait --quiet --add Microsoft.VisualStudio.Workload.VCTools --add Microsoft.VisualStudio.Workload.ManagedDesktopBuildTools --includeRecommended"
git clone --recursive https://github.com/Silkroad-Developer-Community/OasisBot.git
cd OasisBot
dotnet restore OasisBot.sln
powershell -ExecutionPolicy Bypass .\scripts\build.ps1 -Configuration Release -Clean -DoNotStart
```

To run the headless core unit tests against the `Release|x86` build produced by `scripts\build.ps1` (verified in GitHub Actions run `49837452011`; requires the x86 .NET 10 Windows Desktop Runtime):

```powershell
$env:DOTNET_ROOT = "${env:ProgramFiles(x86)}\dotnet"
$env:DOTNET_ROOT_X86 = $env:DOTNET_ROOT
.\tests\RSBot.Core.Tests\bin\x86\Release\net10.0-windows\RSBot.Core.Tests.exe
```

Setting `DOTNET_ROOT` and `DOTNET_ROOT_X86` to the x86 runtime directory in the shell running the test executable prevents an x64 `DOTNET_ROOT` (such as the one set by `actions/setup-dotnet`) from shadowing the x86 host (`HRESULT: 0x800700C1`). `scripts\build.ps1` compiles with `/p:Platform=x86`, so MSBuild emits the binary under `bin\x86\Release\net10.0-windows\` rather than `bin\Release\net10.0-windows\`.

`dotnet test --project tests\RSBot.Core.Tests\RSBot.Core.Tests.csproj -c Release --no-build` (with or without `-p:Platform=x86`) failed against the `scripts\build.ps1` solution output in CI. Using `dotnet test` against a standalone `AnyCPU` build (without `/p:Platform=x86`) has not been verified in CI.

To check formatting with CSharpier:

```shell
dotnet tool restore
dotnet tool run csharpier check .
```

To audit NuGet dependencies for known vulnerabilities, run `dotnet list` per `.csproj` (not on `OasisBot.sln`, because `dotnet list` cannot evaluate native `.vcxproj` projects):

```powershell
Get-ChildItem -Recurse -Filter '*.csproj' -File |
  Where-Object { $_.FullName -notmatch '[\\/](bin|obj|Build)[\\/]' -and $_.FullName -notmatch '[\\/]SDUI[\\/]Examples[\\/]' } |
  ForEach-Object { dotnet list $_.FullName package --vulnerable --include-transitive }
```

Alternatively, you can also install `.NET desktop development` and `Desktop development with C++` from the Visual Studio Installer.

You can take builds with <kbd>Ctrl+Shift+B</kbd> from Visual Studio or VSCode and its forks. You can also use the included [build script](scripts/build.ps1).

## Supported clients

| Region          | Version                       |
| :-------------- | :---------------------------- |
| Chinese         | ICCGame                       |
| Chinese Old     | cSRO/-R                       |
| Global          | iSRO (International Silkroad) |
| Japanese        | JSRO                          |
| Japanese Old    | JSRO_SL                       |
| Korean          | KSRO                          |
| Rigid           | iSRO 2015                     |
| Russia          | RuSro                         |
| Taiwan          | Digeam                        |
| Taiwan Old      | TSRO 110                      |
| Thailand        | Blackrogue 100                |
| Thailand        | Blackrogue 110                |
| Turkey          | TRSRO                         |
| Vietnam         | vSRO 188                      |
| Vietnam         | vSRO 193                      |
| Vietnam         | vSRO 274                      |
| Vietnam         | VTC Game                      |
| ~~Chinese Old~~ | ~~MHTC~~                      |
| ~~Japanese-R~~  |                               |

## Credits

OasisBot was originally developed by [**ngoedde**](https://github.com/ngoedde) (Niklas Gödde/torstmn/Wimbeam) and [**SDClowen**](https://github.com/myildirimofficial) (Mahmut YILDIRIM). This repository is a community-led fork maintained by the Silkroad Developer Community.
