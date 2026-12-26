param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'bin'),
    [string]$ManifestPath = (Join-Path $PSScriptRoot 'app.manifest'),
    [switch]$PerformanceTest
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$wpf = Join-Path (Split-Path -Parent $compiler) 'WPF'
$out = [IO.Path]::GetFullPath($OutputDirectory)
[IO.Directory]::CreateDirectory($out) | Out-Null
$sources = (Get-ChildItem (Join-Path $root 'src') -Filter '*.cs').FullName
$options = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/unsafe', '/utf8output',
    '/codepage:65001', '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll', '/reference:System.Runtime.Serialization.dll',
    "/reference:$wpf\PresentationCore.dll", "/reference:$wpf\WindowsBase.dll",
    "/win32manifest:$ManifestPath", "/win32icon:$root\src\madobe.ico", "/resource:$root\src\vertical_scrollbar.lua,Madobe.vertical_scrollbar.lua",
    "/out:$out\madobe.exe")
if ($PerformanceTest) {
    $options += '/main:Madobe.EditorWindow'
    $sources = @($sources) + (Join-Path $root 'tests\PerformanceWindow.cs')
}
& $compiler @options @sources
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
Copy-Item -LiteralPath (Join-Path $root 'app.config') -Destination (Join-Path $out 'madobe.exe.config') -Force
$fonts = Join-Path $out 'fonts'
[IO.Directory]::CreateDirectory($fonts) | Out-Null
Copy-Item -LiteralPath "$root\assets\fonts\MadobeIcons.otf","$root\assets\fonts\NOTICE.txt" -Destination $fonts -Force
Write-Output (Join-Path $out 'madobe.exe')
