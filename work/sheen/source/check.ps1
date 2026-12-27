Set-Location $PSScriptRoot
$d=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
& "$d\csc.exe" /nologo /target:exe /main:VerifyIntegration /platform:x64 /optimize+ /win32manifest:app.manifest /win32icon:Lumen.ico /out:..\VerifyIsolated.exe /r:"$d\WPF\PresentationCore.dll" /r:"$d\WPF\PresentationFramework.dll" /r:"$d\WPF\WindowsBase.dll" /r:"$d\WPF\UIAutomationClient.dll" /r:"$d\WPF\UIAutomationTypes.dll" /r:"$d\System.Xaml.dll" /r:Microsoft.CSharp.dll /r:System.Web.Extensions.dll /r:System.Xml.Linq.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll Icons.cs Account.cs Settings.cs CloudSync.cs AppScanner.cs TaskbarGlass.cs UsageTracker.cs ShellHook.cs PropertiesWindow.cs Lumen.cs VerifyIsolated.cs
if ($LASTEXITCODE) { throw 'Test compilation failed' }
$data = Join-Path (Split-Path $PSScriptRoot -Parent) ('VerifyData-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $data | Out-Null
try {
    & ..\VerifyIsolated.exe "--data-dir=$data" *> ..\verify.log
    $testExit = $LASTEXITCODE
    Get-Content ..\verify.log -Tail 7
    if ($testExit -or !(Select-String -Path ..\verify.log -SimpleMatch 'ISOLATED_SUITE_PASSED' -Quiet)) {
        throw 'Tests failed'
    }
} finally {
    $resolved = (Resolve-Path -LiteralPath $data).ProviderPath
    if ($resolved -eq $data -and (Split-Path $resolved -Leaf) -match '^VerifyData-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
