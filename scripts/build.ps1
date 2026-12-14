param([string]$OutputDirectory, [switch]$Verify)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$root = Split-Path -Parent $PSScriptRoot
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (!(Test-Path -LiteralPath $vswhere)) { throw '请安装 Visual Studio Build Tools（MSBuild 和 C# 编译工具）。' }
$msbuild = & $vswhere -latest -products '*' -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
if (!$msbuild) { throw '没有找到 MSBuild。' }
$sdk = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\UnionMetadata'
$metadata = Get-ChildItem -LiteralPath $sdk -Directory | Where-Object { $_.Name -match '^10\.' } | Sort-Object { [version]$_.Name } -Descending | ForEach-Object { Join-Path $_.FullName 'Windows.winmd' } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (!$metadata) { throw '请安装 Windows 10/11 SDK，需包含 Windows.winmd。' }
$refs = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
if (!(Test-Path -LiteralPath $refs)) {
    $cache = Join-Path $root '.build'
    $refs = Join-Path $cache 'net48\build\.NETFramework\v4.8'
    if (!(Test-Path -LiteralPath $refs)) {
        New-Item -ItemType Directory -Force -Path $cache | Out-Null
        $archive = Join-Path $cache 'net48.zip'
        Write-Host '下载微软 .NET Framework 4.8 开发引用（仅存入项目 .build）…'
        Invoke-WebRequest -UseBasicParsing -Uri 'https://api.nuget.org/v3-flatcontainer/microsoft.netframework.referenceassemblies.net48/1.0.3/microsoft.netframework.referenceassemblies.net48.1.0.3.nupkg' -OutFile $archive
        Expand-Archive -LiteralPath $archive -DestinationPath (Join-Path $cache 'net48') -Force
    }
}
$project = Join-Path $root 'src\Jupang\Jupang.csproj'
# End directory arguments with '/' so the closing quote survives paths with spaces in Windows PowerShell.
$buildOptions = @(
    '/nologo', '/v:minimal', '/m', '/p:Configuration=Release',
    "/p:FrameworkPathOverride=$refs", "/p:TargetFrameworkRootPath=$(Split-Path -Parent $refs)/",
    '/p:BypassFrameworkInstallChecks=true', "/p:WindowsMetadataPath=$metadata"
)
& $msbuild $project @buildOptions
if ($LASTEXITCODE -ne 0) { throw '构建失败。' }
if ($Verify) {
    # 单独编译测试入口，使用相同的源码与 WPF 资源，不改动发布文件。
    $checks = Join-Path $root '.build\checks'
    $targets = Join-Path $PSScriptRoot 'checks\Checks.targets'
    & $msbuild $project @buildOptions "/p:CustomAfterMicrosoftCommonTargets=$targets" "/p:BaseIntermediateOutputPath=$checks\obj/" "/p:OutputPath=$checks" /p:StartupObject=Jupang.Checks /p:OutputType=Exe
    if ($LASTEXITCODE -ne 0) { throw '离线检查构建失败。' }
    & (Join-Path $checks 'Jupang.Ui.exe')
    if ($LASTEXITCODE -ne 0) { throw '离线检查未通过。' }
}
$dist = if ($OutputDirectory) { [IO.Path]::GetFullPath($OutputDirectory) } else { Join-Path $root 'dist' }
New-Item -ItemType Directory -Force -Path $dist | Out-Null
& (Join-Path $PSScriptRoot 'build-native.ps1') -Verify:$Verify
Copy-Item -LiteralPath (Join-Path $root '.build\native\Jupang.exe') -Destination $dist
Copy-Item -LiteralPath (Join-Path $root 'src\Jupang\bin\Release\Jupang.Ui.exe') -Destination (Join-Path $dist 'Jupang.Ui.exe')
Copy-Item -LiteralPath (Join-Path $root 'src\Jupang\bin\Release\Jupang.Ui.exe.config') -Destination (Join-Path $dist 'Jupang.Ui.exe.config')
$legacyConfig = Join-Path $dist 'Jupang.exe.config'
if (Test-Path -LiteralPath $legacyConfig) { Remove-Item -LiteralPath $legacyConfig }
Write-Host "已生成 $dist\Jupang.exe"
