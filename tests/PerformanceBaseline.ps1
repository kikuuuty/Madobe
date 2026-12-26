function Get-LatencyStatistics($Measurements) {
    $values = @($Measurements | ForEach-Object { [double]$_.Milliseconds } | Sort-Object)
    if (!$values.Count) { throw 'Missing latency samples.' }
    $mid = [Math]::Floor($values.Count / 2)
    $median = if ($values.Count % 2) { $values[$mid] } else { ($values[$mid-1] + $values[$mid]) / 2 }
    [pscustomobject]@{
        Count = $values.Count
        Median = $median
        P95 = $values[[Math]::Ceiling(0.95 * $values.Count) - 1]
    }
}

function New-PerformanceBaseline($Data, $Rounds, $Samples, $Version, $Display) {
    $expected = [ordered]@{
        Startup = $Rounds; FirstKey = $Rounds; ASCII = $Rounds*$Samples
        Japanese = $Rounds*$Samples; Exit = $Rounds; ScrollASCII = 96; ScrollJapanese = 96
    }
    $metrics = foreach ($name in $expected.Keys) {
        $group = @($Data | Where-Object Metric -eq $name)
        $stats = Get-LatencyStatistics $group
        $sizes = @($group | ForEach-Object { "$($_.Columns)x$($_.Rows)" } | Sort-Object -Unique)
        if ($sizes.Count -ne 1 -or $stats.Count -ne $expected[$name]) {
            throw "Inconsistent measurements for $name."
        }
        [pscustomobject]@{
            Metric = $name; Grid = $sizes[0]; Count = $stats.Count
            Median = [Math]::Round($stats.Median,3); P95 = [Math]::Round($stats.P95,3)
        }
    }
    [pscustomobject]@{
        Schema = 1; Computer = $env:COMPUTERNAME; Display = $Display; Neovim = $Version
        Rounds = $Rounds; Samples = $Samples; Metrics = $metrics
    }
}

function Compare-PerformanceBaseline($Baseline, $Current) {
    foreach ($property in 'Schema','Computer','Display','Neovim','Rounds','Samples') {
        if ($Current.$property -ne $Baseline.$property) {
            throw "Incompatible $property ($($Baseline.$property) vs $($Current.$property)). Check the test environment."
        }
    }
    $report = foreach ($new in $Current.Metrics) {
        $old = @($Baseline.Metrics | Where-Object Metric -eq $new.Metric)
        if ($old.Count -ne 1 -or $old[0].Grid -ne $new.Grid -or $old[0].Count -ne $new.Count) {
            throw "Missing or incompatible baseline for $($new.Metric)."
        }
        # Require a meaningful absolute *and* relative increase. A short run's
        # P95 can be just the worst launch, so gate it only for larger groups.
        $floor = switch -Wildcard ($new.Metric) {
            'Startup' { 10 }; 'Exit' { 4 }; 'FirstKey' { 3 }; 'Scroll*' { 1 }; default { 2 }
        }
        foreach ($stat in 'Median','P95') {
            $reference = [double]$old[0].$stat
            if (!($reference -gt 0) -or [double]::IsInfinity($reference)) {
                throw "Invalid baseline for $($new.Metric) $stat."
            }
            $margin = if ($stat -eq 'Median') { [Math]::Max($reference*0.15,[double]$floor) }
                      else { [Math]::Max($reference*0.25,2.0*$floor) }
            $limit = [Math]::Round($reference+$margin,3)
            $status = if ($stat -eq 'P95' -and $new.Count -lt 40) { 'INFO' }
                      elseif ($new.$stat -gt $limit) { 'FAIL' } else { 'PASS' }
            [pscustomobject]@{
                Metric = $new.Metric; Stat = $stat; BaseMs = $reference; NowMs = $new.$stat
                ChangePct = [Math]::Round(100*($new.$stat/$reference-1),1)
                LimitMs = $limit; Result = $status
            }
        }
    }
    $report | Format-Table -AutoSize | Out-Host
    $failed = @($report | Where-Object Result -eq 'FAIL' | ForEach-Object { "$($_.Metric) $($_.Stat)" })
    if ($failed.Count) { throw "Performance regression: $($failed -join ', ')" }
}
