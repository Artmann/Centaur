<#
.SYNOPSIS
    Summarises Centaur's local performance metrics.

.DESCRIPTION
    Centaur writes what it measures, a minute at a time, to metrics-yyyyMMdd.jsonl files in
    its config folder (%APPDATA%\Centaur\metrics, or $env:CENTAUR_CONFIG_DIR\metrics). This
    merges every interval in the window into one row per metric and tag set, and reads the
    percentiles off the merged buckets, so a p99 over a day is a real p99 and not an average
    of minute-long ones.

.EXAMPLE
    ./tools/metrics-report.ps1
    The last 24 hours.

.EXAMPLE
    ./tools/metrics-report.ps1 -Hours 1 -Name centaur.input
    The last hour of the input latency metrics only.
#>
param(
    [double] $Hours = 24,
    [string] $Name = '',
    [string] $Folder = ''
)

$ErrorActionPreference = 'Stop'

if (-not $Folder) {
    $root = if ($env:CENTAUR_CONFIG_DIR) { $env:CENTAUR_CONFIG_DIR } else { Join-Path ([Environment]::GetFolderPath('ApplicationData')) 'Centaur' }
    $Folder = Join-Path $root 'metrics'
}

if (-not (Test-Path $Folder)) {
    Write-Error "No metrics in $Folder yet. Centaur writes them a minute after it starts, and when it closes."
}

$since = [DateTimeOffset]::Now.AddHours(-$Hours)
$series = @{}

Get-ChildItem $Folder -Filter 'metrics-*.jsonl' | Where-Object {
    $_.LastWriteTime -ge $since.LocalDateTime.Date
} | ForEach-Object {
    foreach ($line in [IO.File]::ReadLines($_.FullName)) {
        try { $entry = $line | ConvertFrom-Json } catch { continue }
        # pwsh 7 turns the timestamp into a DateTime and 5.1 leaves it a string; the cast takes either.
        if ([DateTimeOffset]$entry.time -lt $since) { continue }
        if ($Name -and -not $entry.name.StartsWith($Name)) { continue }

        $tags = ($entry.tags.PSObject.Properties | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ','
        $key = "$($entry.name)|$tags"
        if (-not $series.ContainsKey($key)) {
            $series[$key] = [pscustomobject]@{
                Name = $entry.name; Tags = $tags; Unit = $entry.unit
                Count = 0L; Sum = 0.0; Min = [double]::MaxValue; Max = [double]::MinValue
                Buckets = @{}
            }
        }
        $s = $series[$key]
        $s.Count += [long]$entry.count
        $s.Sum += [double]$entry.sum
        $s.Min = [Math]::Min($s.Min, [double]$entry.min)
        $s.Max = [Math]::Max($s.Max, [double]$entry.max)
        foreach ($b in $entry.buckets.PSObject.Properties) {
            $s.Buckets[[int]$b.Name] = [long]$s.Buckets[[int]$b.Name] + [long]$b.Value
        }
    }
}

# Mirrors MetricSeries.Percentile: bucket i holds values up to 2^(i/4), and the zero bucket
# is int.MinValue.
function Get-Percentile($s, [double] $q) {
    $rank = [Math]::Max(1, [long][Math]::Ceiling($q * $s.Count))
    $seen = 0L
    foreach ($bucket in ($s.Buckets.Keys | Sort-Object)) {
        $seen += $s.Buckets[$bucket]
        if ($seen -ge $rank) {
            $upper = if ($bucket -eq [int]::MinValue) { 0 } else { [Math]::Pow(2, $bucket / 4) }
            return [Math]::Min([Math]::Max($upper, $s.Min), $s.Max)
        }
    }
    return $s.Max
}

if ($series.Count -eq 0) {
    Write-Host "Nothing recorded in the last $Hours hours."
    return
}

$series.Values | Sort-Object Name, Tags | ForEach-Object {
    [pscustomobject]@{
        Metric = $_.Name
        Tags   = $_.Tags
        Unit   = $_.Unit
        Count  = $_.Count
        Mean   = [Math]::Round($_.Sum / $_.Count, 2)
        P50    = [Math]::Round((Get-Percentile $_ 0.50), 2)
        P95    = [Math]::Round((Get-Percentile $_ 0.95), 2)
        P99    = [Math]::Round((Get-Percentile $_ 0.99), 2)
        Max    = [Math]::Round($_.Max, 2)
    }
} | Format-Table -AutoSize
