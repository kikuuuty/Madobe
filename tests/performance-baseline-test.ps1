# Test the pass/fail policy without launching Madobe or capturing the desktop.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\PerformanceBaseline.ps1"

function Assert-Rejected($Expected, [scriptblock]$Test) {
    try { & $Test }
    catch {
        if ($_.Exception.Message -notlike $Expected) { throw }
        return
    }
    throw "Expected failure: $Expected"
}

$data = foreach ($name in 'Startup','FirstKey','ASCII','Japanese','Exit','ScrollASCII','ScrollJapanese') {
    $count = if ($name -like 'Scroll*') { 96 } elseif ($name -in 'ASCII','Japanese') { 100 } else { 10 }
    for ($i=0; $i -lt $count; $i++) {
        [pscustomobject]@{ Metric=$name; Columns=77; Rows=23; Milliseconds=10 }
    }
}
$old = New-PerformanceBaseline $data 10 10 'test' 'display'
$new = $old | ConvertTo-Json -Depth 5 | ConvertFrom-Json
$new.Metrics[0].P95 = 100 # too few observations for a P95 gate
$new.Metrics[2].Median = 12 # exactly on the limit
Compare-PerformanceBaseline $old $new
$new.Metrics[2].Median = 12.001
$new.Metrics[6].P95 = 14
Assert-Rejected 'Performance regression: ASCII Median, ScrollJapanese P95' {
    Compare-PerformanceBaseline $old $new
}
$new.Metrics[0].Grid = '78x23'
Assert-Rejected 'Missing or incompatible baseline for Startup*' { Compare-PerformanceBaseline $old $new }
$new.Display = 'different'
Assert-Rejected 'Incompatible Display*' { Compare-PerformanceBaseline $old $new }
Assert-Rejected 'Inconsistent measurements for Startup*' {
    New-PerformanceBaseline $data[1..($data.Count-1)] 10 10 'test' 'display'
}
Write-Host 'PASS performance baseline checks'
