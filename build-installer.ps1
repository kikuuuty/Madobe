param(
    [string]$IsccPath,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'bin')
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

$version = [version]([xml](Get-Content -Raw -LiteralPath "$PSScriptRoot\app.manifest")).assembly.assemblyIdentity.version
$appVersion = if ($version.Revision -gt 0) { $version.ToString() } else { $version.ToString(3) }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$stage = Join-Path $tempRoot ('madobe-setup-' + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($stage) | Out-Null
try {
    & "$PSScriptRoot\build.ps1" -OutputDirectory $stage | Out-Host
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
