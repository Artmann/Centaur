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
# Marks the moment the line editor stops reading, which the terminal cannot see for a line
# typed ahead of its prompt. The original goes first: it reads $? before anything resets it.
$global:__centaurRead = $function:PSConsoleHostReadLine
if ($global:__centaurRead) {
    function global:PSConsoleHostReadLine {
        $l = & $global:__centaurRead
        [Console]::Write("$([char]27)]133;C$([char]7)")
        $l
    }
}
# PSReadLine 2.0, Windows PowerShell's, keeps the history file's mutex for good once it finds
# it abandoned, and every other shell then waits a second on each Up. PSReadLine never holds
# it across a prompt, so the prompt releases whatever this thread owns, abandoned included.
# Releasing until it throws is the only way to know, so the errors it leaves are taken back out.
function global:__centaurFreeHistory {
    $t = 'Microsoft.PowerShell.PSConsoleReadLine' -as [type]
    if (!$t) { return }
    $c = $global:Error.Count
    try {
        $f = $t.GetMethod('GetHistorySaveFileMutexName', [Reflection.BindingFlags]'NonPublic,Static,Instance')
        $n = $f.Invoke($(if (!$f.IsStatic) { $t.GetField('_singleton', [Reflection.BindingFlags]'NonPublic,Static').GetValue($null) }), @())
        if ($global:__centaurMutex.Name -ne $n) { $global:__centaurMutex = @{ Name = $n; M = [Threading.Mutex]::new($false, $n) } }
        $m = $global:__centaurMutex.M
        try { $o = $m.WaitOne(0) } catch [Threading.AbandonedMutexException] { $o = $true }
        if ($o) { try { for ($i = 0; $i -lt 64; $i++) { $m.ReleaseMutex() } } catch {} }
    } catch {}
    while ($global:Error.Count -gt $c) { $global:Error.RemoveAt(0) }
}
function global:prompt {
    $ok = $?
    # Scoped to this call: under a profile's strict mode an unset $LASTEXITCODE throws on read.
    Set-StrictMode -Off
    $code = $global:LASTEXITCODE
    $e = [char]27
    $b = [char]7
    $s = ''
    __centaurFreeHistory
    try {
        $x =if ($ok) { 0 } elseif ($code) { $code } else { 1 }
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
    # Offers to take pastes as one edit while Ctrl+V does that. Only with the wrapper above still
    # in place (reloading PSReadLine drops it), since the terminal relies on its mark.
    $v = ''
    try {
        if ("$function:PSConsoleHostReadLine" -match '__centaurRead') {
            $k = @(Get-PSReadLineKeyHandler | Where-Object { $_.Key -eq 'Ctrl+v' })
            if ($k -and !($k.Function -ne 'Paste')) { $v = ';paste=1' }
        }
    } catch {}
    $global:LASTEXITCODE = $code
    try {
        # Leaves $? false for a prompt that colours itself by it.
        if (!$ok) { Write-Error x -ErrorAction Ignore }
        $r = & $global:__centaurPrompt
    } catch { $r = "PS $PWD> " }
    $global:LASTEXITCODE = $code
    "$s$e]133;A$b$r$e]133;B$v$b"
}
