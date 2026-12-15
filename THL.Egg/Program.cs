using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace THL.Egg
{
    internal static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            int st = Array.IndexOf(args, "--selftest");
            if (st >= 0) { SelfTest.Run(args.Length > st + 1 ? args[st + 1] : ".", Array.IndexOf(args, "--heavy") >= 0); return; }
            string mmf = null, pipe = null;
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i] == "--mmf") mmf = args[i + 1];
                if (args[i] == "--pipe") pipe = args[i + 1];
            }
            Scene scene; var link = new Link();
            try
            {
                if (pipe != null) link.Connect(pipe);
                var lt = Stopwatch.StartNew();
                scene = mmf != null ? Scene.Load(mmf) : Scene.MakeDemo();
                scene.LoadMs = lt.ElapsedMilliseconds;
                link.Send("LOADED");      // Revit 那边收到就释放共享内存
            }
            catch (Exception ex)
            {
                MessageBox.Show("读取模型数据失败：\n" + ex, "天河落 · 像素空战", MessageBoxButtons.OK, MessageBoxIcon.Error);
                scene = Scene.MakeDemo();
            }
            int at = Array.IndexOf(args, "--autotest");
            if (at >= 0 && args.Length > at + 1) { SelfTest.AutoTest(scene, link, args[at + 1]); link.Send("BYE"); link.Close(); return; }
            Application.Run(new GameForm(scene, link));
            link.Send("BYE");
            link.Close();
        }

        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    }

    /// <summary>和 Revit（THL.Host/Egg.cs）之间的命名管道：一行一条。</summary>
    public sealed class Link
    {
        NamedPipeClientStream _pipe; StreamWriter _w;
        readonly ConcurrentQueue<string> _in = new ConcurrentQueue<string>();
        public bool Connected { get; private set; }

        public void Connect(string name)
        {
            try
            {
                _pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
                _pipe.Connect(3000);
                _w = new StreamWriter(_pipe, new UTF8Encoding(false)) { AutoFlush = true };
                Connected = true;
                var r = new StreamReader(_pipe, new UTF8Encoding(false));
                new Thread(() =>
                {
                    try { string line; while ((line = r.ReadLine()) != null) _in.Enqueue(line); }
                    catch { }
                    Connected = false;
                }) { IsBackground = true }.Start();
            }
            catch { Connected = false; }
        }

        public void Send(string s) { if (!Connected) return; try { lock (this) _w.WriteLine(s); } catch { Connected = false; } }
        public bool TryReceive(out string s) => _in.TryDequeue(out s);
        public void Close() { try { _pipe?.Dispose(); } catch { } Connected = false; }
    }

    public sealed class GameForm : Form
    {
        readonly Game _game;
        readonly Stopwatch _clock = Stopwatch.StartNew();
        double _last;

        public GameForm(Scene s, Link link)
        {
            Text = "天河落 · 像素空战" + (s.Demo ? "（演示）" : $" · Revit {s.RevitYear}");
            BackColor = Color.Black;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque | ControlStyles.UserPaint, true);
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            // 盖在 Revit 当前视图上（视图矩形由 Revit 那边的 UIView.GetWindowRectangle 给）
            var r = s.Rect;
            if (r[2] > 320 && r[3] > 200)
            {
                StartPosition = FormStartPosition.Manual;
                Bounds = new Rectangle(r[0], r[1], r[2], r[3]);
            }
            else { StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(1280, 720); }
            MinimumSize = new Size(500, 320);
            _game = new Game(s, link);
            KeyDown += (_, e) => { _game.KeyDown(e.KeyCode); e.Handled = true; if (e.KeyCode == Keys.F11) ToggleFull(); };
            KeyUp += (_, e) => _game.KeyUp(e.KeyCode);
            Deactivate += (_, __) => _game.Down.Clear();
            Application.Idle += Loop;
        }

        bool _full; Rectangle _restore;
        void ToggleFull()
        {
            _full = !_full;
            if (_full) { _restore = Bounds; FormBorderStyle = FormBorderStyle.None; Bounds = Screen.FromControl(this).Bounds; }
            else { FormBorderStyle = FormBorderStyle.Sizable; Bounds = _restore; }
        }

        void Loop(object sender, EventArgs e)
        {
            while (IsIdle())
            {
                double now = _clock.Elapsed.TotalSeconds;
                float dt = (float)Math.Min(0.05, now - _last);
                // 锁 60 帧；窗口不在前台时降到约 15 帧，省 CPU
                double minDt = ActiveForm == this ? 1 / 60.0 : 1 / 15.0;
                if (now - _last < minDt) { Thread.Sleep(ActiveForm == this ? 1 : 20); continue; }
                _last = now;
                _game.Tick(dt);
                if (_game.Quit) { Application.Idle -= Loop; Close(); return; }
                using (var g = CreateGraphics()) _game.Present(g, ClientSize.Width, ClientSize.Height);
            }
        }

        protected override void OnPaint(PaintEventArgs e) => _game.Present(e.Graphics, ClientSize.Width, ClientSize.Height);
        protected override void OnFormClosed(FormClosedEventArgs e) { Application.Idle -= Loop; base.OnFormClosed(e); }

        [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr h; public uint m; public IntPtr w, l; public uint t; public int x, y; }
        [DllImport("user32.dll")] static extern bool PeekMessage(out MSG msg, IntPtr h, uint f, uint l, uint r);
        static bool IsIdle() => !PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
    }

    /// <summary>音效：运行时合成 8-bit 风 WAV（不带任何音频文件），PlaySound 异步播放。</summary>
    public static class Sfx
    {
        public static readonly byte[] Boot = Tone(new[] { 880.0, 1320 }, 0.06, 0.25, square: true);
        public static readonly byte[] Jingle = Tone(new[] { 523.0, 659, 784, 1046, 784, 1046 }, 0.09, 0.3, square: true);
        public static readonly byte[] Launch = Noise(0.18, 0.18, sweep: true);
        public static readonly byte[] Boom = Noise(0.75, 0.42, sweep: false, low: true);    // 低沉、音量收一半，不刺耳
        public static readonly byte[] Crash = Noise(1.3, 0.7, sweep: false, low: true);

        const int Rate = 22050;
        static byte[] Tone(double[] notes, double each, double vol, bool square)
        {
            int n = (int)(Rate * each * notes.Length);
            var s = new short[n];
            for (int i = 0; i < n; i++)
            {
                double f = notes[Math.Min(notes.Length - 1, (int)(i / (Rate * each)))];
                double ph = (i * f / Rate) % 1;
                s[i] = (short)((square ? (ph < 0.5 ? 1 : -1) : Math.Sin(ph * 2 * Math.PI)) * vol * 9000);
            }
            return Wav(s);
        }

        static byte[] Noise(double dur, double vol, bool sweep, bool low = false)
        {
            var rnd = new Random(7);
            int n = (int)(Rate * dur);
            var s = new short[n];
            double v = 0, hold = 0; int holdN = 0;
            for (int i = 0; i < n; i++)
            {
                double k = 1 - i / (double)n;
                // 采样保持的噪声 = 8-bit 机那种「沙沙」爆炸；导弹声的保持长度随时间变化 = 呼啸
                int period = sweep ? 1 + (int)(8 * (1 - k)) : low ? 6 : 3;
                if (holdN-- <= 0) { hold = rnd.NextDouble() * 2 - 1; holdN = period; }
                v += (hold - v) * (low ? 0.12 : 0.5);   // 越小越闷（简单低通）
                s[i] = (short)(v * vol * 12000 * k * k);
            }
            return Wav(s);
        }

        static byte[] Wav(short[] s)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + s.Length * 2); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
                w.Write(Encoding.ASCII.GetBytes("data")); w.Write(s.Length * 2);
                foreach (var x in s) w.Write(x);
                return ms.ToArray();
            }
        }

        [DllImport("winmm.dll")] static extern bool PlaySound(byte[] data, IntPtr mod, uint flags);
        // PlaySound 同一时间只能放一个，新的会把旧的掐断 —— 连环爆炸时一直掐断重来就很刺耳。
        // 所以按优先级节流：坠毁 > 爆炸 > 发射；高优先级的没放到一半，低的不许打断；爆炸最多每 0.28 秒一次。
        static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
        static double _lastT = -10, _lastLen; static int _lastPrio;
        public static void Play(byte[] wav)
        {
            int prio = wav == Crash ? 3 : wav == Boom ? 2 : wav == Launch ? 0 : 1;
            double now = Clock.Elapsed.TotalSeconds, len = (wav.Length - 44) / 2.0 / Rate;
            if (prio < _lastPrio && now - _lastT < _lastLen * 0.5) return;
            if (prio == 2 && _lastPrio == 2 && now - _lastT < 0.28) return;
            _lastT = now; _lastLen = len; _lastPrio = prio;
            try { PlaySound(wav, IntPtr.Zero, 0x0004 | 0x0001 | 0x0002); } catch { }   // SND_MEMORY|SND_ASYNC|SND_NODEFAULT
        }
    }
}
