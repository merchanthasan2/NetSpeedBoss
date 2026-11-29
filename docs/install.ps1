# NetSpeed Boss Windows installer — https://merchanthasan2.github.io/NetSpeedBoss/
# Usage: irm https://merchanthasan2.github.io/NetSpeedBoss/install.ps1 | iex
& {
    $ErrorActionPreference = 'Stop'

    if ($env:OS -ne 'Windows_NT') {
        throw 'NetSpeed Boss requires Windows 10 or Windows 11.'
    }
    if (-not [Environment]::Is64BitOperatingSystem) {
        throw 'NetSpeed Boss requires 64-bit Windows (x64 or ARM64).'
    }

    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    } catch {}

    $url = 'https://github.com/merchanthasan2/NetSpeedBoss/releases/latest/download/NetSpeedBoss-Setup.exe'
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ("NetSpeedBoss-Setup-" + $PID + ".exe")

    Write-Host 'Downloading latest NetSpeed Boss installer...' -ForegroundColor Cyan
    $prevProgress = $ProgressPreference
    try {
        $ProgressPreference = 'SilentlyContinue'
        Invoke-WebRequest -Uri $url -OutFile $tmp -UseBasicParsing
    } finally {
        $ProgressPreference = $prevProgress
    }

    try {
        if (-not (Test-Path $tmp) -or (Get-Item $tmp).Length -lt 50KB) {
            throw 'Downloaded installer appears incomplete.'
        }

        $header = New-Object byte[] 2
        $fs = [IO.File]::OpenRead($tmp)
        try {
            $read = $fs.Read($header, 0, 2)
        } finally {
            $fs.Dispose()
        }
        if ($read -lt 2 -or $header[0] -ne 0x4D -or $header[1] -ne 0x5A) {
            throw 'Downloaded file is not a valid Windows executable.'
        }

        Write-Host 'Installing NetSpeed Boss (per-user, no admin required)...' -ForegroundColor Cyan
        $proc = Start-Process -FilePath $tmp -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait -PassThru
        if ($proc.ExitCode -ne 0) {
            throw "Installer exited with code $($proc.ExitCode)."
        }
    } finally {
        Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
    }

    $exe = $null
    $regPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{7C1E4A52-9B3D-4E8F-A6D1-2F5B8C9E0A41}_is1'
    if (Test-Path $regPath) {
        $loc = (Get-ItemProperty -Path $regPath -Name 'InstallLocation' -ErrorAction SilentlyContinue).InstallLocation
        if ($loc) {
            $candidate = Join-Path $loc 'NetSpeedBoss.exe'
            if (Test-Path $candidate) { $exe = $candidate }
        }
    }
    if (-not $exe) {
        $fallback = Join-Path $env:LOCALAPPDATA 'Programs\NetSpeed Boss\NetSpeedBoss.exe'
        if (Test-Path $fallback) { $exe = $fallback }
    }

    if ($exe) {
        Start-Process -FilePath $exe
    }

    Write-Host 'NetSpeed Boss installed! Your live speed meter is now on the taskbar.' -ForegroundColor Green
}
