#requires -Version 7.0
$ErrorActionPreference = 'Stop'
$generator = Join-Path $PSScriptRoot '..\.github\scripts\release-notes.ps1'
$temp = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) "madobe-notes-$([guid]::NewGuid())")

function Add-TestChange($message, $file = 'src/app.cs') {
    Add-Content $file 'change'
    git add -- $file
    git -c user.name=Test -c user.email=test@example.org commit -q --no-gpg-sign -m $message
    if ($LASTEXITCODE) { throw 'Could not create test history.' }
}

function Test-Notes($tag, $published, $expected) {
    $actual = & $generator -Tag $tag -PublishedTags $published -Repository owner/repo
    if ((($actual -join "`n") -replace ' +(?=\r?\n)','').Replace("`r",'') -cne $expected.Replace("`r",'')) {
        throw "Unexpected notes for $tag`n$($actual -join "`n")"
    }
    Write-Output "PASS $tag"
}

Push-Location $temp.FullName
try {
    git init -q
    if ($LASTEXITCODE) { throw 'Could not initialize test repository.' }
    New-Item -ItemType Directory src | Out-Null
    Add-TestChange '日本語入力に対応'
    Test-Notes v1.0.0 @() @'
- 日本語入力に対応しました。

[使い方と設定（v1.0.0）](https://github.com/owner/repo/blob/v1.0.0/README.md)
'@
    git tag v1.0.0
    git tag v1.9.0
    Add-TestChange '以前の変更を追加'
    git tag v1.10.0
    Add-TestChange '設定画面を開けるようにする'
    Add-TestChange '設定画面を開けるようにする'
    git tag v1.11.0
    Add-TestChange '説明を追加' README.md
    Add-TestChange '描画を修正'
    Add-TestChange 'fix: カーソルを修正'
    Add-TestChange @'
内部処理を変更

Release-Note: IMEの設定を追加しました。
Migration: 設定を保存し直してください。
'@
    git tag v2.0.0
    $published = @('v1.0.0','v1.9.0','v1.10.0','v2.0.0')
    Test-Notes v2.0.0 $published @'
- IME の設定を追加しました。
- 設定画面を開けるようになりました。
- 描画を修正しました。

**旧版から更新する方へ**
設定を保存し直してください。

[変更一覧（v1.10.0 → v2.0.0）](https://github.com/owner/repo/compare/v1.10.0...v2.0.0)
'@
    Add-TestChange 'Refactor renderer'
    Test-Notes v2.0.1 $published @'
- Madobe 2.0.1 を公開しました。

[変更一覧（v2.0.0 → v2.0.1）](https://github.com/owner/repo/compare/v2.0.0...v2.0.1)
'@
} finally {
    Pop-Location
    $path = (Resolve-Path -LiteralPath $temp.FullName).Path
    if ([IO.Path]::GetDirectoryName($path) -eq [IO.Path]::GetTempPath().TrimEnd('\','/') -and
        [IO.Path]::GetFileName($path) -match '^madobe-notes-[0-9a-f-]{36}$') {
        Remove-Item -LiteralPath $path -Recurse -Force
    }
}
