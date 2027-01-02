// A 32-bit program whose tray icon behaves as EarTrumpet's: asked for its icon again (TaskbarCreated), it
// waits, sends a change (NIM_MODIFY), and adds the icon only if that fails. Writes what it's answered and
// the clicks it gets to the file named. Its icon is a plain magenta square, to be found on the screen.
using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

class FakeTrumpet : NativeWindow
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NOTIFYICONDATA
    {
        public int cbSize; public IntPtr hWnd; public uint uID, uFlags, uCallbackMessage; public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags; public Guid guidItem; public IntPtr hBalloonIcon;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIconW(uint message, ref NOTIFYICONDATA data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string name);

    readonly int _created = RegisterWindowMessage("TaskbarCreated");
    readonly IntPtr _icon; readonly string _log; bool _isCreated;
    readonly Timer _later = new Timer { Interval = 3000 };

    FakeTrumpet(string log)
    {
        _log = log;
        var picture = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(picture)) g.Clear(Color.Magenta);
        _icon = picture.GetHicon();
        CreateHandle(new CreateParams());
        _later.Tick += delegate { _later.Stop(); Update(); };
        Update();
    }

    void Say(string text) { File.AppendAllText(_log, text + "\r\n"); }

    bool Tell(string name, uint message)
    {
        var data = new NOTIFYICONDATA
        {
            hWnd = Handle, uFlags = 0x1 | 0x2 | 0x4 | 0x80, uCallbackMessage = 0x400 + 1024, hIcon = _icon, szTip = "FakeTrumpet", uVersion = 4,
        };
        data.cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATA));
        var done = Shell_NotifyIconW(message, ref data);
        Say(name + " " + done);
        return done;
    }

    void Update()
    {
        if (_isCreated && Tell("MODIFY", 1)) return;
        Tell("ADD", 0); _isCreated = true; Tell("SETVERSION", 4);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == _created) { Say("TaskbarCreated"); _later.Stop(); _later.Start(); }
        if (m.Msg == 0x400 + 1024 && (short)m.LParam != 0x200) Say("click 0x" + ((short)m.LParam).ToString("X"));
        base.WndProc(ref m);
    }

    [STAThread]
    static void Main(string[] args) { new FakeTrumpet(args[0]); Application.Run(); }
}
