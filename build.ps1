# Builds cprof.exe (command line) and cprof-helper.exe (background helper) into .\dist
# Needs nothing installed: it uses the C# compiler that ships with Windows (.NET Framework 4.x).
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw 'The .NET Framework C# compiler (csc.exe) was not found. It ships with Windows 10 and 11.' }

$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$src = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }
$refs = '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll',
        '/r:System.Management.dll', '/r:System.Web.Extensions.dll'

& $csc /nologo /optimize+ /platform:anycpu /target:exe    /main:Cli        "/out:$dist\cprof.exe"        $refs $src
if ($LASTEXITCODE -ne 0) { throw 'Building cprof.exe failed.' }
& $csc /nologo /optimize+ /platform:anycpu /target:winexe /main:HelperMain "/out:$dist\cprof-helper.exe" $refs $src
if ($LASTEXITCODE -ne 0) { throw 'Building cprof-helper.exe failed.' }

Get-ChildItem $dist -Filter *.exe | ForEach-Object { '{0,-18} {1,7:N0} bytes' -f $_.Name, $_.Length }
