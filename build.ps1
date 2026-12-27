param([switch]$Test)
$ErrorActionPreference = 'Stop'
$output = Join-Path $PSScriptRoot 'build'
$stage = Join-Path ([IO.Path]::GetTempPath()) ('StartBuild-' + [guid]::NewGuid().ToString('N'))
$source = Join-Path $stage 'source'
New-Item -ItemType Directory -Path $source | Out-Null
Push-Location $source
try {
    $project = Join-Path $PSScriptRoot 'outputs\Lumen\source'
    Copy-Item "$project\*.cs","$project\app.manifest","$project\Lumen.ico","$project\build.ps1" $source
    & .\build.ps1
    if ($LASTEXITCODE) { throw 'Compilation failed' }
    New-Item -ItemType Directory -Force -Path $output | Out-Null
    if ($Test) {
        $suite = Join-Path $PSScriptRoot 'work\sheen\source'
        Copy-Item "$suite\check.ps1","$suite\VerifyIsolated.cs" $source
        try {
            & .\check.ps1
        } finally {
            if (Test-Path -LiteralPath "$stage\verify.log") {
                Copy-Item "$stage\verify.log" $output -Force
            }
        }
    }
    # Keep an existing portable build in sync without copying any user data.
    $portable = Join-Path $PSScriptRoot 'outputs\Lumen\START.exe'
    $primary = Join-Path $output 'START.exe'
    $rollback = "$primary.$([guid]::NewGuid().ToString('N')).bak"
    $targets = @($primary)
    if (Test-Path -LiteralPath $portable -PathType Leaf) { $targets += $portable }
    foreach ($target in $targets) {
        $pending = "$target.$([guid]::NewGuid().ToString('N')).tmp"
        try {
            Copy-Item -LiteralPath "$stage\START.exe" -Destination $pending
            if ([IO.File]::Exists($target)) {
                if ($target -eq $primary) {
                    [IO.File]::Replace($pending, $target, $rollback)
                } else {
                    [IO.File]::Replace($pending, $target, [System.Management.Automation.Language.NullString]::Value)
                }
            } else {
                [IO.File]::Move($pending, $target)
            }
        } catch {
            if ($target -eq $portable) {
                if ([IO.File]::Exists($rollback)) {
                    [IO.File]::Replace($rollback, $primary, [System.Management.Automation.Language.NullString]::Value)
                } else {
                    [IO.File]::Delete($primary)
                }
            }
            throw
        } finally {
            if ([IO.File]::Exists($pending)) { [IO.File]::Delete($pending) }
        }
    }
    if ([IO.File]::Exists($rollback)) { [IO.File]::Delete($rollback) }
} finally {
    Pop-Location
    $resolved = (Resolve-Path -LiteralPath $stage).ProviderPath
    if ($resolved -eq $stage -and (Split-Path $resolved -Leaf) -match '^StartBuild-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
