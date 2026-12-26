param([switch]$CaptionOnly)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$temp = Join-Path ([IO.Path]::GetTempPath()) ('madobe-test-' + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($temp) | Out-Null
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$wpf = Join-Path (Split-Path -Parent $csc) 'WPF'
$exe = Join-Path $temp 'smoke.exe'
$sources = (Get-ChildItem (Join-Path $root 'src') -Filter '*.cs').FullName
try {
    $fonts = Join-Path $temp 'fonts'
    [IO.Directory]::CreateDirectory($fonts) | Out-Null
    Copy-Item -LiteralPath "$root\assets\fonts\MadobeIcons.otf" -Destination $fonts
    & $csc /nologo /target:exe /main:Madobe.Smoke /unsafe /utf8output /codepage:65001 "/win32manifest:$root\app.manifest" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Runtime.Serialization.dll `
        /r:System.Net.Http.dll "/r:$wpf\PresentationCore.dll" "/r:$wpf\WindowsBase.dll" "/resource:$root\src\vertical_scrollbar.lua,Madobe.vertical_scrollbar.lua" "/out:$exe" @sources "$PSScriptRoot\Smoke.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed.' }
    if (!$CaptionOnly) {
        & $exe $temp
        if ($LASTEXITCODE -ne 0) { throw 'Smoke test failed.' }
    }
    Copy-Item -LiteralPath (Join-Path $root 'app.config') -Destination "$exe.config"
    & $exe $temp --caption
    if ($LASTEXITCODE -ne 0) { throw 'Title bar smoke test failed.' }
} finally {
    $resolved = (Resolve-Path -LiteralPath $temp).Path
    $parent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
    if ([IO.Path]::GetDirectoryName($resolved) -eq $parent -and [IO.Path]::GetFileName($resolved) -match '^madobe-test-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
