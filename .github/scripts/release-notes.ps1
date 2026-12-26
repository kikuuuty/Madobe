# Run from the repository root at the commit being released (also used for previews).
#requires -Version 7.0
param(
    [Parameter(Mandatory)] [string]$Tag,
    [Parameter(Mandatory)] [AllowEmptyCollection()] [string[]]$PublishedTags,
    [string]$Repository = $env:GITHUB_REPOSITORY
)
$ErrorActionPreference = 'Stop'
$versionPattern = '^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$'
if ($Tag -cnotmatch $versionPattern -or !$Repository) { throw 'Expected a version tag and owner/repository.' }

# Ignore drafts, unpublished tags, newer versions and tags from other branches.
$merged = git tag --merged HEAD --sort=-version:refname
if ($LASTEXITCODE) { throw 'Could not read Git tags.' }
$previous = $merged | Where-Object {
    $_ -cmatch $versionPattern -and $_ -cin $PublishedTags -and
    [version]$_.Substring(1) -lt [version]$Tag.Substring(1)
} | Select-Object -First 1
$range = if ($previous) { "$previous..HEAD" } else { 'HEAD' }

function Format-Change([string]$text) {
    $text = ($text -replace '^\w+(\([^)]+\))?!?:\s*', '').Trim()
    if ($text -notmatch '[ぁ-んァ-ヶ一-龠]' -or $text.Length -gt 100) { return }
    # Keep a commit title on one line without embedding links, HTML or mentions.
    $text = $text -replace '@', '＠' -replace '<', '＜' -replace '>', '＞' -replace '\]\(', '］('
    $text = $text -replace '(?<=[ぁ-んァ-ヶ一-龠])(?=[a-zA-Z])|(?<=[a-zA-Z])(?=[ぁ-んァ-ヶ一-龠])', ' '
    $text = $text.TrimEnd('。') -replace 'ようにする$', 'ようになりました'
    $text = $text -replace '(?<!ま)した$|する$', 'しました'
    $text = $text -replace '(追加|対応|修正|改善|変更|更新|解消|統合|調整|最適化|強化|削除|廃止|刷新|追従|実装|非同期化|有効化|無効化)$', '$1しました'
    return "$text。"
}

# Prefer explicit notes, then features, then other application changes.
# Keep upgrade instructions separate so they never consume a bullet or get dropped.
$format = '%h%x1f%(trailers:key=Release-Note,valueonly,separator=%x1e)%x1f%(trailers:key=Migration,valueonly,separator=%x1e)'
$trailers = git log --reverse "--format=$format" $range
if ($LASTEXITCODE) { throw 'Could not read release notes.' }
$explicit = @()
$migrations = @()
$covered = @{}
foreach ($record in $trailers) {
    $id, $notes, $instructions = $record -split '\x1f', 3
    foreach ($line in $notes -split '\x1e') {
        $change = Format-Change $line
        if ($change) { $explicit += $change; $covered[$id] = $true }
    }
    foreach ($line in $instructions -split '\x1e') {
        if ($line -match '[ぁ-んァ-ヶ一-龠]') { $migrations += $line.Trim() }
    }
}

$subjects = git log --reverse --no-merges '--format=%h%x1f%s' $range -- src installer assets app.config app.manifest
if ($LASTEXITCODE) { throw 'Could not read application changes.' }
$features = @()
$other = @()
foreach ($record in $subjects) {
    $id, $subject = $record -split '\x1f', 2
    if ($covered[$id] -or $subject -match '^(fixup!|squash!|chore:|test:|docs:)') { continue }
    $change = Format-Change $subject
    if (!$change) { continue }
    if ($change -match '追加|対応|ようになりました') { $features += $change }
    else { $other += $change }
}

$changes = ($explicit + $features + $other) | Select-Object -Unique | Select-Object -First 3
if (!$changes) { $changes = "Madobe $($Tag.Substring(1)) を公開しました。" }
foreach ($change in $changes) { "- $change" }
if ($migrations) {
    ''
    '**旧版から更新する方へ**  '
    ($migrations | Select-Object -Unique) -join ('  ' + [Environment]::NewLine)
}
''
$url = "https://github.com/$Repository"
if ($previous) {
    "[変更一覧（$previous → $Tag）]($url/compare/$previous...$Tag)"
} else {
    "[使い方と設定（$Tag）]($url/blob/$Tag/README.md)"
}
