param(
    [string]$IsccPath,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'bin'),
    [version]$Version
)
$ErrorActionPreference = 'Stop'

if (!$IsccPath) {
    $command = Get-Command ISCC.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($command) {
        $IsccPath = $command.Source
    } else {
        foreach ($parent in @("$env:LOCALAPPDATA\Programs", $env:ProgramFiles, ${env:ProgramFiles(x86)})) {
            $candidate = Join-Path $parent 'Inno Setup 7\ISCC.exe'
            if (Test-Path -LiteralPath $candidate -PathType Leaf) {
                $IsccPath = $candidate
                break
            }
        }
    }
}
if (!$IsccPath) { throw 'Install Inno Setup 7 or specify -IsccPath.' }

$manifest = [xml](Get-Content -Raw -LiteralPath "$PSScriptRoot\app.manifest")
if ($Version) {
    if ($Version.Build -lt 0 -or $Version.Revision -ge 0 -or
        $Version.Major -gt 65535 -or $Version.Minor -gt 65535 -or $Version.Build -gt 65535) {
        throw 'Expected a three-part Windows version (0..65535 for each part).'
    }
    $manifest.assembly.assemblyIdentity.version = "$Version.0"
} else {
    $Version = [version]$manifest.assembly.assemblyIdentity.version
}
$appVersion = if ($Version.Revision -gt 0) { $Version.ToString() } else { $Version.ToString(3) }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$stage = Join-Path $tempRoot ('madobe-setup-' + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($stage) | Out-Null
try {
    $manifestPath = Join-Path $stage 'app.manifest'
    $manifest.Save($manifestPath)
    & "$PSScriptRoot\build.ps1" -OutputDirectory $stage -ManifestPath $manifestPath | Out-Host
    if ((Get-Item -LiteralPath "$stage\madobe.exe").VersionInfo.FileVersion -ne $manifest.assembly.assemblyIdentity.version) {
        throw 'Madobe file version does not match the installer.'
    }
    & $IsccPath /Q "/DStageDir=$stage" "/DAppVersion=$appVersion" "/O$stage" "$PSScriptRoot\installer\Madobe.iss"
    if ($LASTEXITCODE -ne 0) { throw "Installer compilation failed (exit $LASTEXITCODE)." }
    $name = "Madobe-$appVersion-Setup-x64.exe"
    Copy-Item -LiteralPath (Join-Path $stage $name) -Destination $out -Force
    Write-Output (Join-Path $out $name)
} finally {
    $resolved = (Resolve-Path -LiteralPath $stage).Path
    if ([IO.Path]::GetDirectoryName($resolved) -eq $tempRoot -and [IO.Path]::GetFileName($resolved) -match '^madobe-setup-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
