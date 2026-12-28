function Get-SampleStatistics($Measurements) {
    $values = @($Measurements | ForEach-Object { [double]$_.Value } | Sort-Object)
    if (!$values.Count) { throw 'Missing samples.' }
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
    $expected.EditBurst = $Rounds
    foreach ($kind in 'ASCII','Japanese') {
        $expected["FrameGap$kind"] = $null
        $expected["Missed$kind"] = 1
        foreach ($prefix in 'Idle','Scroll') {
            $expected["$prefix${kind}Cpu"] = 1
            $expected["$prefix${kind}Private"] = 1
        }
    }
    $metrics = foreach ($name in $expected.Keys) {
        $group = @($Data | Where-Object Metric -eq $name)
        $stats = Get-SampleStatistics $group
        $unit = switch -Wildcard ($name) {
            '*Cpu' { '%core' }; '*Private' { 'MiB' }; 'Missed*' { '%' }; default { 'ms' }
        }
        $count = $expected[$name]
        if ($name -like 'FrameGap*') {
            $missed = @($Data | Where-Object Metric -eq ($name.Replace('FrameGap','Missed')))
            # N observed frames yield N-1 intervals, out of 120 scheduled updates.
            $count = 119 - [Math]::Round(120*[double]$missed[0].Value/100)
        }
        $sizes = @($group | ForEach-Object { "$($_.Columns)x$($_.Rows)" } | Sort-Object -Unique)
        if ($sizes.Count -ne 1 -or $stats.Count -ne $count -or @($group | Where-Object Unit -ne $unit).Count) {
            throw "Inconsistent measurements for $name."
        }
        [pscustomobject]@{
            Metric = $name; Grid = $sizes[0]; Count = $stats.Count; Unit = $unit
            Median = [Math]::Round($stats.Median,3); P95 = [Math]::Round($stats.P95,3)
        }
    }
    [pscustomobject]@{
        Schema = 2; Computer = $env:COMPUTERNAME; Display = $Display; Neovim = $Version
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
        if ($old.Count -ne 1 -or $old[0].Grid -ne $new.Grid -or $old[0].Unit -ne $new.Unit -or
            ($new.Metric -notlike 'FrameGap*' -and $old[0].Count -ne $new.Count)) {
            throw "Missing or incompatible baseline for $($new.Metric)."
        }
        # Require a meaningful absolute *and* relative increase. A short run's
        # P95 can be just the worst launch, so gate it only for larger groups.
        $floor = switch -Regex ($new.Metric) {
            '^Startup$' { 10 }; '^Exit$' { 4 }; '^FirstKey$' { 3 }; '^Scroll(ASCII|Japanese)$' { 1 }
            '^Idle.*Cpu$' { 2 }; '^Scroll.*Cpu$' { 10 }; 'Private$' { 8 }; '^Missed' { 5 }; default { 2 }
        }
        foreach ($stat in 'Median','P95') {
            $reference = [double]$old[0].$stat
            if ($stat -eq 'P95' -and $new.Count -eq 1) { continue }
            if (!($reference -ge 0) -or [double]::IsInfinity($reference) -or
                ($reference -eq 0 -and $new.Unit -in 'ms','MiB')) {
                throw "Invalid baseline for $($new.Metric) $stat."
            }
            $margin = if ($stat -eq 'Median') { [Math]::Max($reference*0.15,[double]$floor) }
                      else { [Math]::Max($reference*0.25,2.0*$floor) }
            $limit = [Math]::Round($reference+$margin,3)
            $status = if ($stat -eq 'P95' -and ($new.Count -lt 40 -or $old[0].Count -lt 40)) { 'INFO' }
                      elseif ($new.$stat -gt $limit) { 'FAIL' } else { 'PASS' }
            [pscustomobject]@{
                Metric = $new.Metric; Stat = $stat; Unit = $new.Unit; Base = $reference; Now = $new.$stat
                ChangePct = $(if ($reference) { [Math]::Round(100*($new.$stat/$reference-1),1) })
                Limit = $limit; Result = $status
            }
        }
    }
    $report | Format-Table -AutoSize | Out-Host
    $failed = @($report | Where-Object Result -eq 'FAIL' | ForEach-Object { "$($_.Metric) $($_.Stat)" })
    if ($failed.Count) { throw "Performance regression: $($failed -join ', ')" }
}
