# Builds dist\Baseline.exe on Windows. Needs Visual Studio 2022 (or its Build Tools) with the .NET Framework 4.8 targeting pack.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$csc = & $vswhere -latest -products * -find 'MSBuild\Current\Bin\Roslyn\csc.exe' | Select-Object -First 1
if (-not $csc) { throw 'C# compiler not found. Install Visual Studio Build Tools.' }
$ref = "${env:ProgramFiles(x86)}\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8"
if (-not (Test-Path "$ref\mscorlib.dll")) { throw '.NET Framework 4.8 targeting pack not found.' }

New-Item -ItemType Directory -Force dist | Out-Null
$options = @('-nologo', '-noconfig', '-nostdlib', '-optimize+', '-deterministic', '-langversion:7.3', '-platform:x64', '-target:winexe',
    '-out:dist\Baseline.exe', '-win32manifest:src\app.manifest', '-win32icon:src\app.ico')
foreach ($n in 'mscorlib', 'System', 'System.Core', 'System.Drawing', 'System.Windows.Forms', 'System.Web.Extensions') { $options += "-r:$ref\$n.dll" }
$options += '-r:vendor\Microsoft.Web.WebView2.Core.dll', '-r:vendor\Microsoft.Web.WebView2.WinForms.dll'
foreach ($n in 'Core', 'WinForms') { $options += "-res:vendor\Microsoft.Web.WebView2.$n.dll,Microsoft.Web.WebView2.$n.dll" }
$options += '-res:vendor\WebView2Loader.dll,WebView2Loader.dll', '-res:src\ui.html,ui.html', '-res:src\app.ico,app.ico'

& $csc $options src\*.cs
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

$hash = (Get-FileHash dist\Baseline.exe -Algorithm SHA256).Hash.ToLower()
"$hash  Baseline.exe" | Set-Content dist\SHA256.txt -Encoding ascii
Write-Host "Built dist\Baseline.exe  $hash"
