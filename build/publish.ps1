<#
.SYNOPSIS
  Build bản phát hành TaskLocker.

.DESCRIPTION
  1. Chạy unit test (dừng nếu lỗi).
  2. Publish (win-x64):
       publish\app\                       — bản thư mục self-contained, dùng cho bộ cài (ít RAM nhất:
                                            DLL được map từ đĩa thay vì giải nén vào RAM)
       publish\portable\TaskLocker.exe    — một file duy nhất, chạy ngay không cần cài .NET
       publish\framework\TaskLocker.exe   — một file nhỏ gọn, cần .NET 10 Desktop Runtime
  3. Nếu có Inno Setup 6 (ISCC.exe) → tạo publish\TaskLocker-Setup-<version>.exe từ publish\app

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File build\publish.ps1
  powershell -ExecutionPolicy Bypass -File build\publish.ps1 -Version 1.1.0 -SkipTests
#>
param(
    [string]$Version = "1.0.0",
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$root = Resolve-Path "$PSScriptRoot\.."
$project = Join-Path $root "src\TaskLocker.App\TaskLocker.App.csproj"
$out = Join-Path $root "publish"

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    $env:PATH += ";C:\Program Files\dotnet"
}

if (-not $SkipTests) {
    Write-Host "==> Chạy unit test" -ForegroundColor Cyan
    dotnet test (Join-Path $root "TaskLocker.slnx") -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw "Unit test thất bại — dừng build." }
}

Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue

Write-Host "==> Publish bản thư mục cho bộ cài" -ForegroundColor Cyan
dotnet publish $project -c Release -r win-x64 --self-contained true --nologo `
    -p:Version=$Version -p:DebugType=none `
    -o (Join-Path $out "app")
if ($LASTEXITCODE -ne 0) { throw "Publish thư mục thất bại." }

Write-Host "==> Publish bản portable một file" -ForegroundColor Cyan
dotnet publish $project -c Release -r win-x64 --self-contained true --nologo `
    -p:Version=$Version -p:DebugType=none `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -o (Join-Path $out "portable")
if ($LASTEXITCODE -ne 0) { throw "Publish portable thất bại." }

Write-Host "==> Publish bản framework-dependent (cần .NET 10 Desktop Runtime)" -ForegroundColor Cyan
dotnet publish $project -c Release -r win-x64 --self-contained false --nologo `
    -p:Version=$Version -p:DebugType=none `
    -p:PublishSingleFile=true `
    -o (Join-Path $out "framework")
if ($LASTEXITCODE -ne 0) { throw "Publish framework-dependent thất bại." }

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if ($iscc) {
    Write-Host "==> Tạo bộ cài bằng Inno Setup" -ForegroundColor Cyan
    & $iscc "/DAppVersion=$Version" "/DSourceDir=$(Join-Path $out 'app')" /Q (Join-Path $root "installer\TaskLocker.iss")
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup thất bại." }
} else {
    Write-Warning "Không tìm thấy Inno Setup 6 — bỏ qua bước tạo bộ cài (winget install JRSoftware.InnoSetup)."
}

Write-Host ""
Write-Host "==> Kết quả:" -ForegroundColor Green
Get-ChildItem $out -Recurse -Filter TaskLocker*.exe | ForEach-Object {
    "{0,-60} {1,8:N1} MB" -f $_.FullName.Substring($root.Path.Length + 1), ($_.Length / 1MB)
}
