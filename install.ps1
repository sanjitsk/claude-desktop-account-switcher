# Installs (or updates) cprof for the current user. No administrator rights needed.
#
#   From the web:      irm https://raw.githubusercontent.com/sanjitsk/claude-desktop-account-switcher/main/install.ps1 | iex
#   From a checkout:   .\install.ps1          (builds from source with the compiler Windows already has)
#
# It copies two small programs to %USERPROFILE%\.claude-profiles\bin and adds that folder to your PATH.

# Everything runs inside a script block: with "irm | iex" the code runs in your own PowerShell session,
# and this keeps its variables and its error setting from leaking into it.
& {
    $ErrorActionPreference = 'Stop'
    $Repo = 'sanjitsk/claude-desktop-account-switcher'

    $cprofHome = if ($env:CPROF_HOME) { $env:CPROF_HOME } else { Join-Path $env:USERPROFILE '.claude-profiles' }
    $bin = Join-Path $cprofHome 'bin'
    $here = if ($PSCommandPath) { Split-Path -Parent $PSCommandPath } else { $null }   # empty under "irm | iex"
    $stage = Join-Path ([IO.Path]::GetTempPath()) ("cprof-install-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Force $stage | Out-Null

    try {
        if ($here -and (Test-Path (Join-Path $here 'src\Program.cs'))) {
            Write-Host 'Building from source...'
            & (Join-Path $here 'build.ps1') | Out-Null
            Copy-Item (Join-Path $here 'dist\cprof.exe'), (Join-Path $here 'dist\cprof-helper.exe') $stage
        }
        else {
            Write-Host "Downloading the latest release of $Repo..."
            [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
            $zip = Join-Path $stage 'cprof.zip'
            Invoke-WebRequest "https://github.com/$Repo/releases/latest/download/cprof-windows.zip" -OutFile $zip -UseBasicParsing
            Expand-Archive $zip $stage -Force
        }
        foreach ($f in 'cprof.exe', 'cprof-helper.exe') {
            if (-not (Test-Path (Join-Path $stage $f))) { throw "$f is missing from the download." }
        }

        # An older helper may be running and holding its file open.
        $old = Join-Path $bin 'cprof.exe'
        $hadProfiles = Test-Path (Join-Path $cprofHome 'config.json')
        if (Test-Path $old) { try { & $old helper stop | Out-Null } catch { } }
        Get-Process cprof-helper -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        Start-Sleep -Milliseconds 300

        New-Item -ItemType Directory -Force $bin | Out-Null
        Copy-Item (Join-Path $stage 'cprof.exe'), (Join-Path $stage 'cprof-helper.exe') $bin -Force

        # Add the folder to the user's PATH. Read it raw so entries like %USERPROFILE%\bin stay as written.
        $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Environment', $true)
        try {
            $raw = [string]$key.GetValue('Path', '', 'DoNotExpandEnvironmentNames')
            $parts = @($raw -split ';' | Where-Object { $_ })
            if (-not ($parts | Where-Object { [Environment]::ExpandEnvironmentVariables($_).TrimEnd('\') -ieq $bin.TrimEnd('\') })) {
                $kind = if ($raw) { $key.GetValueKind('Path') } else { [Microsoft.Win32.RegistryValueKind]::ExpandString }
                $key.SetValue('Path', (($parts + $bin) -join ';'), $kind)
                # Removing a variable that does not exist changes nothing, but makes Windows announce
                # "environment changed", so new terminals see the new PATH without signing out.
                [Environment]::SetEnvironmentVariable('CPROF_PATH_REFRESH', $null, 'User')
                Write-Host "Added $bin to your PATH."
            }
        }
        finally { $key.Close() }
        if (-not (($env:Path -split ';') | Where-Object { $_.TrimEnd('\') -ieq $bin.TrimEnd('\') })) { $env:Path = "$env:Path;$bin" }

        $version = & (Join-Path $bin 'cprof.exe') version
        Write-Host "Installed $version in $bin"
        if ($hadProfiles) {
            & (Join-Path $bin 'cprof.exe') repair
        }
        else {
            Write-Host ''
            Write-Host 'Next:'
            Write-Host '  cprof add Work                   a new profile with its own sign-in'
            Write-Host '  cprof add Personal --default     name and colour the Claude you already use'
            Write-Host '  cprof                            or just use the menu'
            Write-Host ''
            Write-Host '(Open a new terminal window if "cprof" is not recognised in this one.)'
        }
    }
    finally { Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue }
}
