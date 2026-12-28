function Export-WorkloadResults($Directory, $CsvPath, $Rounds, $Version) {
    $data = Import-Csv "$Directory\samples.csv"
    $files = Import-Csv "$Directory\files.csv"
    $summary = foreach ($f in $files) {
        $rows = @($data | Where-Object File -eq $f.File)
        $grid = @($rows | ForEach-Object { "$($_.Columns)x$($_.Rows)" } | Sort-Object -Unique)
        if ($grid.Count -ne 1) { throw "Missing or inconsistent grid for $($f.File)" }
        foreach ($round in 1..$Rounds) {
            $run = @($rows | Where-Object Round -eq $round)
            if (@($run | Where-Object Metric -eq Scroll).Count -ne 96 -or
                @($run | Where-Object Metric -eq Startup).Count -ne 1 -or
                @($run.Pid | Sort-Object -Unique).Count -ne 2) { throw "Incomplete $($f.File) round $round" }
            foreach ($target in 'Madobe','Neovim') {
                foreach ($phase in 'Idle','Start','Middle','End','Paced') {
                    $samples = @($run | Where-Object { $_.Target -eq $target -and $_.Phase -eq $phase })
                    foreach ($name in 'Cpu','Private') {
                        if (@($samples | Where-Object Metric -eq $name).Count -ne 1) { throw "Missing $target $phase $name" }
                    }
                }
            }
        }
        $groups = @($rows | Group-Object Target,Metric,Phase)
        $groups += [pscustomobject]@{ Group=@($rows | Where-Object Metric -eq Scroll) }
        foreach ($group in $groups) {
            $first = $group.Group[0]
            $stats = Get-SampleStatistics $group.Group
            $phase = if ($group -eq $groups[-1]) { 'All' } else { $first.Phase }
            [pscustomobject]@{ File=$f.File; Grid=$grid[0]; Target=$first.Target; Phase=$phase
                Metric=$first.Metric; Unit=$first.Unit; N=$stats.Count; Median=[Math]::Round($stats.Median,3)
                P95=[Math]::Round($stats.P95,3) }
        }
    }
    Copy-Item "$Directory\samples.csv" -Destination $CsvPath
    $summary | Export-Csv "$CsvPath.summary.csv" -NoTypeInformation -Encoding UTF8
    [pscustomobject]@{ Neovim=$Version; Rounds=$Rounds; Files=$files } |
        ConvertTo-Json -Depth 4 | Set-Content "$CsvPath.files.json" -Encoding UTF8
    $summary | Format-Table -AutoSize | Out-Host
    Write-Host "Saved samples, summary and file manifest: $CsvPath"
}

function New-WorkloadFiles($Root, $Directory, $Nvim) {
    $utf8 = [Text.UTF8Encoding]::new($false)
    $lua = Join-Path (Split-Path (Split-Path $Nvim)) 'share\nvim\runtime\lua'
    if ($env:VIMRUNTIME) { $lua = Join-Path $env:VIMRUNTIME 'lua' }
    $manifest = foreach ($case in 'Mixed.cs','Runtime.lua','Large.lua','Long.lua','Japanese.txt') {
        $path = Join-Path $Directory $case
        $writer = [IO.StreamWriter]::new($path,$false,$utf8)
        $writer.NewLine = "`n"
        try {
            switch ($case) {
                'Mixed.cs' {
                    $files = Get-ChildItem "$Root\src\*.cs" | Sort-Object Name
                    $lines = foreach ($file in $files) { [IO.File]::ReadAllLines($file.FullName) }
                    if ($lines.Count -lt 5000) { throw 'Need at least 5000 lines of Madobe source.' }
                    # Keep the settings UI, which has most of the Japanese strings.
                    foreach ($line in $lines[-5000..-1]) { $writer.WriteLine($line) }
                }
                'Runtime.lua' {
                    $files = Get-ChildItem $lua -Recurse -File -Filter '*.lua' |
                        Where-Object FullName -NotMatch '_meta|\.gen\.' | Sort-Object FullName
                    $count = 0
                    foreach ($file in $files) {
                        foreach ($line in [IO.File]::ReadLines($file.FullName)) {
                            $writer.WriteLine($line)
                            if (++$count -eq 50000) { break }
                        }
                        if ($count -eq 50000) { break }
                    }
                    if ($count -ne 50000) { throw "Not enough Lua source under $lua. Set VIMRUNTIME to a complete Neovim runtime." }
                }
                'Large.lua' {
                    # Match the smaller Lua file's line length and syntax distribution.
                    $chunk = [IO.File]::ReadAllText((Join-Path $Directory 'Runtime.lua'))
                    for ($i=0; $i -lt 10; $i++) { $writer.Write($chunk) }
                }
                'Long.lua' {
                    $payload = '0123456789abcdef' * 625
                    for ($i=1; $i -le 1500; $i++) {
                        $prefix = "local item_$i = '"
                        $writer.WriteLine($prefix + $payload.Substring(0,9999-$prefix.Length) + "'")
                    }
                }
                'Japanese.txt' {
                    foreach ($doc in 'README.md','tests\performance.md') {
                        foreach ($line in [IO.File]::ReadLines((Join-Path $Root $doc))) {
                            if ($line -notmatch '[\u3040-\u9fff]') { continue }
                            $text = $line -replace '\[([^\]]+)\]\([^)]+\)','$1'
                            foreach ($part in ($text -split '(?<=[\u3002\uff01\uff1f])')) {
                                for ($i=0; $i -lt $part.Length; $i+=24) {
                                    $writer.WriteLine($part.Substring($i,[Math]::Min(24,$part.Length-$i)))
                                }
                            }
                        }
                    }
                }
            }
        } finally { $writer.Dispose() }
        [pscustomobject]@{ File=$case; Lines=[Linq.Enumerable]::Count([IO.File]::ReadLines($path))
            Bytes=(Get-Item $path).Length; SHA256=(Get-FileHash $path).Hash }
    }
    $manifest | Export-Csv "$Directory\files.csv" -Encoding UTF8 -NoTypeInformation
    $manifest | Format-Table File,Lines,Bytes | Out-Host
}
