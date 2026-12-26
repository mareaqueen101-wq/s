# Usage:
# `scripts\build.ps1
# -Clean[False, optional]
# -DoNotStart[False, optional]
# -Configuration[Debug, optional]`
# -Force[False, optional]: stop running OasisBot/sro_client processes without asking.

param(
    [string]$Configuration = "Debug",
    [switch]$Clean,
    [switch]$DoNotStart,
    [switch]$Force
)

if (-not (Test-Path ".\SDUI\SDUI\SDUI.csproj")) {
    Write-Output "SDUI submodule is missing or incomplete. Initializing and updating submodules..."
    git submodule update --init --recursive
    if ($LASTEXITCODE -ne 0) {
        Write-Error "Failed to initialize SDUI submodule."
        exit $LASTEXITCODE
    }
}

# Running OasisBot or sro_client processes are stopped only with -Force or after a yes answer. A non-interactive run
# (redirected input) never waits for a prompt: it stops and says what to do.
$running = @("OasisBot", "sro_client") | Where-Object { Get-Process -Name $_ -ErrorAction SilentlyContinue }
if ($running) {
    $names = $running -join ", "
    if (-not $Force) {
        if ([Console]::IsInputRedirected) {
            Write-Error "Running process(es): $names. Stop them, or run again with -Force. Not stopped without confirmation."
            exit 1
        }
        $answer = Read-Host "Stop running process(es) $names? [y/N]"
        if ($answer -notmatch '^(y|yes)$') {
            Write-Output "Build cancelled. The running process(es) were left alone."
            exit 1
        }
    }
    foreach ($processName in $running) {
        Stop-Process -Name $processName -Force -ErrorAction SilentlyContinue
    }
}

if ($Clean) {
    Write-Output "Performing a clean build..."
    New-Item -ItemType Directory ".\temp" -ErrorAction SilentlyContinue > $null
    Move-Item ".\Build\User" ".\temp" -ErrorAction SilentlyContinue > $null
    Remove-Item -Recurse -Force ".\Build" -ErrorAction SilentlyContinue > $null
}

Write-Output "Building with '$Configuration' configuration..."
$vsWhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path $vsWhere)) {
    Write-Error "vswhere.exe was not found at '$vsWhere'. Install Visual Studio or Visual Studio Build Tools."
    exit 1
}

$vsPath = & $vsWhere -latest -requires Microsoft.Component.MSBuild -property installationPath
if ([string]::IsNullOrWhiteSpace($vsPath)) {
    Write-Error "No Visual Studio installation with MSBuild was found."
    exit 1
}

$msBuildPath = Join-Path $vsPath "MSBuild\Current\Bin\MSBuild.exe"
if (-not (Test-Path $msBuildPath)) {
    Write-Error "MSBuild.exe was not found at '$msBuildPath'."
    exit 1
}

& $msBuildPath /p:Configuration=$Configuration /p:Platform=x86 OasisBot.sln | Tee-Object -FilePath build.log
$buildExitCode = $LASTEXITCODE

if ($Clean) {
    Move-Item ".\temp\User" ".\Build\User" -ErrorAction SilentlyContinue > $null
    Remove-Item -Recurse -Force ".\temp" -ErrorAction SilentlyContinue > $null
}

if ($buildExitCode -eq 0) {
    & $msBuildPath /p:Configuration=Release /p:Platform=Win32 Library\RSBot.XigncodeHost\XigncodeHost.vcxproj
    if ($LASTEXITCODE -ne 0) {
        Write-Output 'XigncodeHost build failed.'
        exit $LASTEXITCODE
    }
    if (!$DoNotStart) {
        Write-Output "Starting OasisBot..."
        & ".\Build\OasisBot.exe"
    }
}
else {
    Write-Output "Build failed. Check build.log for details."
    exit $buildExitCode
}
