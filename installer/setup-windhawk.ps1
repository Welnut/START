param(
    [Parameter(Mandatory = $true)][string]$AppDir,
    [ValidateSet('Auto', 'Skip')][string]$WindhawkAction = 'Auto',
    [switch]$EnableTaskbarMod,
    [switch]$EnableNotificationMod,
    [string]$ModsSourceInputDir,
    [string]$ExistingWindhawkOverride,
    [string]$InstallPortableTarget,
    [string]$OfflineInstallerPath,
    [switch]$NoLaunchWindhawk
)

$ErrorActionPreference = 'Stop'

# Ensure 64-bit PowerShell when invoked from a 32-bit installer (WOW64) so x64 START.exe loads cleanly.
if ([IntPtr]::Size -eq 4) {
    $sysnativePs = Join-Path $env:WINDIR 'Sysnative\WindowsPowerShell\v1.0\powershell.exe'
    if (Test-Path -LiteralPath $sysnativePs) {
        $relaunchArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $PSCommandPath)
        foreach ($kv in $PSBoundParameters.GetEnumerator()) {
            if ($kv.Value -is [switch]) {
                if ($kv.Value.IsPresent) { $relaunchArgs += "-$($kv.Key)" }
            } else {
                $relaunchArgs += "-$($kv.Key)"
                $relaunchArgs += [string]$kv.Value
            }
        }
        & $sysnativePs @relaunchArgs
        exit $LASTEXITCODE
    }
}

function Write-Utf8NoBom {
    param([string]$Path, [string]$Content)
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($Path, $Content, $utf8NoBom)
}

function Write-Utf16LeBom {
    param([string]$Path, [string]$Content)
    $enc = New-Object System.Text.UnicodeEncoding($false, $true)
    [System.IO.File]::WriteAllText($Path, $Content, $enc)
}

function Read-IniStorage {
    param([string]$Path)
    $values = @{}
    if (-not (Test-Path -LiteralPath $Path)) { return $values }
    $inStorage = $false
    foreach ($raw in [System.IO.File]::ReadLines($Path)) {
        $line = $raw.Trim()
        if ($line.StartsWith('[')) {
            $inStorage = $line.Equals('[Storage]', [System.StringComparison]::OrdinalIgnoreCase)
            continue
        }
        $sep = $line.IndexOf('=')
        if ($inStorage -and $sep -gt 0) {
            $k = $line.Substring(0, $sep).Trim()
            $v = $line.Substring($sep + 1).Trim().Trim('"')
            $values[$k] = $v
        }
    }
    return $values
}

function Resolve-StoragePath {
    param([string]$Root, [string]$Value)
    $expanded = [System.Environment]::ExpandEnvironmentVariables($Value)
    return [System.IO.Path]::GetFullPath([System.IO.Path]::Combine($Root, $expanded))
}

function Test-WindhawkRoot {
    param([string]$Candidate)
    if ([string]::IsNullOrWhiteSpace($Candidate)) { return $false }
    $clean = $Candidate.Trim().Trim([char]0xFEFF, '"')
    if ($clean.Length -lt 3) { return $false }
    if ($clean -match '^[A-Za-z]:[\\/]') {
        return (Test-Path -LiteralPath (Join-Path $clean 'windhawk.exe'))
    }
    return $false
}

function Find-ExistingWindhawk {
    param([string]$StartDir, [string]$Override)
    if (-not [string]::IsNullOrWhiteSpace($Override)) {
        if ($Override.Equals('NONE', [System.StringComparison]::OrdinalIgnoreCase)) { return $null }
        if (Test-WindhawkRoot $Override) { return [System.IO.Path]::GetFullPath($Override.Trim().Trim('"')) }
        return $null
    }

    $marker = Join-Path $StartDir 'windhawk-path.txt'
    if (Test-Path -LiteralPath $marker) {
        $saved = ([System.IO.File]::ReadAllText($marker)).Trim().Trim([char]0xFEFF, '"')
        if (-not $saved.Equals('disabled', [System.StringComparison]::OrdinalIgnoreCase) -and (Test-WindhawkRoot $saved)) {
            return [System.IO.Path]::GetFullPath($saved)
        }
    }

    $bundled = Join-Path $StartDir 'Windhawk'
    if (Test-WindhawkRoot $bundled) { return [System.IO.Path]::GetFullPath($bundled) }

    $local = Join-Path $env:LOCALAPPDATA 'Windhawk'
    if (Test-WindhawkRoot $local) { return [System.IO.Path]::GetFullPath($local) }

    $regPaths = @(
        'HKLM:\SOFTWARE\Windhawk',
        'HKCU:\Software\Windhawk',
        'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Windhawk',
        'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Windhawk',
        'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Windhawk'
    )
    foreach ($rp in $regPaths) {
        if (Test-Path $rp) {
            try {
                $props = Get-ItemProperty -Path $rp -ErrorAction SilentlyContinue
                $loc = $props.InstallLocation
                if ([string]::IsNullOrWhiteSpace($loc) -and -not [string]::IsNullOrWhiteSpace($props.UninstallString)) {
                    $u = $props.UninstallString.Trim().Trim('"')
                    $exeIdx = $u.IndexOf('.exe', [System.StringComparison]::OrdinalIgnoreCase)
                    if ($exeIdx -gt 0) { $u = $u.Substring(0, $exeIdx + 4).Trim().Trim('"') }
                    $loc = [System.IO.Path]::GetDirectoryName($u)
                }
                if (Test-WindhawkRoot $loc) { return [System.IO.Path]::GetFullPath($loc.Trim().Trim('"')) }
            } catch {}
        }
    }

    foreach ($pf in @($env:ProgramFiles, ${env:ProgramFiles(x86)})) {
        if (-not [string]::IsNullOrWhiteSpace($pf)) {
            $cand = Join-Path $pf 'Windhawk'
            if (Test-WindhawkRoot $cand) { return [System.IO.Path]::GetFullPath($cand) }
        }
    }
    return $null
}

function Load-StartAssembly {
    param([string]$StartDir)
    $exePath = Join-Path $StartDir 'START.exe'
    if (-not (Test-Path -LiteralPath $exePath)) {
        throw "START.exe not found in $StartDir"
    }
    $bytes = [System.IO.File]::ReadAllBytes($exePath)
    return [System.Reflection.Assembly]::Load($bytes)
}

function Download-WindhawkOfflineInstaller {
    param([string]$OutFile)
    $url = 'https://github.com/ramensoftware/windhawk/releases/download/v1.7.3/windhawk_setup_offline.exe'
    Write-Host "Downloading official v1.7.3 Windhawk offline installer..."
    Write-Host "URL: $url"
    $curl = Get-Command 'curl.exe' -ErrorAction SilentlyContinue
    if ($curl) {
        & $curl.Source -fL --retry 2 --connect-timeout 20 -o $OutFile $url
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $OutFile)) {
            Write-Warning "curl.exe failed (exit $LASTEXITCODE), falling back to Invoke-WebRequest..."
            Invoke-WebRequest -Uri $url -OutFile $OutFile -UseBasicParsing
        }
    } else {
        Invoke-WebRequest -Uri $url -OutFile $OutFile -UseBasicParsing
    }

}

function Assert-WindhawkInstaller {
    param([Parameter(Mandatory)][string]$Path)
    # Pin the offline asset from the official v1.7.3 GitHub release.
    $expected = '4d93016570f982326eebdfc9068e924ff21f6448534ea32672bb4c1d52a8193b'
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $expected) {
        throw 'Windhawk installer SHA256 mismatch. Expected the official v1.7.3 offline installer.'
    }
    $sig = Get-AuthenticodeSignature -LiteralPath $Path
    if ($sig.Status -ne 'Valid' -or !$sig.SignerCertificate) {
        throw "Windhawk signature verification failed: $($sig.Status)"
    }
}

function Get-ModMetadata {
    param([string]$SrcPath)
    $text = [System.IO.File]::ReadAllText($SrcPath, [System.Text.Encoding]::UTF8)
    $version = if ($text -match '(?m)^//\s*@version\s+(\S+)') { $Matches[1].Trim() } else { '1.0' }
    $optsRaw = if ($text -match '(?m)^//\s*@compilerOptions\s+(.+)') { $Matches[1].Trim() } else { '' }
    $opts = @()
    if (-not [string]::IsNullOrWhiteSpace($optsRaw)) {
        $opts = $optsRaw -split '\s+' | Where-Object { $_ -ne '' }
    }
    return @{ Version = $version; CompilerOptions = $opts }
}

function Update-ModIniNonDestructive {
    param(
        [string]$IniPath,
        [string]$DllName,
        [string]$IncludeList,
        [string]$Version,
        [bool]$IsTaskbar,
        [type]$GlassType
    )
    $ts = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    if (-not (Test-Path -LiteralPath $IniPath)) {
        $seed = @(
            '[Mod]',
            "LibraryFileName=$DllName",
            'Disabled=0',
            "Include=$IncludeList",
            'Architecture=x86-64',
            "Version=$Version",
            "SettingsChangeTime=$ts",
            '',
            '[Settings]',
            'theme='
        ) -join "`r`n"
        $seed += "`r`n"
        $next = if ($IsTaskbar) {
            $GlassType.GetMethod('BuildTaskbarIniContent', [type[]]@([string], [bool], [bool], [long])).Invoke($null, @($seed, $false, $false, [long]$ts))
        } else {
            $GlassType.GetMethod('BuildNotificationIniContent', [type[]]@([string], [long])).Invoke($null, @($seed, [long]$ts))
        }
        $tmp = "$IniPath." + [guid]::NewGuid().ToString('N') + '.tmp'
        try {
            Write-Utf16LeBom -Path $tmp -Content $next
            [System.IO.File]::Move($tmp, $IniPath)
        } finally {
            if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Force }
        }
        Write-Host "Created $IniPath"
        return
    }

    $bytes = [System.IO.File]::ReadAllBytes($IniPath)
    $isUtf16 = ($bytes.Length -ge 2 -and $bytes[0] -eq 0xFF -and $bytes[1] -eq 0xFE)
    if (-not $isUtf16) {
        Write-Warning "Skipping non-UTF-16LE Windhawk config: $IniPath"
        return
    }
    $original = [System.Text.Encoding]::Unicode.GetString($bytes, 2, $bytes.Length - 2)
    $next = if ($IsTaskbar) {
        $GlassType.GetMethod('BuildTaskbarIniContent', [type[]]@([string], [bool], [bool], [long])).Invoke($null, @($original, $false, $false, [long]$ts))
    } else {
        $GlassType.GetMethod('BuildNotificationIniContent', [type[]]@([string], [long])).Invoke($null, @($original, [long]$ts))
    }
    if ($Version) {
        # Change only the [Mod] section, in the same atomic write as the style updates.
        $section = [regex]::Match($next, '(?ims)^\[Mod\][^\r\n]*(?:\r?\n|$).*?(?=^\[|\z)')
        if (-not $section.Success) { throw "Missing [Mod] section in $IniPath" }
        $body = $section.Value
        foreach ($entry in @{LibraryFileName=$DllName; Version=$Version}.GetEnumerator()) {
            $key = $entry.Key
            $line = "$key=$($entry.Value)"
            $pattern = "(?im)^[ \t]*$key[ \t]*=[^\r\n]*"
            if ($body -match $pattern) {
                $body = $body -replace $pattern, $line.Replace('$','$$')
            } else {
                $body = $body.TrimEnd() + "`r`n$line`r`n"
            }
        }
        $next = $next.Remove($section.Index, $section.Length).Insert($section.Index, $body)
    }
    if ($next -ne $original) {
        $bak = "$IniPath.before-START.bak"
        if (-not (Test-Path -LiteralPath $bak)) { Copy-Item -LiteralPath $IniPath -Destination $bak -Force }
        $tmp = "$IniPath." + [guid]::NewGuid().ToString('N') + '.tmp'
        try {
            Write-Utf16LeBom -Path $tmp -Content $next
            [System.IO.File]::Replace($tmp, $IniPath, [System.Management.Automation.Language.NullString]::Value)
            Write-Host "Updated $IniPath (preserved custom sections)"
        } finally {
            if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Force }
        }
    } else {
        Write-Host "Reused existing $IniPath unchanged"
    }
}

$AppDir = [System.IO.Path]::GetFullPath($AppDir)
if (-not (Test-Path -LiteralPath $AppDir)) {
    New-Item -ItemType Directory -Force -Path $AppDir | Out-Null
}
$markerPath = Join-Path $AppDir 'windhawk-path.txt'
$installedByStartPath = Join-Path $AppDir 'windhawk-installed-by-start.txt'

if ($WindhawkAction -eq 'Skip') {
    Write-Utf8NoBom -Path $markerPath -Content 'disabled'
    Write-Host "Windhawk integration disabled (wrote windhawk-path.txt = disabled)."
    exit 0
}

$whRoot = Find-ExistingWindhawk -StartDir $AppDir -Override $ExistingWindhawkOverride
$freshInstall = $false

if ($whRoot) {
    Write-Host "Reusing existing Windhawk at: $whRoot"
} else {
    if (-not [string]::IsNullOrWhiteSpace($InstallPortableTarget)) {
        $whRoot = [System.IO.Path]::GetFullPath($InstallPortableTarget)
    } elseif ($ExistingWindhawkOverride -and $ExistingWindhawkOverride.Equals('NONE', [System.StringComparison]::OrdinalIgnoreCase)) {
        $whRoot = Join-Path $AppDir 'Windhawk'
    } else {
        $whRoot = Join-Path $env:LOCALAPPDATA 'Windhawk'
    }

    $tempSetup = $null
    $setupExe = $null
    try {
        if (-not [string]::IsNullOrWhiteSpace($OfflineInstallerPath)) {
            $setupExe = [System.IO.Path]::GetFullPath($OfflineInstallerPath)
            Write-Host "Using provided Windhawk offline installer: $setupExe"
        } else {
            $tempSetup = Join-Path ([System.IO.Path]::GetTempPath()) ('windhawk_setup_offline_' + [guid]::NewGuid().ToString('N') + '.exe')
            Download-WindhawkOfflineInstaller -OutFile $tempSetup
            $setupExe = $tempSetup
        }

        Assert-WindhawkInstaller -Path $setupExe
        Write-Host "Installing Windhawk portable edition to: $whRoot"
        # Per NSIS / Windhawk spec: /D= MUST be the final argument and MUST NOT be quoted.
        $proc = Start-Process -FilePath $setupExe -ArgumentList "/S /PORTABLE /D=$whRoot" -Wait -PassThru
        if ($proc.ExitCode -ne 0) {
            throw "Windhawk installer exited with code $($proc.ExitCode)"
        }
        if (-not (Test-WindhawkRoot $whRoot)) {
            throw "windhawk.exe not found after installation at $whRoot"
        }
        $freshInstall = $true
        Write-Utf8NoBom -Path $installedByStartPath -Content $whRoot
        Write-Host "Installed Windhawk successfully at: $whRoot"
    } finally {
        if ($tempSetup -and (Test-Path -LiteralPath $tempSetup)) {
            Remove-Item -LiteralPath $tempSetup -Force -ErrorAction SilentlyContinue
        }
    }
}

Write-Utf8NoBom -Path $markerPath -Content $whRoot

$configPath = Join-Path $whRoot 'windhawk.ini'
$storage = Read-IniStorage -Path $configPath
$isPortable = $false
$engineAppData = $null
$compilerDir = $null
$engineBinDir = $null
$appDataDir = $null

if ($storage.Count -eq 0 -and -not (Test-Path -LiteralPath $configPath)) {
    $legacyEngine = Join-Path $whRoot 'AppData\Engine'
    if (Test-Path -LiteralPath $legacyEngine) {
        $isPortable = $true
        $appDataDir = Join-Path $whRoot 'AppData'
        $engineAppData = $legacyEngine
    }
} elseif ($storage['Portable'] -eq '1') {
    $isPortable = $true
    $appDataRel = if ($storage['AppDataPath']) { $storage['AppDataPath'] } else { 'AppData' }
    $appDataDir = Resolve-StoragePath -Root $whRoot -Value $appDataRel
    $engineAppData = Join-Path $appDataDir 'Engine'
    if ($storage['CompilerPath']) {
        $compilerDir = Resolve-StoragePath -Root $whRoot -Value $storage['CompilerPath']
    }
    if ($storage['EnginePath']) {
        $engineBinDir = Resolve-StoragePath -Root $whRoot -Value $storage['EnginePath']
        $engineIni = Join-Path $engineBinDir 'engine.ini'
        if (Test-Path -LiteralPath $engineIni) {
            $engineStorage = Read-IniStorage -Path $engineIni
            if ($engineStorage['Portable'] -and $engineStorage['Portable'] -ne '1') {
                $isPortable = $false
            } elseif ($engineStorage['AppDataPath']) {
                $engineAppData = Resolve-StoragePath -Root $engineBinDir -Value $engineStorage['AppDataPath']
            }
        }
    }
}

if (-not $compilerDir) { $compilerDir = Join-Path $whRoot 'Compiler' }
if (-not $engineBinDir) {
    $engRoot = Join-Path $whRoot 'Engine'
    if (Test-Path -LiteralPath $engRoot) {
        $verDir = Get-ChildItem -LiteralPath $engRoot -Directory | Sort-Object Name -Descending | Select-Object -First 1
        if ($verDir) { $engineBinDir = $verDir.FullName }
    }
}

if (-not $isPortable) {
    Write-Host "Detected standard (non-portable) Windhawk edition. START will reuse it without modifying its registry settings."
} elseif ($EnableTaskbarMod -or $EnableNotificationMod) {
    $modsDir = Join-Path $engineAppData 'Mods'
    $mods64Dir = Join-Path $modsDir '64'
    $modsSrcDir = Join-Path $appDataDir 'ModsSource'
    New-Item -ItemType Directory -Force -Path $modsDir, $mods64Dir, $modsSrcDir | Out-Null

    # Ensure Windhawk runtime DLLs exist in Mods\64
    $runtimeSrc = Join-Path $compilerDir 'x86_64-w64-mingw32\bin'
    $runtimeMap = @(
        @{ From = 'libc++.dll'; To = 'libc++.whl' },
        @{ From = 'libunwind.dll'; To = 'libunwind.whl' },
        @{ From = 'windhawk-mod-shim.dll'; To = 'windhawk-mod-shim.dll' }
    )
    foreach ($rm in $runtimeMap) {
        $src = Join-Path $runtimeSrc $rm.From
        $dst = Join-Path $mods64Dir $rm.To
        if ((Test-Path -LiteralPath $src) -and -not (Test-Path -LiteralPath $dst)) {
            Copy-Item -LiteralPath $src -Destination $dst -Force
        }
    }

    # Ensure fresh Windhawk UI defaults (do not overwrite existing user settings.ini)
    $whSettingsIni = Join-Path $appDataDir 'settings.ini'
    if (-not (Test-Path -LiteralPath $whSettingsIni)) {
        $uiDefaults = @(
            '[Settings]',
            'Language=zh-CN',
            'LoggingVerbosity=0',
            'HideTrayIcon=1',
            'AlwaysCompileModsLocally=0',
            'DontAutoShowToolkit=0',
            'DisableToolkitHotkey=0',
            'ModTasksDialogDelay=2000',
            'SafeMode=0'
        ) -join "`r`n"
        Write-Utf16LeBom -Path $whSettingsIni -Content ($uiDefaults + "`r`n")
    }

    $asm = Load-StartAssembly -StartDir $AppDir
    $glassType = $asm.GetType('LumenTaskbarGlass')
    if (-not $glassType) { throw "Could not load LumenTaskbarGlass from START.exe" }

    $clang = Join-Path $compilerDir 'bin\clang++.exe'
    $engineLib = if ($engineBinDir) { Join-Path $engineBinDir '64\windhawk.lib' } else { $null }

    $requestedMods = @()
    if ($EnableTaskbarMod) {
        $requestedMods += @{
            Id = 'windows-11-taskbar-styler'
            Include = 'explorer.exe'
            IsTaskbar = $true
        }
    }
    if ($EnableNotificationMod) {
        $requestedMods += @{
            Id = 'windows-11-notification-center-styler'
            Include = 'ShellExperienceHost.exe|ShellHost.exe|SearchHost.exe'
            IsTaskbar = $false
        }
    }

    foreach ($mod in $requestedMods) {
        $modId = $mod.Id
        $modIni = Join-Path $modsDir "$modId.ini"
        $modSrcDst = Join-Path $modsSrcDir "$modId.wh.cpp"
        $modSrcInput = if ($ModsSourceInputDir) { Join-Path $ModsSourceInputDir "$modId.wh.cpp" } else { $null }

        $existingDllName = $null
        $hasForeignTheme = $false
        $hasForeignRule = $false
        if (Test-Path -LiteralPath $modIni) {
            $iniBytes = [System.IO.File]::ReadAllBytes($modIni)
            if ($iniBytes.Length -ge 2 -and $iniBytes[0] -eq 0xFF -and $iniBytes[1] -eq 0xFE) {
                $iniText = [System.Text.Encoding]::Unicode.GetString($iniBytes, 2, $iniBytes.Length - 2)
                $modSection = [regex]::Match($iniText, '(?ims)^\[Mod\][^\r\n]*(?:\r?\n|$).*?(?=^\[|\z)').Value
                if ($modSection -match '(?m)^[ \t]*LibraryFileName[ \t]*=(.+)$') { $existingDllName = $Matches[1].Trim() }
                if ($iniText -match '(?m)^theme=(.+)$' -and $Matches[1].Trim().Length -gt 0) { $hasForeignTheme = $true }
                if ($iniText -match '(?m)^controlStyles\[0\]\.target=(.+)$') {
                    $t = $Matches[1].Trim()
                    if ($mod.IsTaskbar -and $t -notlike '*Taskbar.TaskbarFrame*') { $hasForeignRule = $true }
                    if (-not $mod.IsTaskbar -and $t -notlike '*NotificationCenterGrid*') { $hasForeignRule = $true }
                }
            } else {
                Write-Warning "Skipping non-UTF-16LE Windhawk config: $modIni"
                continue
            }
        }

        $dllReady = $existingDllName -and (Test-Path -LiteralPath (Join-Path $mods64Dir $existingDllName) -PathType Leaf) -and
            (Get-Item -LiteralPath (Join-Path $mods64Dir $existingDllName)).Length -gt 0
        $buildRecord = "$modSrcDst.START-build"
        $needsPatchCompile = $false
        if ($mod.IsTaskbar -and -not $hasForeignTheme -and -not $hasForeignRule) {
            if (-not (Test-Path -LiteralPath $modSrcDst)) {
                $needsPatchCompile = $true
            } elseif (-not (Select-String -LiteralPath $modSrcDst -SimpleMatch 'isPrimaryMonitor' -Quiet)) {
                $needsPatchCompile = $true
            } elseif ($dllReady -and $modSrcInput -and (Test-Path -LiteralPath $modSrcInput) -and
                (Get-FileHash -LiteralPath $modSrcDst).Hash -eq (Get-FileHash -LiteralPath $modSrcInput).Hash) {
                # Earlier installers could leave bundled source beside an unrelated DLL.
                $expected = (Get-FileHash -LiteralPath $modSrcDst).Hash + ':' + (Get-FileHash -LiteralPath (Join-Path $mods64Dir $existingDllName)).Hash
                $needsPatchCompile = -not (Test-Path -LiteralPath $buildRecord) -or [IO.File]::ReadAllText($buildRecord) -ne $expected
            }
        }

        if ($dllReady -and -not $needsPatchCompile) {
            Write-Host "Reusing compiled mod $modId ($existingDllName)"
            Update-ModIniNonDestructive -IniPath $modIni -DllName $existingDllName -IncludeList $mod.Include -Version '' -IsTaskbar $mod.IsTaskbar -GlassType $glassType
            continue
        }

        if ($hasForeignTheme -or $hasForeignRule) {
            Write-Host "Preserving user-customized mod $modId without recompiling."
            continue
        }

        if (-not $modSrcInput -or -not (Test-Path -LiteralPath $modSrcInput)) {
            Write-Warning "Mod source missing for $modId at $modSrcInput"
            continue
        }
        if (-not (Test-Path -LiteralPath $clang) -or -not $engineLib -or -not (Test-Path -LiteralPath $engineLib)) {
            if (-not $freshInstall) {
                Write-Warning "Windhawk compiler not present locally ($clang / $engineLib); skipping mod compilation and reusing existing Windhawk setup."
                continue
            }
            throw "Windhawk compiler or engine lib missing ($clang / $engineLib)"
        }

        if ((Test-Path -LiteralPath $modSrcDst) -and ((Get-FileHash -LiteralPath $modSrcDst).Hash -ne (Get-FileHash -LiteralPath $modSrcInput).Hash)) {
            $srcBak = "$modSrcDst.before-START.bak"
            if (-not (Test-Path -LiteralPath $srcBak)) { Copy-Item -LiteralPath $modSrcDst -Destination $srcBak -Force }
        }
        $modSrcInput = (Resolve-Path -LiteralPath $modSrcInput).ProviderPath
        $meta = Get-ModMetadata -SrcPath $modSrcInput
        $ver = $meta.Version
        $dllName = "${modId}_${ver}_716325.dll"
        $dllOut = Join-Path $mods64Dir $dllName
        while ($dllName -eq $existingDllName -or (Test-Path -LiteralPath $dllOut)) {
            $rand = Get-Random -Minimum 100000 -Maximum 999999
            $dllName = "${modId}_${ver}_${rand}.dll"
            $dllOut = Join-Path $mods64Dir $dllName
        }

        Write-Host "Compiling Windhawk mod $modId v$ver -> $dllName ..."
        $argParts = @(
            '-std=c++23', '-O2', '-shared',
            '-DUNICODE', '-D_UNICODE',
            '-DWINVER=0x0A00', '-D_WIN32_WINNT=0x0A00', '-D_WIN32_IE=0x0A00', '-DNTDDI_VERSION=0x0A000008',
            '-D__USE_MINGW_ANSI_STDIO=0',
            '-DWH_MOD',
            "-DWH_MOD_ID=L\`"$modId\`"",
            "-DWH_MOD_VERSION=L\`"$ver\`"",
            "`"$engineLib`"",
            "`"$modSrcInput`"",
            '-include', 'windhawk_api.h',
            '-target', 'x86_64-w64-mingw32',
            '-Wl,--export-all-symbols',
            '-o', "`"$dllOut`""
        ) + $meta.CompilerOptions

        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = $clang
        $psi.WorkingDirectory = $compilerDir
        $psi.Arguments = $argParts -join ' '
        $psi.UseShellExecute = $false
        $psi.CreateNoWindow = $true
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true

        $proc = [System.Diagnostics.Process]::Start($psi)
        $stdoutTask = $proc.StandardOutput.ReadToEndAsync()
        $stderrTask = $proc.StandardError.ReadToEndAsync()
        $proc.WaitForExit()
        $stdout = $stdoutTask.Result
        $stderr = $stderrTask.Result
        if ($proc.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $dllOut -PathType Leaf) -or (Get-Item -LiteralPath $dllOut).Length -eq 0) {
            if (Test-Path -LiteralPath $dllOut -PathType Leaf) { Remove-Item -LiteralPath $dllOut -Force }
            $errLog = Join-Path ([System.IO.Path]::GetTempPath()) 'START-windhawk-setup.log'
            $msg = "Failed compiling $modId (exit $($proc.ExitCode)):`r`n$stderr`r`n$stdout"
            [System.IO.File]::WriteAllText($errLog, $msg, [System.Text.Encoding]::UTF8)
            throw $msg
        }
        Write-Host "Compiled $dllName"

        $stagedSource = "$modSrcDst." + [guid]::NewGuid().ToString('N') + '.tmp'
        try {
            Copy-Item -LiteralPath $modSrcInput -Destination $stagedSource
            Update-ModIniNonDestructive -IniPath $modIni -DllName $dllName -IncludeList $mod.Include -Version $ver -IsTaskbar $mod.IsTaskbar -GlassType $glassType
            if (Test-Path -LiteralPath $modSrcDst) {
                [IO.File]::Replace($stagedSource, $modSrcDst, [System.Management.Automation.Language.NullString]::Value)
            } else {
                [IO.File]::Move($stagedSource, $modSrcDst)
            }
            if ($mod.IsTaskbar) {
                $fingerprint = (Get-FileHash -LiteralPath $modSrcDst).Hash + ':' + (Get-FileHash -LiteralPath $dllOut).Hash
                Write-Utf8NoBom -Path $buildRecord -Content $fingerprint
            }
        } finally {
            if (Test-Path -LiteralPath $stagedSource) { Remove-Item -LiteralPath $stagedSource -Force }
        }
    }

    # Ensure Engine\settings.ini includes required host processes
    $engineSettingsIni = Join-Path $engineAppData 'settings.ini'
    $requiredInclude = if ($EnableNotificationMod) { 'explorer.exe|ShellExperienceHost.exe|ShellHost.exe|SearchHost.exe' } else { 'explorer.exe' }
    if (-not (Test-Path -LiteralPath $engineSettingsIni)) {
        $engDefaults = @(
            '[Settings]',
            'LoggingVerbosity=0',
            "Include=$requiredInclude",
            'Exclude=*',
            'ThreadAttachExempt=',
            'InjectIntoCriticalProcesses=0',
            'InjectIntoIncompatiblePrograms=0',
            'InjectIntoGames=0'
        ) -join "`r`n"
        Write-Utf16LeBom -Path $engineSettingsIni -Content ($engDefaults + "`r`n")
    } elseif ($EnableNotificationMod) {
        $engBytes = [System.IO.File]::ReadAllBytes($engineSettingsIni)
        if ($engBytes.Length -ge 2 -and $engBytes[0] -eq 0xFF -and $engBytes[1] -eq 0xFE) {
            $engText = [System.Text.Encoding]::Unicode.GetString($engBytes, 2, $engBytes.Length - 2)
            $engNext = $glassType.GetMethod('EnsureEngineInclude', [type[]]@([string], [string])).Invoke($null, @($engText, 'SearchHost.exe'))
            if ($engNext -ne $engText) {
                $bak = "$engineSettingsIni.before-START.bak"
                if (-not (Test-Path -LiteralPath $bak)) { Copy-Item -LiteralPath $engineSettingsIni -Destination $bak -Force }
                Write-Utf16LeBom -Path $engineSettingsIni -Content $engNext
            }
        }
    }
}

if (-not $NoLaunchWindhawk) {
    $whExe = Join-Path $whRoot 'windhawk.exe'
    $alreadyRunning = Get-Process -Name 'windhawk' -ErrorAction SilentlyContinue | Where-Object {
        try { [string]::Equals($_.Path, $whExe, [System.StringComparison]::OrdinalIgnoreCase) } catch { $false }
    }
    if (-not $alreadyRunning -and (Test-Path -LiteralPath $whExe)) {
        Write-Host "Starting Windhawk in background..."
        Start-Process -FilePath $whExe -ArgumentList '-tray-only' -WorkingDirectory $whRoot -WindowStyle Hidden
    }
}

Write-Host "Windhawk setup complete."
exit 0
