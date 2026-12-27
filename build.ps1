param([switch]$Test)
$ErrorActionPreference = 'Stop'
$output = Join-Path $PSScriptRoot 'build'
$stage = Join-Path ([IO.Path]::GetTempPath()) ('StartBuild-' + [guid]::NewGuid().ToString('N'))
$source = Join-Path $stage 'source'
New-Item -ItemType Directory -Path $source | Out-Null
Push-Location $source
try {
    $project = Join-Path $PSScriptRoot 'outputs\Lumen\source'
    Copy-Item "$project\*.cs","$project\Lumen.ico","$project\build.ps1" $source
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
    Copy-Item "$stage\START.exe" $output -Force
} finally {
    Pop-Location
    $resolved = (Resolve-Path -LiteralPath $stage).ProviderPath
    if ($resolved -eq $stage -and (Split-Path $resolved -Leaf) -match '^StartBuild-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
