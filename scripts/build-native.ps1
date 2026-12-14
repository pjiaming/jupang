param([switch]$Verify)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$cl = & $vswhere -latest -products '*' -find 'VC\Tools\MSVC\**\bin\Hostx64\x64\cl.exe' | Select-Object -First 1
if (!$cl) { throw 'C++ x64 build tools are required.' }
$vc = Split-Path (Split-Path (Split-Path (Split-Path $cl)))
$kit = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10'
$version = (Get-ChildItem (Join-Path $kit Include) -Directory | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1).Name
$env:INCLUDE = "$vc\include;$kit\Include\$version\ucrt;$kit\Include\$version\shared;$kit\Include\$version\um;$kit\Include\$version\winrt"
$env:LIB = "$vc\lib\x64;$kit\Lib\$version\ucrt\x64;$kit\Lib\$version\um\x64"
$output = Join-Path $root '.build\native'
New-Item -ItemType Directory -Force -Path $output | Out-Null
$assemblyInfo = Get-Content -LiteralPath (Join-Path $root 'src\Jupang\AssemblyInfo.cs') -Raw
$appVersionMatch = [regex]::Match($assemblyInfo, 'AssemblyVersion\("(\d+\.\d+\.\d+\.\d+)"\)')
if (!$appVersionMatch.Success) { throw 'AssemblyVersion was not found.' }
$appVersion = $appVersionMatch.Groups[1].Value
@"
#define JUPANG_VERSION $($appVersion.Replace('.', ','))
#define JUPANG_VERSION_TEXT "$appVersion"
"@ | Set-Content -LiteralPath (Join-Path $output 'Version.h') -Encoding ASCII
$rc = Join-Path $kit "bin\$version\x64\rc.exe"
$source = Join-Path $root 'src\Jupang.Native'
$sources = @(Get-ChildItem -LiteralPath $source -Filter '*.cpp' | ForEach-Object FullName)
$executable = Join-Path $output 'Jupang.exe'
Push-Location $source
try {
    & $rc /nologo "/i$output" "/fo$output\Jupang.res" Jupang.rc
    if ($LASTEXITCODE -ne 0) { throw 'Native resource build failed.' }
    $flags = @('/nologo', '/std:c++17', '/utf-8', '/O2', '/MT', '/EHsc', '/W4', '/WX', '/DWINVER=0x0A00', '/D_WIN32_WINNT=0x0A00', '/DPSAPI_VERSION=1', "/I$source", "/Fo$output\\")
    $libs = @('user32.lib', 'gdi32.lib', 'ole32.lib', 'oleaut32.lib', 'uiautomationcore.lib', 'gdiplus.lib', 'dwrite.lib', 'dwmapi.lib', 'shcore.lib', 'shell32.lib', 'shlwapi.lib', 'xmllite.lib', 'advapi32.lib', 'uxtheme.lib', 'comctl32.lib', 'psapi.lib')
    & $cl @flags @sources "/Fe$executable" /link /SUBSYSTEM:WINDOWS /DYNAMICBASE /NXCOMPAT "$output\Jupang.res" @libs
    if ($LASTEXITCODE -ne 0) { throw 'Native C++ build failed.' }
    if ($Verify) {
        $checks = Join-Path $output 'NativeChecks.exe'
        & $cl @flags "$PSScriptRoot\checks\NativeChecks.cpp" "$output\Common.obj" "$output\Preferences.obj" "/Fe$checks" /link /SUBSYSTEM:CONSOLE @libs
        if ($LASTEXITCODE -ne 0) { throw 'Native checks build failed.' }
        & $checks
        if ($LASTEXITCODE -ne 0) { throw 'Native checks failed.' }
    }
} finally { Pop-Location }
