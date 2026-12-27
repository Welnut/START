param(
    [Parameter(Mandatory)][string]$AppDir,
    [Parameter(Mandatory)][ValidateSet('Stop', 'Enable', 'Uninstall')][string]$Action
)

$ErrorActionPreference = 'Stop'
$exe = [IO.Path]::GetFullPath((Join-Path $AppDir 'START.exe'))
if ($Action -ne 'Enable') {
    $session = [Diagnostics.Process]::GetCurrentProcess().SessionId
    $running = @(Get-Process -Name START -ErrorAction SilentlyContinue |
        Where-Object { $_.SessionId -eq $session -and $_.Path -eq $exe })
    if ($running.Count) {
        $signal = Start-Process -FilePath $exe -ArgumentList '--exit' -PassThru -WindowStyle Hidden
        if (!$signal.WaitForExit(5000) -or $signal.ExitCode -ne 0) {
            throw 'START did not accept the exit request.'
        }
        foreach ($process in $running) {
            if (!$process.WaitForExit(10000)) {
                throw 'Please exit START from its settings before continuing.'
            }
        }
    }
    if ($Action -eq 'Stop') { return }
}

if (Test-Path -LiteralPath $exe -PathType Leaf) {
    $assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe))
    $shortcut = $assembly.GetType('LumenShortcut', $true)
    if (!$shortcut::SetAutoStartQuiet(($Action -eq 'Enable'), $exe)) {
        throw 'Unable to change START automatic startup.'
    }
} elseif ($Action -eq 'Enable') {
    throw 'START.exe was not installed.'
}

if ($Action -eq 'Uninstall') {
    $link = Join-Path ([Environment]::GetFolderPath('Programs')) 'START.lnk'
    if (Test-Path -LiteralPath $link) {
        $shell = New-Object -ComObject WScript.Shell
        if ($shell.CreateShortcut($link).TargetPath -eq $exe) {
            Remove-Item -LiteralPath $link -Force
        }
    }
}
