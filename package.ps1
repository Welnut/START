param([switch]$Test)
$ErrorActionPreference = 'Stop'

$buildScript = Join-Path $PSScriptRoot 'build.ps1'
if ($Test) {
    & $buildScript -Test
} else {
    & $buildScript
}

$makensisCandidates = @()
$cmd = Get-Command 'makensis.exe' -ErrorAction SilentlyContinue
if ($cmd) { $makensisCandidates += $cmd.Source }
$makensisCandidates += @(
    (Join-Path $env:LOCALAPPDATA 'tauri\NSIS\makensis.exe'),
    (Join-Path $env:ProgramFiles 'NSIS\makensis.exe'),
    (Join-Path ${env:ProgramFiles(x86)} 'NSIS\makensis.exe')
)

$makensis = $makensisCandidates | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
if (-not $makensis) {
    throw 'NSIS compiler (makensis.exe) not found. Please install NSIS 3.x.'
}

$nsi = Join-Path $PSScriptRoot 'installer\START.nsi'
Write-Host "Using NSIS: $makensis"
& $makensis /INPUTCHARSET UTF8 $nsi
if ($LASTEXITCODE -ne 0) {
    throw "NSIS compilation failed with exit code $LASTEXITCODE"
}

$buildDir = Join-Path $PSScriptRoot 'build'
foreach ($name in @('START.exe', 'START-Setup-x64.exe')) {
    $file = Join-Path $buildDir $name
    if (Test-Path -LiteralPath $file) {
        $item = Get-Item -LiteralPath $file
        $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
        Write-Host ("{0}  ({1:N0} bytes)  SHA256: {2}" -f $name, $item.Length, $hash)
    }
}
