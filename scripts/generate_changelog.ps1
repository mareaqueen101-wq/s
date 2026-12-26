param(
    # Mandatory, but an empty value is valid: it means there is no earlier tag, so the whole history is used.
    [Parameter(Mandatory = $true)]
    [AllowEmptyString()]
    [string]$BaseSha,
    [string]$OutputFile = "commit_log.md"
)

# Force UTF-8 encoding for standard output and PowerShell 7+
$OutputEncoding = [System.Text.Encoding]::UTF8

# The GitHub repository this changelog describes. Change it here only.
$Repository = "mareaqueen101-wq/s"

Write-Host "Generating changelog since $BaseSha..."

# 1. Get commit list from git locally.
# With no earlier tag, BaseSha is empty and "..HEAD" would mean "HEAD..HEAD" (no commits),
# so the whole history is used instead.
$range = if ([string]::IsNullOrWhiteSpace($BaseSha)) { "HEAD" } else { "$BaseSha..HEAD" }
$commitsRaw = git log $range --pretty="format:%H|%s"
# A failing git command is an error, not an empty range. (An empty range exits 0.)
if ($LASTEXITCODE -ne 0) { throw "git log failed with exit code $LASTEXITCODE." }
if (-not $commitsRaw) {
    Write-Warning "No commits found in the specified range."
    # Still write the file: the release step reads it as body_path and fails if it is missing.
    "## List of changes`n- No new commits." | Set-Content -Path $OutputFile -Encoding UTF8
    exit 0
}

# Convert to objects. Split at the first '|' only: a subject may contain '|' itself.
$commits = foreach ($line in @($commitsRaw)) {
    $sha, $subject = $line.Split('|', 2)
    [pscustomobject]@{ SHA = $sha; Subject = $subject }
}

# 2. Bulk fetch metadata from GitHub API to get logins
# gh api --paginate returns a stream of JSON objects (pages)
Write-Host "Fetching GitHub metadata..."
# If the call fails, warn and use the git author names (the fallback below). This is not fatal.
try {
    $apiJson = gh api "repos/$Repository/commits?per_page=100" --paginate
    if ($LASTEXITCODE -ne 0) { throw "gh api exited with code $LASTEXITCODE." }
    $apiCommits = @($apiJson | ConvertFrom-Json)
}
catch {
    Write-Warning "Could not read commit authors from the GitHub API ($($_.Exception.Message)). Using git author names. Check GITHUB_TOKEN."
    $apiCommits = @()
}

# 3. Create mapping and build log
$log = @("## List of changes")

foreach ($c in $commits) {
    # Find matching commit in API results
    $apiMatch = $apiCommits | Where-Object { $_.sha -eq $c.SHA }
    
    $authorDisplay = ""
    if ($apiMatch -and $apiMatch.author -and $apiMatch.author.login) {
        $authorDisplay = "@" + $apiMatch.author.login
    }
    else {
        # Fallback to local git name if API resolution fails
        $localName = git log -n 1 $c.SHA --format='%an'
        if ($LASTEXITCODE -ne 0) { throw "git log failed for $($c.SHA) with exit code $LASTEXITCODE." }
        $authorDisplay = $localName.Trim()
    }

    $log += "- [$($c.Subject)](https://github.com/$Repository/commit/$($c.SHA)) - $authorDisplay"
}

# 4. Save with UTF8 encoding
$log | Set-Content -Path $OutputFile -Encoding UTF8
Write-Host "Changelog generated: $OutputFile"

