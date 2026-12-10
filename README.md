# Tool_Fco

App All-in-One external cho FC Online (`fczf.exe` / `FIFAKC`), hoạt động **100% Nofocus** (ấn chuột & phím trực tiếp trong cửa sổ game qua `PostMessageW`, không chiếm chuột/bàn phím) và không mở handle `OpenProcess` vào tiến trình game.

## `FcoTool/` — App hợp nhất (.NET 8 WinForms, 1 file `DisplayHelper.exe`)
Gồm 4 tab trong 1 ứng dụng duy nhất:
1. **Tự nhập PIN2 (`F6` bật/tắt tự động, `F7` nhập ngay)** — DigitOCR `10×257` từ `FFZik.dll` + ghép cặp 1-1 Hungarian cho bàn phím 2×5 đảo số, chụp `PrintWindow` / `BitBlt` / `Desktop`, click `PostMessage (Nofocus)`, lưu PIN mã hóa Windows DPAPI, xem trước OCR trực tiếp.
2. **Auto Nâng Cấp (`F8`)** — nhận diện mức thẻ `+1..+12` (NCC template matching), bảo vệ BP fail-safe (`check.bmp` + RGB), tự chuyển mua phôi khi hết, rule từng mức `+1 → +9`, tự lưu ảnh đạt mục tiêu.
3. **Auto Mua Phôi (`F9`)** — lọc OVR/giá trần, đọc giá dòng 1 & kiểm tra kho đầy qua `tesseract55.dll`, tự đặt mua theo số lượng.
4. **Tọa Độ & Test** — bật/tắt `Nofocus` (mặc định bật), bật/tắt `Jitter nhịp người` (±3px / ±25% + nghỉ ngắn ngẫu nhiên, mặc định bật), Pick tọa độ + RGB (3s), Test Chụp / Test Mức Thẻ / Test OCR Giá, chỉnh JSON trực tiếp.

- Dừng khẩn cấp tất cả: **`F10`**.
- Tiêu đề cửa sổ trung tính random mỗi lần mở; tên file xuất `DisplayHelper.exe`.

### Build single-file `.exe`:
```powershell
dotnet publish "FcoTool\FcoTool.csproj" -c Release -r win-x64 -o "FcoTool\publish"
```
Chạy self-test nội bộ:
```powershell
.\FcoTool\publish\DisplayHelper.exe --selftest
```

---

## `AutoUpgradeTool/` — Bản nguồn Python gốc (`app.py`)
```powershell
python AutoUpgradeTool\app.py
```
