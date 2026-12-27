using System;
using System.Drawing;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

class PhoneMic : Form
{
    [StructLayout(LayoutKind.Sequential)] struct Format { public ushort tag, channels; public uint rate, bytesPerSec; public ushort align, bits, extra; }
    [StructLayout(LayoutKind.Sequential)] struct Header { public IntPtr data; public uint length, recorded; public IntPtr user; public uint flags, loops; public IntPtr next, reserved; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Caps { public ushort mid, pid; public uint version; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name; public uint formats; public ushort channels, reserved; public uint support; }

    [DllImport("winmm.dll")] static extern int waveOutGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int waveOutGetDevCapsW(IntPtr id, ref Caps caps, int size);
    [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, IntPtr id, ref Format f, IntPtr cb, IntPtr inst, int flags);
    [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);

    const int Size = 960, Count = 12;
    ComboBox devices = new ComboBox { Left = 15, Top = 105, Width = 350, DropDownStyle = ComboBoxStyle.DropDownList };
    Button button = new Button { Left = 15, Top = 140, Width = 350, Height = 35, Text = "Старт" };
    ProgressBar meter = new ProgressBar { Left = 15, Top = 185, Width = 350 };
    UdpClient udp;
    Thread thread;
    volatile int level;

    PhoneMic()
    {
        Text = "PhoneMic"; ClientSize = new Size(380, 225);
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
        string ips = "";
        foreach (IPAddress a in Dns.GetHostAddresses(Dns.GetHostName()))
            if (a.AddressFamily == AddressFamily.InterNetwork) ips += a + "   ";
        Controls.Add(new TextBox { Left = 15, Top = 35, Width = 350, ReadOnly = true, Text = ips });
        Controls.Add(new Label { Left = 12, Top = 12, Width = 360, Text = "IP этого компьютера (введите на телефоне):" });
        Controls.Add(new Label { Left = 12, Top = 82, Width = 360, Text = "Куда выводить звук (для микрофона: CABLE Input):" });
        for (int i = 0; i < waveOutGetNumDevs(); i++)
        {
            Caps c = new Caps();
            waveOutGetDevCapsW((IntPtr)i, ref c, Marshal.SizeOf(typeof(Caps)));
            devices.Items.Add(c.name);
            if (c.name.Contains("CABLE Input")) devices.SelectedIndex = i;
        }
        if (devices.SelectedIndex < 0 && devices.Items.Count > 0) devices.SelectedIndex = 0;
        Controls.Add(devices); Controls.Add(button); Controls.Add(meter);
        button.Click += delegate { if (udp == null) Start(); else Stop(); };
        System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 100 };
        timer.Tick += delegate { meter.Value = level; level = 0; };
        timer.Start();
        FormClosing += delegate { Stop(); };
    }

    void Start()
    {
        Format f = new Format { tag = 1, channels = 1, rate = 48000, bytesPerSec = 96000, align = 2, bits = 16 };
        IntPtr wave;
        if (devices.SelectedIndex < 0 || waveOutOpen(out wave, (IntPtr)devices.SelectedIndex, ref f, IntPtr.Zero, IntPtr.Zero, 0) != 0)
        { MessageBox.Show("Не удалось открыть устройство вывода."); return; }
        try { udp = new UdpClient(50005); }
        catch (SocketException) { waveOutClose(wave); MessageBox.Show("Порт 50005 занят."); return; }
        UdpClient socket = udp;
        thread = new Thread(delegate() { Play(socket, wave); }) { IsBackground = true };
        thread.Start();
        button.Text = "Стоп"; devices.Enabled = false;
    }

    void Stop()
    {
        if (udp == null) return;
        udp.Close(); thread.Join(1000); udp = null;
        button.Text = "Старт"; devices.Enabled = true;
    }

    void Play(UdpClient socket, IntPtr wave)
    {
        int size = Marshal.SizeOf(typeof(Header));
        int flagsAt = (int)Marshal.OffsetOf(typeof(Header), "flags");
        IntPtr[] headers = new IntPtr[Count], data = new IntPtr[Count];
        for (int i = 0; i < Count; i++)
        {
            data[i] = Marshal.AllocHGlobal(Size);
            headers[i] = Marshal.AllocHGlobal(size);
            Marshal.StructureToPtr(new Header { data = data[i], length = Size }, headers[i], false);
            waveOutPrepareHeader(wave, headers[i], size);
        }
        try
        {
            IPEndPoint from = null;
            while (true)
            {
                byte[] packet = socket.Receive(ref from);
                if (packet.Length != Size) continue;
                int queued = 0;
                foreach (IntPtr h in headers) if ((Marshal.ReadInt32(h, flagsAt) & 0x10) != 0) queued++;
                // пустая очередь: добавляем 30 мс тишины против щелчков
                if (queued == 0) for (int i = 0; i < 3; i++) Write(wave, headers, data, new byte[Size], flagsAt, size);
                Write(wave, headers, data, packet, flagsAt, size);
                int peak = 0;
                for (int i = 0; i < Size; i += 2) peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(packet, i)));
                level = Math.Max(level, Math.Min(100, peak * 100 / 32767));
            }
        }
        catch (SocketException) { }
        catch (ObjectDisposedException) { }
        finally
        {
            waveOutReset(wave);
            for (int i = 0; i < Count; i++) { waveOutUnprepareHeader(wave, headers[i], size); Marshal.FreeHGlobal(headers[i]); Marshal.FreeHGlobal(data[i]); }
            waveOutClose(wave);
        }
    }

    // если все буферы заняты, пакет отбрасывается, чтобы задержка не росла
    static void Write(IntPtr wave, IntPtr[] headers, IntPtr[] data, byte[] bytes, int flagsAt, int size)
    {
        for (int i = 0; i < headers.Length; i++)
            if ((Marshal.ReadInt32(headers[i], flagsAt) & 0x10) == 0)
            { Marshal.Copy(bytes, 0, data[i], bytes.Length); waveOutWrite(wave, headers[i], size); return; }
    }

    [STAThread] static void Main() { Application.EnableVisualStyles(); Application.Run(new PhoneMic()); }
}
