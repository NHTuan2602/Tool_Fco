# Tool_Fco

Bộ công cụ external cho FC Online (`fczf.exe` / `FIFAKC`).

## 1. `Pin2AutoApp` — Tự nhập mật khẩu cấp 2 (PIN2)
- App Windows .NET 8 WinForms (100% external, không inject DLL).
- Nhận diện bàn phím số 2×5 đảo ngẫu nhiên bằng DigitOCR (`16×16 + bias` → ma trận trọng số `10×257`) + ghép cặp 1-1 Hungarian cho 10 chữ số `0..9`.
- Hỗ trợ chụp `PrintWindow` / `Window BitBlt` / `Desktop BitBlt`, click `PostMessage (Nofocus)` hoặc `SendInput`, lưu PIN mã hóa Windows DPAPI, phím tắt `F8` / `F9` / `F10`.

Build single-file `.exe`:
```powershell
dotnet publish "Pin2AutoApp\FcoPin2Auto.csproj" -c Release -r win-x64 -o "Pin2AutoApp\publish"
```

## 2. `AutoUpgradeTool` — Auto Nâng Cấp & Mua Phôi (Python External)
- Giao diện Tkinter (`app.py`), gồm `config.py`, `engine.py`, `vision.py`, `win32_io.py`, `config.json`.
- Phím tắt `F8` (Auto Nâng Cấp), `F9` (Auto Mua Phôi), `F10` (Dừng).

Chạy:
```powershell
python AutoUpgradeTool\app.py
```
