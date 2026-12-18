# GumballZ iPhone FF

Mirror iPhone lên PC và chơi **Free Fire bằng chuột + bàn phím** — game chạy
thật trên iPhone, **không giả lập**, không jailbreak. PC chỉ hiện hình và
biến chuột/phím thành chạm cảm ứng 5 điểm gửi vào iPhone qua cáp USB.
Hai chế độ chiếu: **AirPlay (Wi-Fi)** bằng UxPlay (mặc định) và
**USB QuickTime** qua cáp.

> **Cảnh báo rủi ro:** chơi bằng chuột/phím là lợi thế so với người chơi cảm
> ứng. Garena có thể coi đây là vi phạm điều khoản và **khóa tài khoản**.
> Bạn tự chịu rủi ro khi dùng. App không có tính năng né phát hiện.

## Nguồn gốc & giấy phép

Bản gọn này dựng trên lõi của [Hoaibaolms/PCMxIOSerror](https://github.com/Hoaibaolms/PCMxIOSerror)
(mirror USB QuickTime + bridge chạm CoreDevice HID), bản thân bridge dựa trên
[pymobiledevice3](https://github.com/doronz88/pymobiledevice3).
Toàn bộ phát hành theo **GPL-3.0** (xem `LICENSE`, `THIRD_PARTY_NOTICES.md`):
mã nguồn mở, không khóa key. Công thức đóng gói bridge trong `bridge/` lấy từ
iUsbBridge của RayrenSX, giữ nguyên giấy phép riêng của nó (`bridge/LICENSE`,
phi thương mại) — đọc kỹ trước khi dùng vào mục đích thương mại.

Chế độ AirPlay dùng [UxPlay](https://github.com/FDH2/UxPlay) (GPLv3) qua bản
đóng gói Windows [leapbtw/uxplay-windows](https://github.com/leapbtw/uxplay-windows)
(GPLv3, kèm GStreamer LGPL và mDNSResponder BSD/Apache — xem
`airplay/LICENSE.rtf` trong bản đóng gói). Lúc build,
`scripts/fetch-binaries.ps1` tải bản portable chính thức, ghim phiên bản +
kiểm SHA-256; repo không commit binary của UxPlay.

Đã cắt khỏi repo gốc: app WirelessHost, VirtualCamera, automation và phần
`antiCheat`/random offset. Giữ nguyên lõi C++ `src/Core` (mirror USB),
trình quản lý driver USB và bridge chạm Python.

## Điều kiện dùng

- Windows 10/11 x64, cáp USB nối iPhone với PC (chạm luôn qua cáp).
- Chế độ AirPlay: iPhone và PC **cùng mạng Wi-Fi**; Windows hỏi quyền
  Firewall thì chọn **Allow/Cho phép**; lần đầu bộ nhận có thể xin quyền
  quản trị để cài dịch vụ Bonjour/mDNS. Độ trễ AirPlay cao hơn USB và
  phụ thuộc Wi-Fi — chơi gần router, ưu tiên băng tần 5 GHz.
- Chế độ USB QuickTime: cần driver USB đúng (nút bánh răng trong app).
- iPhone: **mở khóa**, bấm **Trust (Tin cậy)** máy tính này, bật
  **Developer Mode** (Cài đặt > Quyền riêng tư & Bảo mật > Developer Mode,
  bật xong khởi động lại máy).
- Lần đầu kết nối chạm, bridge phải chuẩn bị **DDI cá nhân hóa** cho máy —
  cần mạng, có thể mất vài phút. Các lần sau nhanh hơn.
- Nếu Windows chưa nhận iPhone: cài Apple Devices/iTunes (Apple Mobile
  Device Service), rồi bấm nút bánh răng trong app để kiểm tra driver USB.
- Chế độ USB QuickTime (mặc định): khi bắt đầu chiếu app có thể hiện hộp
  thoại quyền quản trị (UAC) một lần để Windows dựng lại nút giao diện USB
  cho cấu hình QuickTime — bấm **Yes**. Nếu vẫn không lên hình, cài
  **iTunes bản classic** từ Apple (kèm Apple Mobile Device Support, dịch vụ
  tự chọn cấu hình QuickTime như thiết kế gốc; bản Apple Devices trên
  Microsoft Store không có dịch vụ này):
  https://support.apple.com/en-vn/106372 — cài xong khởi động lại Windows,
  cắm cáp, mở khóa iPhone rồi chiếu lại. App không tự cài phần mềm này.

## Cách chơi

1. Cắm cáp USB (cho chạm), mở app, chọn **Chế độ chiếu** và iPhone, bấm
   **Bắt đầu chiếu**.
   - **AirPlay (Wi-Fi):** trên iPhone mở Trung tâm điều khiển →
     **Phản chiếu màn hình** → chọn **"GumballZ iPhone FF"**. Hình hiện ở
     cửa sổ riêng của bộ nhận AirPlay; F8/keymap vẫn chạy khi cửa sổ đó
     đang focus hoặc toàn màn hình.
   - **USB QuickTime:** hình hiện ngay trong app.
   App tự kết nối chạm (hoặc bấm **Kết nối chạm** nếu cần nối lại). Chờ
   dòng trạng thái báo "Chạm đã sẵn sàng".
2. Mở Free Fire trên iPhone, vào trận, để máy nằm ngang.
3. Bấm **Hiệu chỉnh nút**, kéo các vòng tròn khớp đúng vị trí nút trên HUD
   của bạn (vị trí tự lưu). Nếu chạm bị xoay 90° so với hình, đổi
   **Hướng xoay** ở thanh trên.
4. Bấm **F8** (hoặc nút "Khóa chuột + keymap") để khóa chuột vào game.
   **Esc** hoặc F8 để nhả chuột.

| Thao tác | Chức năng |
|---|---|
| W A S D | Joystick di chuyển |
| Shift (giữ) | Đẩy joystick xa hơn — chạy nhanh |
| Di chuột | Vuốt camera/ngắm |
| Click trái (giữ) | Bắn |
| Click phải (giữ) | Ngắm scope |
| Space | Nhảy |
| C / Z | Ngồi / nằm |
| R | Nạp đạn |
| F | Nhặt / tương tác |
| 1 / 2 | Đổi súng |
| G | Lựu đạn |
| F8 / Esc | Bật-tắt khóa chuột + keymap |

Độ nhạy chuột chỉnh bằng thanh trượt. Profile của bạn lưu ở
`%AppData%\GumballZ-iPhone-FF\profile.json`; profile mặc định ở
`profiles/ff-default.json` (tọa độ chuẩn hóa 0–1 theo khung ngang).

Giới hạn 5 điểm chạm cùng lúc được quản slot cố định: joystick 1, camera 1,
bắn 1, còn 2 slot cho scope/nút bấm. Mất focus hoặc tắt keymap là app nhả
hết chạm để nhân vật không bị kẹt.

## Build từ mã nguồn

Cần: Visual Studio 2022 (workload C++ desktop), .NET SDK 10, Python 3.13,
CMake ≥ 3.25, 7-Zip (để giải nén gói libusb; runner GitHub Actions đã có sẵn)
và **mạng ở lần build đầu**.

Repo chỉ chứa text, không commit DLL/EXE/SYS. `scripts/build.ps1` tự gọi
`scripts/fetch-binaries.ps1` đầu tiên để tải từ nguồn chính thức và kiểm
SHA-256 trước khi dùng (sai hash là dừng, không dùng file đó):

- **libusb 1.0.29** (bản VS2022 x64) từ release chính thức
  [libusb/libusb](https://github.com/libusb/libusb/releases/tag/v1.0.29).
- **Payload driver libusb-win32 1.2.6.0** từ gói binary chính thức trên
  SourceForge của dự án; hash từng file khớp `DriverConstants` trong app.
- `libusb0-dynamic.lib` sinh từ `libusb0.def` bằng `lib.exe` của MSVC,
  icon app sinh bằng `scripts/make-icon.py`. File tải về cache ở
  `build/downloads/` cho các lần build sau.

- Chạy `Build.cmd` ở thư mục gốc (luôn ghi `build-log.txt` và dừng chờ đọc),
  hoặc `scripts/build.ps1`. Kết quả ở `outputs/GumballZ-iPhone-FF-win-x64/`.
- Hoặc đẩy lên GitHub: workflow `.github/workflows/build.yml` build trên
  `windows-2022` và upload artifact `GumballZ-iPhone-FF-win-x64`.

## Ủng hộ tác giả

App có mục **♥ Ủng hộ tác giả**. Liên hệ/ủng hộ: Zalo
[zalo.me/0388205003](https://zalo.me/0388205003) ·
[zypage.com/gumballz](https://zypage.com/gumballz).
