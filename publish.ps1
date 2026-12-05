# 打包脚本：在 src 目录下生成可分发产物
#
#   .\publish.ps1            自包含单文件（约 108 MB，用户免装 .NET 运行时）
#   .\publish.ps1 -Framework 框架依赖（约 112 KB，用户需装 .NET 9 桌面运行时）
#
param(
    [switch]$Framework,
    [string]$OutDir = "publish"
)

$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $here "src"
$out = Join-Path $here $OutDir

if (Test-Path $out) { Remove-Item $out -Recurse -Force }

if ($Framework) {
    Write-Host "== 框架依赖发布 ==" -ForegroundColor Cyan
    dotnet publish $src -c Release -o $out
    Write-Host ""
    Write-Host "提示：用户机器需要安装 .NET 9 桌面运行时才能运行。" -ForegroundColor Yellow
    Write-Host "      https://dotnet.microsoft.com/download/dotnet/9.0/runtime"
}
else {
    Write-Host "== 自包含单文件发布 ==" -ForegroundColor Cyan
    dotnet publish $src -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=None -p:DebugSymbols=false `
        -o $out
}

Write-Host ""
Get-ChildItem $out | ForEach-Object { Write-Host ("  {0,12:N0}  {1}" -f $_.Length, $_.Name) }
Write-Host ""
Write-Host "产物目录: $out"
