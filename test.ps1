# End-to-end test of cprof.exe in a throwaway folder. It never touches your real profiles, Desktop,
# Start menu, scheduled tasks or Claude itself. Run .\build.ps1 first.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$cprof = Join-Path $root 'dist\cprof.exe'
if (-not (Test-Path $cprof)) { throw 'dist\cprof.exe not found. Run .\build.ps1 first.' }

$box = Join-Path ([IO.Path]::GetTempPath()) ("cprof-test-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force "$box\home", "$box\desktop", "$box\start", "$box\pins" | Out-Null
$env:CPROF_HOME = "$box\home"
$env:CPROF_DESKTOP_DIR = "$box\desktop"
$env:CPROF_STARTMENU_DIR = "$box\start"
$env:CPROF_TASKBAR_DIR = "$box\pins"
$env:CPROF_NO_HELPER = '1'
$env:CPROF_CLAUDE_EXE = Join-Path $env:WINDIR 'System32\cmd.exe'   # stand-in; the tests never start it

$script:failed = 0
function Check($name, [bool]$ok) {
    if ($ok) { Write-Host "  pass  $name" } else { Write-Host "  FAIL  $name" -ForegroundColor Red; $script:failed++ }
}
function Run {
    # Windows PowerShell 5.1 turns a program's stderr lines into errors; do not let that stop the test.
    $ErrorActionPreference = 'Continue'
    $script:out = (& $cprof @args 2>&1 | ForEach-Object { "$_" }) -join "`n"
    $script:code = $LASTEXITCODE
}

try {
    Run version;                                   Check 'version prints' ($code -eq 0 -and $out -match '^cprof \d')
    Run list;                                      Check 'empty list is friendly' ($code -eq 0 -and $out -match 'No profiles yet')

    Run add Work --color blue
    Check 'add Work' ($code -eq 0 -and $out -match "Added 'Work'")
    Check 'data folder made' (Test-Path "$box\home\profiles\work")
    Check 'desktop shortcut' (Test-Path "$box\desktop\Claude Work.lnk")
    Check 'start menu shortcut' (Test-Path "$box\start\Claude Work.lnk")
    Check 'icon file' (@(Get-ChildItem "$box\home\icons" -Filter 'work-*.ico').Count -eq 1)
    $ico = Get-ChildItem "$box\home\icons" -Filter 'work-*.ico' | Select-Object -First 1
    $bytes = [IO.File]::ReadAllBytes($ico.FullName)
    Check 'icon is a 7-image .ico' ($bytes[0] -eq 0 -and $bytes[2] -eq 1 -and $bytes[4] -eq 7)

    $sh = New-Object -ComObject WScript.Shell
    $lnk = $sh.CreateShortcut("$box\start\Claude Work.lnk")
    Check 'shortcut passes --user-data-dir' ($lnk.Arguments -eq ('--user-data-dir="' + "$box\home\profiles\work" + '"'))
    Check 'shortcut uses the icon' ($lnk.IconLocation -like "$($ico.FullName)*")

    Run add Personal --default --color orange --no-desktop
    Check 'add default profile' ($code -eq 0)
    Check 'no desktop shortcut when asked' (-not (Test-Path "$box\desktop\Claude Personal.lnk"))
    Run add Work;                                  Check 'duplicate name refused' ($code -ne 0 -and $out -match 'already a profile')
    Run add Other --default;                       Check 'second default refused' ($code -ne 0)
    Run add Bad --color nope;                      Check 'bad colour refused' ($code -ne 0 -and $out -match 'Unknown colour')
    Run add 'a/b';                                 Check 'bad name refused' ($code -ne 0)

    Run list --json
    $j = $out | ConvertFrom-Json
    Check 'list --json has 2 profiles' ($j.profiles.Count -eq 2 -and $j.profiles[0].name -eq 'Work' -and $j.profiles[1].default -eq $true)
    Check 'appId is stable form' ((Get-Content "$box\home\config.json" -Raw) -match '"appId": "ClaudeProfiles.Work"')

    Run icon Work --color green --letter WK
    Check 'icon change' ($code -eq 0 -and $out -match 'green WK')
    Check 'old icon replaced by a new file' (@(Get-ChildItem "$box\home\icons" -Filter 'work-*.ico').Count -eq 1 -and -not (Test-Path $ico.FullName))
    Run icon 1 --letter ABC;                       Check 'long letter refused' ($code -ne 0)

    Run rename Work Office
    Check 'rename' ($code -eq 0 -and (Test-Path "$box\desktop\Claude Office.lnk") -and -not (Test-Path "$box\desktop\Claude Work.lnk"))
    Check 'rename keeps the data folder' ((Get-Content "$box\home\config.json" -Raw) -match 'profiles\\\\work"')
    Run list;                                      Check 'list shows renamed profile' ($out -match 'Office' -and $out -match 'Personal')

    Run doctor;                                    Check 'doctor is happy' ($code -eq 0 -and $out -match 'Everything looks good')
    Remove-Item "$box\start\Claude Office.lnk"
    Run doctor;                                    Check 'doctor notices a missing shortcut' ($code -ne 0)
    Run repair;                                    Check 'repair restores it' ($code -eq 0 -and (Test-Path "$box\start\Claude Office.lnk"))

    Run remove Office;                             Check 'remove without --yes refuses when not interactive' ($code -ne 0 -and (Test-Path "$box\desktop\Claude Office.lnk"))
    Run remove Office --yes
    Check 'remove keeps data by default' ($code -eq 0 -and (Test-Path "$box\home\profiles\work") -and -not (Test-Path "$box\desktop\Claude Office.lnk"))
    Run add Work --data-dir "$box\home\profiles\work"
    Check 're-add on an existing folder' ($code -eq 0)
    Run remove Work --yes --delete-data
    Check 'remove --delete-data deletes the folder' ($code -eq 0 -and -not (Test-Path "$box\home\profiles\work"))
    Run remove Personal --delete-data --yes;       Check 'never deletes the default data' ($code -ne 0)

    # ---- edge cases ----
    Run add My Work;                               Check 'unquoted two-word name is refused, not cut short' ($code -ne 0 -and $out -match 'quotes')
    Run add '  Spaced  ' --color red
    Check 'name is trimmed' ($code -eq 0 -and (Test-Path "$box\desktop\Claude Spaced.lnk"))
    Run add 'Claude Spaced';                       Check 'name that would reuse another shortcut is refused' ($code -ne 0)
    Run add Claude;                                Check 'the bare name Claude is refused' ($code -ne 0)
    Run icon Spaced --letter none;                 Check '--letter none removes the badge' ($code -eq 0 -and $out -match 'uses: red\.')
    Run icon Spaced --color Grey;                  Check 'colour names ignore case' ($code -eq 0)
    Run icon Spaced --color '#FFFFFF' --letter S;  Check 'white icon still draws' ($code -eq 0)
    # a folder with files that is not Claude data must never be adopted: remove --delete-data would wipe it
    New-Item -ItemType Directory -Force "$box\docs" | Out-Null; Set-Content "$box\docs\important.txt" 'keep me'
    Run add Docs --data-dir "$box\docs";           Check 'non-Claude folder with files is refused' ($code -ne 0 -and (Test-Path "$box\docs\important.txt"))
    New-Item -ItemType Directory -Force "$box\olddata\Local Storage" | Out-Null
    Run add Old --data-dir "$box\olddata";         Check 'existing Claude data folder is adopted' ($code -eq 0 -and $out -match 'stays signed in')
    Run add Bad2 --data-dir 'C:\bad|path';         Check 'invalid folder path gives a plain error' ($code -ne 0 -and $out -notmatch 'Something went wrong')
    Run add 2
    Run icon 2;                                    Check 'a profile named "2" wins over list number 2' ($out -match "^'2' uses")
    Run list extra;                                Check 'stray words are refused' ($code -ne 0)
    # copies pinned to the taskbar follow icon changes
    Copy-Item "$box\start\Claude Old.lnk" "$box\pins\Claude Old.lnk"
    Run icon Old --color pink
    $pin = (New-Object -ComObject WScript.Shell).CreateShortcut("$box\pins\Claude Old.lnk")
    Check 'pinned copy gets the new icon' (Test-Path ($pin.IconLocation -replace ',0$', ''))
    # a broken config is reported, not crashed on
    Copy-Item "$box\home\config.json" "$box\config.bak"
    Set-Content "$box\home\config.json" '{ not json'
    Run list;                                      Check 'broken config.json gives a plain error' ($code -ne 0 -and $out -match 'not valid JSON')
    Copy-Item "$box\config.bak" "$box\home\config.json" -Force
    $pathBefore = (Get-Item 'HKCU:\Environment').GetValue('Path', '', 'DoNotExpandEnvironmentNames')

    # the menu, driven by typed answers: add -> name -> colour, then quit (a default profile already exists here)
    $ErrorActionPreference = 'Continue'
    $menuOut = ("a", "Menu Test", "teal", "q" | & $cprof menu 2>&1 | ForEach-Object { "$_" }) -join "`n"
    $ErrorActionPreference = 'Stop'
    Check 'menu adds a profile' ($menuOut -match "Added 'Menu Test' \(teal M\)" -and (Test-Path "$box\desktop\Claude Menu Test.lnk"))
    # change icon from the menu: pick colour 3 (green) by number, no badge
    $ErrorActionPreference = 'Continue'
    $menuOut = ("i", "Menu Test", "3", "none", "q" | & $cprof menu 2>&1 | ForEach-Object { "$_" }) -join "`n"
    $ErrorActionPreference = 'Stop'
    Check 'menu lists colours with who uses them' ($menuOut -match '3\s+green' -and $menuOut -match 'teal\s+\(this profile now\)')
    Check 'menu picks a colour by number' ($menuOut -match "'Menu Test' now uses: green\.")
    $ErrorActionPreference = 'Continue'
    $menuOut = ("i", "Menu Test", "", "", "q" | & $cprof menu 2>&1 | ForEach-Object { "$_" }) -join "`n"
    $ErrorActionPreference = 'Stop'
    Check 'menu: Enter twice changes nothing' ($menuOut -match 'Nothing changed')

    Run uninstall --yes
    Check 'uninstall' ($code -eq 0 -and -not (Test-Path "$box\home\config.json") -and -not (Test-Path "$box\start\Claude Personal.lnk"))
    Check 'uninstall leaves PATH alone when cprof is not on it' ((Get-Item 'HKCU:\Environment').GetValue('Path', '', 'DoNotExpandEnvironmentNames') -ceq $pathBefore)
}
finally {
    Remove-Item Env:CPROF_HOME, Env:CPROF_DESKTOP_DIR, Env:CPROF_STARTMENU_DIR, Env:CPROF_TASKBAR_DIR, Env:CPROF_NO_HELPER, Env:CPROF_CLAUDE_EXE -ErrorAction SilentlyContinue
    Remove-Item $box -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:failed -gt 0) { Write-Host "`n$($script:failed) test(s) failed." -ForegroundColor Red; exit 1 }
Write-Host "`nAll tests passed."
