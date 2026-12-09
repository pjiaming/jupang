param([string]$CompilerPath)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$root = Split-Path -Parent $PSScriptRoot
$payload = Join-Path $root '.build\installer-payload'
$output = Join-Path $root 'releases'
$versionText = Get-Content -LiteralPath (Join-Path $root 'src\Jupang\AssemblyInfo.cs') -Raw
$match = [regex]::Match($versionText, 'AssemblyVersion\("(\d+\.\d+\.\d+)\.\d+"\)')
if (!$match.Success) { throw '未找到应用版本号。' }
$version = $match.Groups[1].Value

if (!$CompilerPath) {
    $installed = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($installed) { $CompilerPath = $installed.Source }
}
if (!$CompilerPath) {
    $tools = Join-Path $root '.build\tools\innosetup-6.7.3'
    $CompilerPath = Join-Path $tools 'tools\ISCC.exe'
    if (!(Test-Path -LiteralPath $CompilerPath)) {
        $archive = Join-Path $root '.build\tools\innosetup-6.7.3.zip'
        New-Item -ItemType Directory -Path (Split-Path -Parent $archive) -Force | Out-Null
        Write-Host '下载 Inno Setup 6.7.3 编译工具（仅缓存到项目 .build）…'
        Invoke-WebRequest -UseBasicParsing -Uri 'https://api.nuget.org/v3-flatcontainer/tools.innosetup/6.7.3/tools.innosetup.6.7.3.nupkg' -OutFile $archive
        Expand-Archive -LiteralPath $archive -DestinationPath $tools -Force
    }
    foreach ($name in @('ISCC.exe', 'ISCmplr.dll', 'ISPP.dll')) {
        $signature = Get-AuthenticodeSignature -LiteralPath (Join-Path (Split-Path -Parent $CompilerPath) $name)
        if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'CN=Pyrsys B\.V\.') {
            throw "Inno Setup 编译工具签名无效：$name"
        }
    }
}
if (!(Test-Path -LiteralPath $CompilerPath -PathType Leaf)) { throw "找不到 Inno Setup 编译器：$CompilerPath" }

& (Join-Path $PSScriptRoot 'build.ps1') -OutputDirectory $payload
New-Item -ItemType Directory -Path $output -Force | Out-Null
& $CompilerPath "/DAppVersion=$version" "/DPayloadDir=$payload" "/DResultDir=$output" (Join-Path $root 'packaging\Jupang.iss')
if ($LASTEXITCODE -ne 0) { throw '安装包构建失败。' }

$portable = Join-Path $output "Jupang-$version-Windows-x64-Portable.zip"
Copy-Item -LiteralPath (Join-Path $root 'packaging\Portable-README.txt') -Destination (Join-Path $payload 'README.txt')
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $payload 'LICENSE.txt')
Copy-Item -LiteralPath (Join-Path $root 'packaging\ThirdPartyNotices.txt') -Destination $payload
$portableFiles = @('Jupang.exe', 'Jupang.Ui.exe', 'Jupang.Ui.exe.config', 'README.txt', 'LICENSE.txt', 'ThirdPartyNotices.txt') | ForEach-Object { Join-Path $payload $_ }
Compress-Archive -LiteralPath $portableFiles -DestinationPath $portable -CompressionLevel Optimal -Force

Write-Host "安装包：$(Join-Path $output "Jupang-$version-Windows-x64-Setup.exe")"
Write-Host "免安装压缩包：$portable"
