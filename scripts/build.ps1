# Build GumballZ iPhone FF (Windows x64): lõi mirror C++ + app WPF + bridge chạm Python.
# Chạy qua Build.cmd ở thư mục gốc để luôn có log và cửa sổ không tự đóng khi lỗi.
[CmdletBinding()]
param(
    [string]$Dotnet = 'dotnet',
    [string]$Python = 'python',
    [switch]$SkipBridge,
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
# GitHub Actions pwsh bat PSNativeCommandUseErrorActionPreference=true:
# lenh native (curl/tar/cmake/dotnet) thoat ma khac 0 se nem loi dung
# ngay, bo qua moi doan kiem $LASTEXITCODE va fallback ben duoi (nghi
# la nguyen nhan build #14/#15 fail o step Build). Script tu kiem ma
# thoat tung lenh nen tat co nay.
$PSNativeCommandUseErrorActionPreference = $false
$root = Split-Path -Parent $PSScriptRoot
if (!$OutputDirectory) {
    $OutputDirectory = Join-Path $root 'outputs/GumballZ-iPhone-FF-win-x64'
}
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)

Push-Location -LiteralPath $root
try {
    # Repo chi chua text: tai libusb/payload driver chinh thuc + kiem hash,
    # sinh .lib tu .def va icon truoc khi build (can mang lan dau).
    & (Join-Path $PSScriptRoot 'fetch-binaries.ps1') -Python $Python

    Write-Host '=== 1/4 Build lõi mirror C++ (iPhoneMirror.Core.dll) ==='
    cmake --preset windows-x64
    if ($LASTEXITCODE) { throw 'CMake configure thất bại.' }
    cmake --build --preset windows-x64-release --target iPhoneMirror.Core iPhoneMirror.UsbConfigurationSwitch
    if ($LASTEXITCODE) { throw 'Build lõi C++ thất bại.' }
    $nativeDirectory = Join-Path $root 'build/native/src/Core/Release'

    Write-Host '=== 2/4 Publish app WPF ==='
    & $Dotnet publish 'src/GumballZiPhoneFF/GumballZiPhoneFF.csproj' -c Release -r win-x64 --self-contained true -o $OutputDirectory
    if ($LASTEXITCODE) { throw 'dotnet publish thất bại.' }

    # Helper cai driver offline: app chi hien nut "Cai driver offline" khi
    # co file drivers/iPhoneMirror.Driver.exe canh exe chinh
    # (OfflineDriverInstall.ExecutablePath). Ban dong goi truoc thieu file
    # nay nen nut bi an va khong cai duoc bo loc USB.
    $driverDirectory = Join-Path $OutputDirectory 'drivers'
    & $Dotnet publish 'src/DriverInstaller/iPhoneMirror.DriverInstaller.csproj' -c Release -r win-x64 --self-contained true -o $driverDirectory
    if ($LASTEXITCODE) { throw 'dotnet publish DriverInstaller thất bại.' }
    if (!(Test-Path -LiteralPath (Join-Path $driverDirectory 'iPhoneMirror.Driver.exe') -PathType Leaf)) {
        throw 'Không thấy drivers/iPhoneMirror.Driver.exe sau khi publish.'
    }

    if (!$SkipBridge) {
        Write-Host '=== 3/4 Đóng gói bridge chạm Python (PyInstaller) ==='
        $venv = Join-Path $root 'build/bridge-venv'
        $venvPython = Join-Path $venv 'Scripts/python.exe'
        if (!(Test-Path -LiteralPath $venvPython -PathType Leaf)) {
            & $Python -m venv $venv
            if ($LASTEXITCODE) { throw 'Tạo venv cho bridge thất bại.' }
        }
        & $venvPython -m pip install --disable-pip-version-check --requirement 'bridge/requirements.txt'
        if ($LASTEXITCODE) { throw 'Cài dependency cho bridge thất bại.' }
        # PyInstaller cần 2 DLL USB nằm trong _internal; spec lấy từ bridge/native.
        $bridgeNative = Join-Path $root 'bridge/native'
        New-Item -ItemType Directory -Path $bridgeNative -Force | Out-Null
        Copy-Item -LiteralPath 'src/DriverInstaller/Assets/libusb-win32-1.2.6.0/amd64/libusb0.dll' -Destination $bridgeNative -Force
        Copy-Item -LiteralPath 'third_party/libusb/bin/x64/libusb-1.0.dll' -Destination $bridgeNative -Force
        Push-Location -LiteralPath (Join-Path $root 'bridge')
        try {
            & $venvPython -m PyInstaller --noconfirm --clean 'iUsbBridge.spec'
            if ($LASTEXITCODE) { throw 'PyInstaller đóng gói bridge thất bại.' }
        }
        finally {
            Pop-Location
        }
        $bridgeOut = Join-Path $OutputDirectory 'tools/iUsbBridge'
        New-Item -ItemType Directory -Path (Split-Path -Parent $bridgeOut) -Force | Out-Null
        if (Test-Path -LiteralPath $bridgeOut) { Remove-Item -LiteralPath $bridgeOut -Recurse -Force }
        Copy-Item -LiteralPath (Join-Path $root 'bridge/dist/iUsbBridge') -Destination $bridgeOut -Recurse -Force
        if (!(Test-Path -LiteralPath (Join-Path $bridgeOut 'iUsbBridge.exe') -PathType Leaf)) {
            throw 'Không thấy iUsbBridge.exe sau khi đóng gói.'
        }
    }
    else {
        Write-Host '=== 3/4 Bỏ qua bridge (-SkipBridge): app chỉ xem được hình, không gửi chạm ==='
    }

    Write-Host '=== 4/4 Gom file chạy kèm ==='
    Copy-Item -LiteralPath @(
        (Join-Path $nativeDirectory 'iPhoneMirror.Core.dll')
        (Join-Path $nativeDirectory 'iPhoneMirror.UsbConfigurationSwitch.exe')
        'third_party/libusb/bin/x64/libusb-1.0.dll'
        'src/DriverInstaller/Assets/libusb-win32-1.2.6.0/amd64/libusb0.dll'
        'LICENSE'
        'THIRD_PARTY_NOTICES.md'
        'README.md'
    ) -Destination $OutputDirectory -Force

    # Decoder AVC 4:4:4 tùy chọn của lõi gốc (LGPL), giữ nguyên như bản gốc.
    $decoderDirectory = Join-Path $OutputDirectory 'Wireless'
    $licenseDirectory = Join-Path $OutputDirectory 'licenses'
    New-Item -ItemType Directory -Path $decoderDirectory, $licenseDirectory -Force | Out-Null
    # Decoder AVC 4:4:4 la tuy chon (khong co DLL thi loi tu dung decoder
    # MediaFoundation); chi copy khi file ton tai de build khong fail.
    foreach ($decoderDll in @('avcodec-58.dll', 'avutil-56.dll')) {
        $decoderPath = Join-Path $root "third_party/airplay-server/bin/x64/$decoderDll"
        if (Test-Path -LiteralPath $decoderPath -PathType Leaf) {
            Copy-Item -LiteralPath $decoderPath -Destination $decoderDirectory -Force
        }
        else {
            Write-Host "Bo qua decoder tuy chon $decoderDll (khong co trong repo text-only)."
        }
    }
    Copy-Item -LiteralPath @(
        'third_party/airplay-server/LICENSE-FFMPEG-LGPL-2.1.txt'
        'third_party/airplay-server/NOTICE-FFMPEG-BUILD.txt'
        'third_party/airplay-server/SOURCE.md'
    ) -Destination $decoderDirectory -Force
    Copy-Item -LiteralPath 'third_party/libusb/COPYING' -Destination (Join-Path $licenseDirectory 'libusb-1.0.txt') -Force
    Copy-Item -LiteralPath 'third_party/libusb-win32/COPYING_LGPL.txt' -Destination (Join-Path $licenseDirectory 'libusb0.txt') -Force
    Copy-Item -LiteralPath 'bridge/LICENSE' -Destination (Join-Path $licenseDirectory 'iUsbBridge-recipe-LICENSE.txt') -Force

    # Bo nhan AirPlay UxPlay portable (fetch-binaries tai + kiem hash):
    # AirPlay la che do PHU: thieu/loi copy chi CANH BAO, build van xanh,
    # app bao thieu bo nhan khi user bam che do AirPlay.
    try {
    # app khoi chay airplay/uxplay-windows.exe o che do AirPlay (Wi-Fi).
    $uxplayExtract = Join-Path $root 'build/downloads/uxplay-windows-2.0.0.1736'
    $airplayDirectory = Join-Path $OutputDirectory 'airplay'
    $uxplayExe = $null
    if (Test-Path -LiteralPath $uxplayExtract) {
        $uxplayExe = Get-ChildItem -LiteralPath $uxplayExtract -Recurse -Filter 'uxplay-windows.exe' -File |
            Select-Object -First 1
    }
    if (!$uxplayExe) {
        $listing = if (Test-Path -LiteralPath $uxplayExtract) {
            (Get-ChildItem -LiteralPath $uxplayExtract -Recurse -File |
                Select-Object -First 40 -ExpandProperty FullName) -join "`n"
        } else { '(thu muc khong ton tai)' }
        throw "Thieu bo nhan AirPlay UxPlay trong $uxplayExtract. File thực tế:`n$listing"
    }
    $uxplaySource = $uxplayExe.DirectoryName
    Write-Host "  AirPlay UxPlay: copy tu $uxplaySource"
    if (Test-Path -LiteralPath $airplayDirectory) {
        Remove-Item -LiteralPath $airplayDirectory -Recurse -Force
    }
    Copy-Item -LiteralPath $uxplaySource -Destination $airplayDirectory -Recurse -Force
    foreach ($required in @('uxplay-windows.exe', 'mDNSResponder.exe', 'LICENSE.rtf')) {
        if (!(Test-Path -LiteralPath (Join-Path $airplayDirectory $required) -PathType Leaf)) {
            throw "Thieu $required cua UxPlay trong artifact."
        }
    }
    $airplayFiles = Get-ChildItem -LiteralPath $airplayDirectory -Recurse -File
    $airplayBytes = ($airplayFiles | Measure-Object Length -Sum).Sum
    Write-Host "  AirPlay UxPlay trong artifact: $($airplayFiles.Count) file, $airplayBytes byte"
    Copy-Item -LiteralPath (Join-Path $airplayDirectory 'LICENSE.rtf') `
        -Destination (Join-Path $licenseDirectory 'UxPlay-LICENSE.rtf') -Force
    }
    catch {
        Write-Host "  CANH BAO: khong dong goi duoc AirPlay UxPlay: $($_.Exception.Message)"
        Write-Host '  Build van tiep tuc (USB QuickTime la che do chinh).'
        if (Test-Path -LiteralPath $airplayDirectory) {
            Remove-Item -LiteralPath $airplayDirectory -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    Write-Host ''
    Write-Host "XONG. Chạy file này: $(Join-Path $OutputDirectory 'GumballZ-iPhone-FF.exe')"
}
finally {
    Pop-Location
}
