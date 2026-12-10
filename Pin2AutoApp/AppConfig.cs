using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace FcoPin2Auto;

internal enum ClickMode
{
    PostMessageNofocus = 0,
    SendInputMouse = 1
}

internal enum CaptureMode
{
    Auto = 0,
    PrintWindow = 1,
    WindowBitBlt = 2,
    DesktopBitBlt = 3
}

internal sealed class AppConfig
{
    public bool RememberPin { get; set; } = true;
    public string ProtectedPinBase64 { get; set; } = string.Empty;
    public ClickMode ClickMode { get; set; } = ClickMode.PostMessageNofocus;
    public CaptureMode CaptureMode { get; set; } = CaptureMode.Auto;
    public bool UseDetectedBoxCenter { get; set; } = true;
    public int PollIntervalMs { get; set; } = 250;
    public int ClickHoldMs { get; set; } = 40;
    public int DigitDelayMs { get; set; } = 160;
    public int CooldownMs { get; set; } = 4000;
    public int MaxConsecutiveAttempts { get; set; } = 1;
    public int RoiOffsetX { get; set; } = 0;
    public int RoiOffsetY { get; set; } = 0;

    private static string ConfigPath =>
        Path.Combine(AppContext.BaseDirectory, "pin2_config.json");

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                string json = File.ReadAllText(ConfigPath, Encoding.UTF8);
                var cfg = JsonSerializer.Deserialize<AppConfig>(json);
                if (cfg != null) return cfg;
            }
        }
        catch { }
        return new AppConfig();
    }

    public void Save()
    {
        try
        {
            var opts = new JsonSerializerOptions { WriteIndented = true };
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(this, opts), Encoding.UTF8);
        }
        catch { }
    }

    public string GetSavedPin()
    {
        if (!RememberPin || string.IsNullOrWhiteSpace(ProtectedPinBase64))
            return string.Empty;

        try
        {
            byte[] enc = Convert.FromBase64String(ProtectedPinBase64);
            byte[]? dec = UnprotectBytes(enc);
            return dec != null ? Encoding.UTF8.GetString(dec) : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    public void SetSavedPin(string pin)
    {
        if (!RememberPin || string.IsNullOrEmpty(pin))
        {
            ProtectedPinBase64 = string.Empty;
            return;
        }

        byte[] raw = Encoding.UTF8.GetBytes(pin);
        byte[]? enc = ProtectBytes(raw);
        Array.Clear(raw, 0, raw.Length);
        ProtectedPinBase64 = enc != null ? Convert.ToBase64String(enc) : string.Empty;
    }

    private static byte[]? ProtectBytes(byte[] plain)
    {
        IntPtr inPtr = Marshal.AllocHGlobal(plain.Length);
        try
        {
            Marshal.Copy(plain, 0, inPtr, plain.Length);
            var inBlob = new NativeMethods.DATA_BLOB { cbData = plain.Length, pbData = inPtr };
            if (!NativeMethods.CryptProtectData(ref inBlob, "FcoPin2Auto", IntPtr.Zero, IntPtr.Zero,
                    IntPtr.Zero, NativeMethods.CRYPTPROTECT_UI_FORBIDDEN, out var outBlob))
                return null;

            try
            {
                byte[] res = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, res, 0, outBlob.cbData);
                return res;
            }
            finally
            {
                NativeMethods.LocalFree(outBlob.pbData);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(inPtr);
        }
    }

    private static byte[]? UnprotectBytes(byte[] cipher)
    {
        IntPtr inPtr = Marshal.AllocHGlobal(cipher.Length);
        try
        {
            Marshal.Copy(cipher, 0, inPtr, cipher.Length);
            var inBlob = new NativeMethods.DATA_BLOB { cbData = cipher.Length, pbData = inPtr };
            if (!NativeMethods.CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    IntPtr.Zero, NativeMethods.CRYPTPROTECT_UI_FORBIDDEN, out var outBlob))
                return null;

            try
            {
                byte[] res = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, res, 0, outBlob.cbData);
                return res;
            }
            finally
            {
                NativeMethods.LocalFree(outBlob.pbData);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(inPtr);
        }
    }
}
