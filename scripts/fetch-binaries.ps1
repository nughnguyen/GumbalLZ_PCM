# Tai cac binary ben thu ba tu nguon chinh thuc, ghim phien ban + kiem SHA-256.
# Repo chi chua text (khong commit DLL/EXE/SYS/LIB/ICO); build.ps1 goi script
# nay dau tien. Can mang o lan build dau, cac lan sau dung cache build/downloads
# (van kiem hash moi lan, sai hash la dung ngay).
# Viet khong dau de Windows PowerShell 5.1 doc khong loi ma hoa.
[CmdletBinding()]
param(
    [string]$Python = 'python'
)

$ErrorActionPreference = 'Stop'
# GitHub Actions pwsh bat PSNativeCommandUseErrorActionPreference=true:
# lenh native (curl/tar/cmake/dotnet) thoat ma khac 0 se nem loi dung
# ngay, bo qua moi doan kiem $LASTEXITCODE va fallback ben duoi (nghi
# la nguyen nhan build #14/#15 fail o step Build). Script tu kiem ma
# thoat tung lenh nen tat co nay.
$PSNativeCommandUseErrorActionPreference = $false
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$root = Split-Path -Parent $PSScriptRoot
$cacheDir = Join-Path $root 'build/downloads'
New-Item -ItemType Directory -Path $cacheDir -Force | Out-Null

function Get-PinnedFile([string]$Url, [string]$FileName, [string]$Sha256,
        [switch]$PayloadVerifiedDownstream) {
    # PayloadVerifiedDownstream: archive chi la vo boc, tung file payload ben
    # trong se duoc kiem hash rieng o duoi (chat hon hash archive). Dung cho
    # SourceForge vi cac mirror co the dong goi lai zip (hash archive khac
    # nhau du noi dung giong het, da gap tren GitHub Actions 17/12/2026:
    # mong doi AC19715E..., runner nhan B6582BF0...). Hash archive khong
    # khop thi canh bao roi van giai nen; payload sai hash la dung ngay.
    $dest = Join-Path $cacheDir $FileName
    if (Test-Path -LiteralPath $dest -PathType Leaf) {
        $actual = (Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash
        if ($actual -eq $Sha256) {
            Write-Host "  Cache OK: $FileName"
            return $dest
        }
        if ($PayloadVerifiedDownstream) {
            Write-Host "  Cache hash archive khac ban ghim (mirror dong goi lai?), van dung va kiem hash tung payload: $FileName"
            return $dest
        }
        Write-Host "  Cache sai hash, tai lai: $FileName"
        Remove-Item -LiteralPath $dest -Force
    }
    Write-Host "  Tai $Url"
    # SourceForge tra trang HTML trung gian (khong phai zip) cho User-Agent
    # cua PowerShell/trinh duyet, hash moi lan mot khac va giai nen that bai
    # (da gap tren GitHub Actions 17/12/2026). UA dang curl thi nhan dung
    # file that, hash khop ban ghim. Uu tien curl.exe co san tren Windows
    # 10/11 va runner Actions, du phong Invoke-WebRequest voi UA curl.
    $curlExe = Get-Command 'curl.exe' -ErrorAction SilentlyContinue
    # Tai file lon (UxPlay 113 MB) tren runner hay dut giua chung: curl
    # retry moi loi + gioi han toc do toi thieu de phat hien ket, that bai
    # thi thu lai bang Invoke-WebRequest truoc khi bo cuoc. Log kich thuoc
    # file tai ve de nhin log Actions biet dut o dau.
    $downloadErrors = @()
    $downloaded = $false
    if ($curlExe) {
        & $curlExe.Source -L --fail --retry 5 --retry-all-errors `
            --retry-delay 5 --connect-timeout 30 `
            --speed-limit 10240 --speed-time 60 `
            -A 'curl/8.5.0' -o $dest $Url
        if (!$LASTEXITCODE -and (Test-Path -LiteralPath $dest -PathType Leaf)) {
            $downloaded = $true
        }
        else {
            $downloadErrors += "curl.exe thoat ma $LASTEXITCODE"
            Write-Host "  curl tai $FileName that bai (ma $LASTEXITCODE), thu Invoke-WebRequest."
            Remove-Item -LiteralPath $dest -Force -ErrorAction SilentlyContinue
        }
    }
    if (!$downloaded) {
        try {
            Invoke-WebRequest -Uri $Url -OutFile $dest -UseBasicParsing `
                -UserAgent 'curl/8.5.0' -TimeoutSec 600
            $downloaded = $true
        }
        catch {
            $downloadErrors += "Invoke-WebRequest: $($_.Exception.Message)"
        }
    }
    if (!$downloaded) {
        throw "Khong tai duoc $Url ($($downloadErrors -join ' | ')). Kiem tra mang roi build lai."
    }
    Write-Host "  Da tai $FileName`: $((Get-Item -LiteralPath $dest).Length) byte"
    $actual = (Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash
    if ($actual -ne $Sha256) {
        if ($PayloadVerifiedDownstream) {
            Write-Host "  CANH BAO: hash archive $FileName khong khop ban ghim (mong doi $Sha256, thuc te $actual). Mirror SourceForge co the dong goi lai zip; tiep tuc giai nen va kiem hash tung file payload."
            return $dest
        }
        Remove-Item -LiteralPath $dest -Force
        throw "SHA-256 khong khop cho $FileName. Mong doi $Sha256, thuc te $actual. Da xoa file tai ve, khong dung."
    }
    Write-Host "  SHA-256 OK: $FileName"
    return $dest
}

function Expand-7zArchive([string]$Archive, [string]$Destination) {
    if (Test-Path -LiteralPath $Destination) {
        Remove-Item -LiteralPath $Destination -Recurse -Force
    }
    New-Item -ItemType Directory -Path $Destination -Force | Out-Null
    $sevenZip = $null
    foreach ($candidate in @('7z', '7zz',
            (Join-Path $env:ProgramFiles '7-Zip\7z.exe'),
            (Join-Path ${env:ProgramFiles(x86)} '7-Zip\7z.exe'))) {
        if (!$candidate) { continue }
        $found = Get-Command $candidate -ErrorAction SilentlyContinue
        if ($found) { $sevenZip = $found.Source; break }
        if (Test-Path -LiteralPath $candidate -PathType Leaf) { $sevenZip = $candidate; break }
    }
    if ($sevenZip) {
        & $sevenZip x $Archive "-o$Destination" -y | Out-Null
        if ($LASTEXITCODE) { throw "7-Zip giai nen that bai: $Archive" }
        return
    }
    # Du phong: tar.exe co san tren Windows 10/11 (libarchive doc duoc 7z o
    # phan lon ban). Neu khong duoc thi bao ro can cai 7-Zip.
    $tar = Get-Command 'tar.exe' -ErrorAction SilentlyContinue
    if ($tar) {
        & $tar.Source -xf $Archive -C $Destination
        if (!$LASTEXITCODE) { return }
    }
    throw 'Khong giai nen duoc file .7z. Hay cai 7-Zip (https://www.7-zip.org/) roi build lai. Tren GitHub Actions windows-2022 da co san 7-Zip.'
}

function Copy-Required([string]$Source, [string]$Destination) {
    if (!(Test-Path -LiteralPath $Source -PathType Leaf)) {
        throw "Thieu file sau khi giai nen: $Source"
    }
    New-Item -ItemType Directory -Path (Split-Path -Parent $Destination) -Force | Out-Null
    Copy-Item -LiteralPath $Source -Destination $Destination -Force
}

Push-Location -LiteralPath $root
try {
    Write-Host '=== 0/4 Tai binary ben thu ba (libusb chinh thuc, kiem SHA-256) ==='

    # --- libusb 1.0.29 (khop LIBUSB_API_VERSION 0x0100010B trong header) ---
    # Nguon: release chinh thuc libusb/libusb tren GitHub. Ban Windows chi co
    # dang .7z, lay ban VS2022/MS64.
    $libusbArchive = Get-PinnedFile `
        'https://github.com/libusb/libusb/releases/download/v1.0.29/libusb-1.0.29.7z' `
        'libusb-1.0.29.7z' `
        '964A38152CA9A104CD00EC8D2F0617B89CD814F9B635E29763C68563D951521D'
    $libusbExtract = Join-Path $cacheDir 'libusb-1.0.29'
    Expand-7zArchive $libusbArchive $libusbExtract
    Copy-Required (Join-Path $libusbExtract 'VS2022/MS64/dll/libusb-1.0.dll') `
        (Join-Path $root 'third_party/libusb/bin/x64/libusb-1.0.dll')
    Copy-Required (Join-Path $libusbExtract 'VS2022/MS64/dll/libusb-1.0.lib') `
        (Join-Path $root 'third_party/libusb/lib/x64/libusb-1.0.lib')
    Write-Host '  libusb-1.0.dll/.lib (1.0.29, VS2022 x64) OK'

    # --- libusb-win32 1.2.6.0: payload driver cho DriverInstaller ---
    # Nguon: goi binary chinh thuc cua du an tren SourceForge. Hash tung file
    # payload duoi day trung voi DriverConstants trong DriverInstaller.
    $win32Archive = Get-PinnedFile `
        'https://downloads.sourceforge.net/project/libusb-win32/libusb-win32-releases/1.2.6.0/libusb-win32-bin-1.2.6.0.zip' `
        'libusb-win32-bin-1.2.6.0.zip' `
        'AC19715E6ACE496D1A41DF3714038AB0AD9B8059834ED65C55FF4E0B9BA0D2E9' `
        -PayloadVerifiedDownstream
    $win32Extract = Join-Path $cacheDir 'libusb-win32-bin-1.2.6.0-extract'
    if (Test-Path -LiteralPath $win32Extract) {
        Remove-Item -LiteralPath $win32Extract -Recurse -Force
    }
    try {
        Expand-Archive -LiteralPath $win32Archive -DestinationPath $win32Extract -Force
    }
    catch {
        Remove-Item -LiteralPath $win32Archive -Force -ErrorAction SilentlyContinue
        throw "Giai nen libusb-win32-bin-1.2.6.0.zip that bai: $($_ | Out-String). Da xoa cache, build lai de tai tu mirror khac."
    }
    $win32Bin = Join-Path $win32Extract 'libusb-win32-bin-1.2.6.0/bin'
    $payloadDir = Join-Path $root 'src/DriverInstaller/Assets/libusb-win32-1.2.6.0'
    $payloadFiles = @(
        @('amd64/install-filter.exe', 'DF2ABF387893332F28C4DF68B10A6B176DC9706142055DCCCCF447F5A9CEDE2D'),
        @('amd64/libusb0.sys',       '8058F2AFE6EF96A7D2DED432997FD8655970C9EA75A938EE4557D6A2CB4CC989'),
        @('amd64/libusb0.dll',       '4F18B5D2C28AA66B648C8683C6D09B52B92CBBEE85984BBEFAD5F38A64BC2A14'),
        @('x86/libusb0_x86.dll',     '00CACA07869B19D10B370552AC7CC2F6F2EE246FC15DB11650F6CD3F4EF9B666')
    )
    foreach ($item in $payloadFiles) {
        $relative = $item[0]
        $source = Join-Path $win32Bin $relative
        Copy-Required $source (Join-Path $payloadDir $relative)
        $actual = (Get-FileHash -LiteralPath (Join-Path $payloadDir $relative) -Algorithm SHA256).Hash
        if ($actual -ne $item[1]) {
            throw "Hash payload driver khong khop: $relative. Mong doi $($item[1]), thuc te $actual."
        }
    }
    Write-Host '  Payload driver libusb-win32 1.2.6.0 (4 file, hash khop DriverConstants) OK'

    # --- libusb0-dynamic.lib: sinh tu libusb0.def bang lib.exe cua MSVC ---
    $libExe = $null
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path -LiteralPath $vswhere -PathType Leaf) {
        $vsPath = & $vswhere -latest -products * `
            -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 `
            -property installationPath
        if ($vsPath) {
            $found = Get-ChildItem -Path (Join-Path $vsPath 'VC/Tools/MSVC') -Directory `
                -ErrorAction SilentlyContinue |
                Sort-Object Name -Descending |
                ForEach-Object { Join-Path $_.FullName 'bin/Hostx64/x64/lib.exe' } |
                Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } |
                Select-Object -First 1
            if ($found) { $libExe = $found }
        }
    }
    if (!$libExe) {
        $onPath = Get-Command 'lib.exe' -ErrorAction SilentlyContinue
        if ($onPath) { $libExe = $onPath.Source }
    }
    if (!$libExe) {
        throw 'Khong tim thay lib.exe cua MSVC (can Visual Studio 2022 co workload C++). Cai xong build lai.'
    }
    $defFile = Join-Path $root 'third_party/libusb-win32/libusb0.def'
    $dynamicLib = Join-Path $root 'third_party/libusb-win32/lib/x64/libusb0-dynamic.lib'
    New-Item -ItemType Directory -Path (Split-Path -Parent $dynamicLib) -Force | Out-Null
    & $libExe "/def:$defFile" /machine:x64 "/out:$dynamicLib" | Out-Null
    if ($LASTEXITCODE -or !(Test-Path -LiteralPath $dynamicLib -PathType Leaf)) {
        throw "Sinh libusb0-dynamic.lib tu libusb0.def that bai (lib.exe: $libExe)."
    }
    Write-Host '  libusb0-dynamic.lib sinh tu libusb0.def OK'

    # --- UxPlay (AirPlay) portable x64: leapbtw/uxplay-windows ---
    # AirPlay la che do PHU (USB QuickTime la chinh): moi loi tai/giai
    # nen/kiem hash UxPlay chi CANH BAO, khong bao gio lam gay build.
    # App tu bao thieu bo nhan khi user bam che do AirPlay ma khong co
    # airplay/uxplay-windows.exe (AirPlayReceiver.Start).
    # Thu toi da 2 luot (luot 2 xoa cache tai lai tu dau) vi artifact
    # build #17/#18 thieu AirPlay do loi tai bi nuot canh bao.
    $uxplayDone = $false
    foreach ($uxplayAttempt in 1..2) {
    if ($uxplayDone) { break }
    try {
    # Ban beta3 moi nhat chi co asset arm64; ban on dinh 2.0.0.1736 co
    # portable zip x64 (uxplay-windows.exe Qt6 + GStreamer + mDNSResponder,
    # GPLv3, LICENSE.rtf trong zip). Ghim phien ban + SHA-256, giai nen
    # vao build/downloads/uxplay-windows-2.0.0.1736, build.ps1 copy sang
    # thu muc airplay/ trong artifact. Repo khong commit binary.
    $uxplayArchive = Get-PinnedFile `
        'https://github.com/leapbtw/uxplay-windows/releases/download/2.0.0.1736/uxplay-windows.zip' `
        'uxplay-windows-2.0.0.1736.zip' `
        '9D3A51C15FC9DB857351195E7EB7BBB21700D9AE25D936A54BFC8536B62CCA18'
    $uxplayExtract = Join-Path $cacheDir 'uxplay-windows-2.0.0.1736'
    $uxplaySize = (Get-Item -LiteralPath $uxplayArchive).Length
    Write-Host "  UxPlay zip: $uxplaySize byte, dang giai nen vao $uxplayExtract"
    # Giai nen zip 109 MB/170 file: thu lan luot 7z -> Expand-Archive ->
    # tar.exe, kiem uxplay-windows.exe sau moi cach, don sach thu muc dich
    # giua cac lan thu. Luu y bug cu: Get-Item tra FileInfo khong co thuoc
    # tinh .Source nen "& $sevenZip.Source" nem loi dung build; o day luu
    # duong dan dang chuoi. Moi cach deu ghi log ma thoat de lan sau nhin
    # log Actions la biet gay o dau.
    $sevenZipPath = $null
    $sevenZipCmd = Get-Command '7z' -ErrorAction SilentlyContinue
    if ($sevenZipCmd) { $sevenZipPath = $sevenZipCmd.Source }
    if (!$sevenZipPath) {
        $programFileDirs = @($env:ProgramFiles, ${env:ProgramFiles(x86)}) |
            Where-Object { $_ }
        foreach ($candidate in @($programFileDirs |
                ForEach-Object { Join-Path $_ '7-Zip\7z.exe' })) {
            if ($candidate -and (Test-Path -LiteralPath $candidate -PathType Leaf)) {
                $sevenZipPath = $candidate; break
            }
        }
    }
    $tarCmd = Get-Command 'tar.exe' -ErrorAction SilentlyContinue
    $extractAttempts = @()
    if ($sevenZipPath) { $extractAttempts += '7z' }
    $extractAttempts += 'Expand-Archive'
    if ($tarCmd) { $extractAttempts += 'tar' }
    $extracted = $false
    $attemptErrors = @()
    foreach ($attempt in $extractAttempts) {
        if (Test-Path -LiteralPath $uxplayExtract) {
            Remove-Item -LiteralPath $uxplayExtract -Recurse -Force
        }
        New-Item -ItemType Directory -Path $uxplayExtract -Force | Out-Null
        try {
            if ($attempt -eq '7z') {
                & $sevenZipPath x $uxplayArchive "-o$uxplayExtract" -y | Out-Null
                if ($LASTEXITCODE) { throw "7z thoat ma $LASTEXITCODE" }
            }
            elseif ($attempt -eq 'tar') {
                & $tarCmd.Source -xf $uxplayArchive -C $uxplayExtract
                if ($LASTEXITCODE) { throw "tar.exe thoat ma $LASTEXITCODE" }
            }
            else {
                Expand-Archive -LiteralPath $uxplayArchive `
                    -DestinationPath $uxplayExtract -Force
            }
        }
        catch {
            $attemptErrors += "$attempt`: $($_.Exception.Message)"
            Write-Host "  Giai nen UxPlay bang $attempt that bai: $($_.Exception.Message)"
            continue
        }
        $probe = Get-ChildItem -LiteralPath $uxplayExtract -Recurse `
            -Filter 'uxplay-windows.exe' -File -ErrorAction SilentlyContinue |
            Select-Object -First 1
        if ($probe) {
            Write-Host "  Giai nen UxPlay bang $attempt OK"
            $extracted = $true
            break
        }
        $attemptErrors += "$attempt`: giai nen xong nhung thieu uxplay-windows.exe"
        Write-Host "  Giai nen UxPlay bang $attempt xong nhung thieu exe, thu cach khac."
    }
    if (!$extracted) {
        Remove-Item -LiteralPath $uxplayArchive -Force -ErrorAction SilentlyContinue
        throw ("Giai nen uxplay-windows-2.0.0.1736.zip that bai moi cach: " +
            ($attemptErrors -join ' | ') + ". Da xoa cache, build lai de tai lai.")
    }
    # Cau truc zip da kiem chung: phang, exe o goc. Van do de quy de neu
    # ban sau boc them thu muc con thi build khong gay; in danh sach file
    # thuc te khi thieu de lan sau nhin log la biet.
    $uxplayExe = Get-ChildItem -LiteralPath $uxplayExtract -Recurse -Filter 'uxplay-windows.exe' -File |
        Select-Object -First 1
    if (!$uxplayExe) {
        $listing = (Get-ChildItem -LiteralPath $uxplayExtract -Recurse -File |
            Select-Object -First 40 -ExpandProperty FullName) -join "`n"
        throw "Thieu uxplay-windows.exe trong goi portable. File thuc te:`n$listing"
    }
    $uxplayRoot = $uxplayExe.DirectoryName
    foreach ($required in @('mDNSResponder.exe', 'LICENSE.rtf')) {
        if (!(Test-Path -LiteralPath (Join-Path $uxplayRoot $required) -PathType Leaf)) {
            throw "Thieu $required canh uxplay-windows.exe tai $uxplayRoot."
        }
    }
    if ($uxplayRoot -ne $uxplayExtract) {
        Write-Host "  UxPlay nam trong thu muc con: $uxplayRoot (build.ps1 se do de quy)"
    }
    # compile_commands.json la file build thua, khong can trong artifact.
    Remove-Item -LiteralPath (Join-Path $uxplayExtract 'compile_commands.json') `
        -Force -ErrorAction SilentlyContinue
    Write-Host '  UxPlay portable 2.0.0.1736 (uxplay-windows, GPLv3) OK'
    $uxplayDone = $true
    }
    catch {
        Write-Host "  CANH BAO: luot $uxplayAttempt chuan bi AirPlay UxPlay that bai: $($_.Exception.Message)"
        Remove-Item -LiteralPath (Join-Path $cacheDir 'uxplay-windows-2.0.0.1736.zip') `
            -Force -ErrorAction SilentlyContinue
        if ($uxplayAttempt -eq 2) {
            Write-Host '  Build van tiep tuc (USB QuickTime la che do chinh); che do AirPlay se bao thieu bo nhan.'
        }
    }
    }

    # --- Icon GumballZ: sinh bang Python thuan, khong commit file .ico ---
    $iconPath = Join-Path $root 'src/GumballZiPhoneFF/Assets/GumballZ.ico'
    $pythonCmd = Get-Command $Python -ErrorAction SilentlyContinue
    if ($pythonCmd) {
        & $pythonCmd.Source (Join-Path $root 'scripts/make-icon.py') $iconPath
        if ($LASTEXITCODE) { throw 'Sinh icon bang scripts/make-icon.py that bai.' }
    }
    else {
        Write-Host "  CANH BAO: khong thay Python ('$Python'), bo qua sinh icon. App van build duoc nhung khong co icon rieng."
    }
}
finally {
    Pop-Location
}
