[CmdletBinding(DefaultParameterSetName='Console')]
param(
    [ValidateRange(1,1000)][int]$Rounds = 10,
    [ValidateRange(1,16)][int]$Samples = 10,
    [string]$CsvPath,
    [Parameter(Mandatory,ParameterSetName='Workloads')][switch]$Workloads,
    [Parameter(ParameterSetName='Console')][switch]$Check,
    [Parameter(Mandatory,ParameterSetName='Save')][switch]$SaveBaseline,
    [Parameter(Mandatory,ParameterSetName='Compare')][switch]$CompareBaseline,
    [Parameter(ParameterSetName='Save')][Parameter(ParameterSetName='Compare')]
    [string]$BaselinePath
)
$ErrorActionPreference = 'Stop'
$desktop = $SaveBaseline -or $CompareBaseline
if ($Workloads) {
    if (!$PSBoundParameters.ContainsKey('Rounds')) { $Rounds = 3 }
    if (!$CsvPath) { $CsvPath = Join-Path $PSScriptRoot '..\bin\workloads.csv' }
    . "$PSScriptRoot\Workloads.ps1"
}
. "$PSScriptRoot\PerformanceBaseline.ps1"

$root = Split-Path $PSScriptRoot -Parent
$nvim = if ($env:MADOBE_NVIM) { (Get-Item -LiteralPath $env:MADOBE_NVIM).FullName }
        else { (Get-Command nvim.exe -CommandType Application | Select-Object -First 1).Source }
$version = & $nvim --version | Select-Object -First 1
if ($desktop) {
    if (!$BaselinePath) { $BaselinePath = Join-Path $root 'bin\performance-baseline-v2.json' }
    if ($Rounds -lt 10 -or $Samples -lt 5) { throw 'Use at least 10 rounds and 5 samples for regression checks.' }
    $BaselinePath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($BaselinePath)
    if ($CsvPath -and $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($CsvPath) -eq $BaselinePath) {
        throw 'Choose a separate -CsvPath for raw measurements.'
    }
    if ($CompareBaseline -and !(Test-Path -LiteralPath $BaselinePath -PathType Leaf)) {
        throw "Missing baseline: $BaselinePath. Run with -SaveBaseline on a known good build first."
    }
    if ($CompareBaseline) {
        $previous = Get-Content -LiteralPath $BaselinePath -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($previous.Schema -ne 2) { throw 'Incompatible schema. Run -SaveBaseline for the expanded tests first.' }
    }
}
$temp = Join-Path ([IO.Path]::GetTempPath()) ('madobe-perf-' + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($temp) | Out-Null
try {
    & "$root\build.ps1" -OutputDirectory $temp -PerformanceTest | Out-Null
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    & $csc /nologo /target:exe /platform:x64 /optimize+ /codepage:65001 "/out:$temp\measure.exe" "$PSScriptRoot\Performance.cs" "$PSScriptRoot\DesktopPerformance.cs" "$PSScriptRoot\Workloads.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Benchmark compilation failed.' }

    # Give the runner its own hidden Windows console. Never write to the
    # caller's input buffer, or send keystrokes to the foreground window.
    $arguments = "$Rounds $Samples"
    if ($Workloads) {
        New-WorkloadFiles $root $temp $nvim
        Copy-Item -LiteralPath "$PSScriptRoot\workload.vim" -Destination $temp
        $arguments += ' workloads'
    }
    if ($desktop) {
        Copy-Item -LiteralPath "$PSScriptRoot\input.vim","$PSScriptRoot\scroll.vim","$PSScriptRoot\Frames.cpp" -Destination $temp
        Push-Location -LiteralPath $temp
        try {
            & "$PSScriptRoot\build-frames.cmd"
            if ($LASTEXITCODE -ne 0) { throw 'Desktop capture needs Visual Studio C++ x64 build tools and the Windows SDK.' }
        } finally { Pop-Location }
        $arguments += ' desktop'
    }
    $info = New-Object Diagnostics.ProcessStartInfo "$temp\measure.exe",$arguments
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.WorkingDirectory = $temp
    $info.EnvironmentVariables['MADOBE_NVIM'] = $nvim
    $info.EnvironmentVariables.Remove('NVIM')
    $info.EnvironmentVariables.Remove('TERM')
    $info.EnvironmentVariables.Remove('MADOBE_TEST_SCROLL')
    $info.EnvironmentVariables.Remove('MADOBE_TEST_DESKTOP')
    if ($desktop -or $Workloads) { $info.EnvironmentVariables['MADOBE_TEST_DESKTOP'] = '1' }
    foreach ($kind in 'CONFIG','DATA','CACHE','STATE') {
        $info.EnvironmentVariables["XDG_$($kind)_HOME"] = Join-Path $temp $kind
    }
    Write-Host "$nvim ($version)"
    if ($Workloads) { Write-Host "Measuring $Rounds rounds of five full-screen file workloads." }
    elseif ($desktop) { Write-Host "Measuring $Rounds rounds and full-screen scrolling. Keep the primary screen unobstructed." }
    else { Write-Host "Warming up once, then measuring $Rounds pairs..." }
    $runner = [Diagnostics.Process]::Start($info)
    try {
        $runner.WaitForExit()
        if ($runner.ExitCode -ne 0) {
            if (Test-Path -LiteralPath "$temp\failure.txt") {
                throw (Get-Content -LiteralPath "$temp\failure.txt" -Raw -Encoding UTF8)
            }
            throw "Benchmark failed (exit $($runner.ExitCode))."
        }
    } finally { $runner.Dispose() }
    if ($Workloads) {
        $CsvPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($CsvPath)
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($CsvPath)) | Out-Null
        Export-WorkloadResults $temp $CsvPath $Rounds $version
        return
    }
    if ($CsvPath) { Copy-Item -LiteralPath "$temp\samples.csv" -Destination $CsvPath }
    $data = Import-Csv -LiteralPath "$temp\samples.csv"
    if ($desktop) {
        $display = [IO.File]::ReadAllText("$temp\display.txt")
        $current = New-PerformanceBaseline $data $Rounds $Samples $version $display
        if ($SaveBaseline) {
            $current.Metrics | Format-Table -AutoSize | Out-Host
            [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($BaselinePath)) | Out-Null
            $current | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $BaselinePath -Encoding UTF8
            Write-Host "Saved baseline: $BaselinePath"
        } else {
            Compare-PerformanceBaseline $previous $current
        }
        return
    }
    Write-Host "Grid $($data[0].Columns) x $($data[0].Rows), times in ms, ratio = Madobe / Console (median)"
    $slower = @()
    $summary = foreach ($metric in 'Startup','FirstKey','ASCII','Japanese','Exit') {
        $group = $data | Where-Object Metric -eq $metric
        $gui = Get-SampleStatistics ($group | Where-Object Target -eq 'Madobe')
        $tui = Get-SampleStatistics ($group | Where-Object Target -eq 'Console')
        if ($gui.Median -gt $tui.Median) { $slower += $metric }
        [pscustomobject]@{
            Metric = $metric
            N = $gui.Count
            Madobe = [Math]::Round($gui.Median,3)
            Console = [Math]::Round($tui.Median,3)
            Ratio = [Math]::Round($gui.Median / $tui.Median,3)
            MadobeP95 = [Math]::Round($gui.P95,3)
            ConsoleP95 = [Math]::Round($tui.P95,3)
            Goal = if ($gui.Median -le $tui.Median) { 'PASS' } else { 'MISS' }
        }
    }
    $summary | Format-Table -AutoSize | Out-Host
    if ($Check -and $slower.Count) { throw "Madobe median exceeded console: $($slower -join ', ')" }
} finally {
    $resolved = (Resolve-Path -LiteralPath $temp).Path
    $parent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
    if ([IO.Path]::GetDirectoryName($resolved) -eq $parent -and [IO.Path]::GetFileName($resolved) -match '^madobe-perf-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
