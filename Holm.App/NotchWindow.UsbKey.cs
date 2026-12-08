using System;
using System.IO;
using System.Runtime.InteropServices;
using Holm.Platform;
using WinNotch;

namespace Holm.App;

/// <summary>The USB key.</summary>
public sealed partial class NotchWindow
{
    UsbKeySettings _key = new();
    string? _keyDrive;

    static string KeyFile => Path.Combine(Diag.Folder, "usbkey.json");

    // ───────────── the USB key ─────────────

    void InitUsbKey() => _key = UsbKey.Load(KeyFile);

    /// <summary>Whether this drive is the key; if so, does what was chosen on this PC.</summary>
    bool KeyArrived(RemovableDrive drive)
    {
        if (!UsbKey.Matches(drive.Root, _key.Id)) return false;
        _keyDrive = drive.Id;
        RunKey();
        return true;
    }

    void RunKey()
    {
        if (_key.PlayMusic) _media.Play();
        if (_key.Open.Trim() is { Length: > 0 } target) Try(() => _shell.Open(target));
        if (_key.Greet)
        {
            int hour = DateTime.Now.Hour;
            string hello = hour < 11 ? "Good morning" : hour < 18 ? "Hello" : "Good evening";
            ShowPeek("", hello + " · Holm key", "", null, seconds: 5);
        }
    }

    void KeyPulled(string id)
    {
        if (_keyDrive != id) return;
        _keyDrive = null;
        if (!_key.LockWhenPulled) return;
#if HOLM_WINDOWS
        if (!LockWorkStation()) Diag.Log("Couldn't lock the PC");
#endif
    }

#if HOLM_WINDOWS
    [DllImport("user32.dll")]
    static extern bool LockWorkStation();
#endif

    HubView NewUsbKeyPage() => new UsbKeyPage(_key, () => UsbKey.Save(KeyFile, _key), () => _drives.Present(), RunKey, () => _settings.UsbDrives);
}
