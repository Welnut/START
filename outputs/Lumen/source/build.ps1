Set-Location $PSScriptRoot
$d=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
& "$d\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /win32manifest:app.manifest /win32icon:Lumen.ico /out:..\START.exe /r:"$d\WPF\PresentationCore.dll" /r:"$d\WPF\PresentationFramework.dll" /r:"$d\WPF\WindowsBase.dll" /r:"$d\WPF\UIAutomationClient.dll" /r:"$d\WPF\UIAutomationTypes.dll" /r:"$d\System.Xaml.dll" /r:Microsoft.CSharp.dll /r:System.Web.Extensions.dll /r:System.Xml.Linq.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll Icons.cs Account.cs Settings.cs CloudSync.cs AppScanner.cs TaskbarGlass.cs UsageTracker.cs ShellHook.cs PropertiesWindow.cs Lumen.cs


