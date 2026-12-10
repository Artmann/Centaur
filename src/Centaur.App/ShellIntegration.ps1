# Centaur shell integration. Runs after the profile, wraps whatever prompt is in effect, and
# reports the exit code, the command that ran, the folder and the prompt bounds.
$global:__centaurPrompt = $function:prompt
if (!$global:__centaurPrompt) { $global:__centaurPrompt = { "PS $PWD> " } }
# -1 until the first prompt, which takes the history as it finds it: this script itself
# lands in history once it finishes, and must not be reported as a command.
$global:__centaurLastId = -1
try {
    $c = Get-Command Set-PSReadLineOption -ErrorAction Ignore
    if ($c -and $c.Parameters.ContainsKey('PredictionSource')) {
        Set-PSReadLineOption -PredictionSource None
    }
} catch {}
function global:prompt {
    $ok = $?
    # Scoped to this call: under a profile's strict mode an unset $LASTEXITCODE throws on read.
    Set-StrictMode -Off
    $code = $global:LASTEXITCODE
    $e = [char]27
    $b = [char]7
    $s = ''
    try {
        $x = if ($ok) { 0 } elseif ($code) { $code } else { 1 }
        $s = "$e]133;D;$x$b"
        $h = Get-History -Count 1
        if ($global:__centaurLastId -eq -1) {
            $global:__centaurLastId = $h.Id
        } elseif ($h -and $h.Id -ne $global:__centaurLastId) {
            $global:__centaurLastId = $h.Id
            # Skip what PSReadLine's handler keeps out of its file (secrets, by default).
            $k = $true
            try {
                $f = (Get-PSReadLineOption).AddToHistoryHandler
                if ($f) { $k = "$($f.Invoke($h.CommandLine))" -in 'True', 'MemoryAndFile' }
            } catch {}
            if ($k) {
                $t = [regex]::Replace($h.CommandLine, '[\\;\x00-\x1f]', {
                    if ($args[0].Value -eq '\') { '\\' } else { '\x{0:x2}' -f [int][char]$args[0].Value }
                })
                $s += "$e]633;E;$t$b"
            }
        }
        if ($PWD.Provider.Name -eq 'FileSystem') {
            $p = $PWD.ProviderPath
            $n = $env:COMPUTERNAME
            if ($p.StartsWith('\\')) { $n, $p = $p.Substring(2) -split '\\', 2 }
            $u = ($p -split '\\' | ForEach-Object { [uri]::EscapeDataString($_) }) -join '/'
            $s += "$e]7;file://$n/$u$b"
        }
    } catch {}
    $global:LASTEXITCODE = $code
    try {
        # Leaves $? false for a prompt that colours itself by it.
        if (!$ok) { Write-Error x -ErrorAction Ignore }
        $r = & $global:__centaurPrompt
    } catch { $r = "PS $PWD> " }
    $global:LASTEXITCODE = $code
    "$s$e]133;A$b$r$e]133;B$b"
}
