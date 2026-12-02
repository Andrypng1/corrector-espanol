using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed class EntradaWindows : NativeWindow, IDisposable {
    public int Events { get; private set; }
    public bool Registered { get; private set; }
    public EntradaWindows() {
        CreateHandle(new CreateParams { Parent = new IntPtr(-3) });
        var keyboard = new[] { new Device { Page = 1, Usage = 6, Flags = 0x100, Recipient = Handle } };
        Registered = RegisterRawInputDevices(keyboard, 1, (uint)Marshal.SizeOf(typeof(Device)));
    }
    protected override void WndProc(ref Message m) {
        if (m.Msg == 0xFF) Events++;
        base.WndProc(ref m);
    }
    public void Reset() { Events = 0; }
    public void Dispose() {
        if (Registered) {
            var keyboard = new[] { new Device { Page = 1, Usage = 6, Flags = 1 } };
            RegisterRawInputDevices(keyboard, 1, (uint)Marshal.SizeOf(typeof(Device)));
        }
        DestroyHandle();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Device { public ushort Page, Usage; public uint Flags; public IntPtr Recipient; }
    [DllImport("user32", SetLastError=true)]
    static extern bool RegisterRawInputDevices(Device[] devices, uint count, uint size);
}
