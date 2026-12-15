using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace THL.Egg
{
    /// <summary>无窗口自测：按脚本按键跑一局，存几帧 PNG（4 倍最近邻放大）并统计帧耗时。THL.Egg.exe --selftest 目录 [--heavy]</summary>
    internal static class SelfTest
    {
        public static void Run(string dir, bool heavy)
        {
            Directory.CreateDirectory(dir);
            var log = new List<string>();
            var sw = Stopwatch.StartNew();
            var scene = heavy ? Scene.MakeHeavy(30000) : Scene.MakeDemo();
            log.Add($"场景 {scene.Elems.Count} 构件 · {scene.TriColor.Length} 三角形 · 生成 {sw.ElapsedMilliseconds} ms");
            var g = new Game(scene, new Link());
            const float dt = 1 / 30f;
            double worst = 0, sum = 0; int n = 0, maxTris = 0;
            void Step(float secs, string shot = null, params Keys[] hold)
            {
                foreach (var k in hold) g.KeyDown(k);
                for (float t = 0; t < secs; t += dt)
                {
                    var f = Stopwatch.StartNew();
                    g.Tick(dt);
                    var ms = f.Elapsed.TotalMilliseconds; worst = Math.Max(worst, ms); sum += ms; n++;
                    maxTris = Math.Max(maxTris, g.DrawnTris);
                }
                foreach (var k in hold) g.KeyUp(k);
                if (shot != null) { Save(g.Frame, Path.Combine(dir, shot + ".png")); log.Add($"{shot}: {g.PhaseName}"); }
            }
            Step(2.2f, "1_bit");
            Step(1.6f, "2_title");
            Step(0.2f, null, Keys.Enter);          // 标题 → 选机
            Step(0.8f, "3_select_glider");
            Step(0.1f, null, Keys.D);
            Step(0.5f, "3_select_fighter");
            Step(0.1f, null, Keys.A);              // 先玩滑翔机
            Step(0.4f, null, Keys.Enter);
            Step(2.5f, "4_glider_fly");
            Step(1.5f, "5_glider_dive", Keys.S, Keys.J);
            Step(0.4f, "6_glider_boom");
            Step(2.0f, "7_glider_climb", Keys.W);
            log.Add("滑翔机：" + g.Stats);
            g.ForceCrash("自测");
            Step(2.5f, "8_glider_dead");
            Step(0.2f, null, Keys.C);              // 换座机
            Step(0.3f, null, Keys.D);
            Step(0.4f, null, Keys.Enter);
            Step(3.0f, "9_fighter_fly");
            for (int i = 0; i < 20; i++) { g.AimAtCenter(); Step(0.1f, null, Keys.J); }
            Save(g.Frame, Path.Combine(dir, "10_fighter_attack.png"));
            Step(1.5f, "11_fighter_boost", Keys.ShiftKey, Keys.A);
            Step(0.3f, null, Keys.Space);
            Step(1.0f, "12_cockpit", Keys.J);
            Step(0.3f, null, Keys.Space);
            log.Add("歼击机：" + g.Stats);
            Step(8f, "13_dive", Keys.S);
            Step(2.5f, "14_dead");
            log.Add("结束：" + g.PhaseName + " · " + g.Stats);
            log.Add($"帧耗时 平均 {sum / n:0.0} ms · 最差 {worst:0.0} ms · 最多投影三角形 {maxTris}");
            File.WriteAllLines(Path.Combine(dir, "selftest.txt"), log);
        }

        /// <summary>
        /// 由 Revit 宿主拉起（THL_EGG_AUTOTEST）：用真实场景和真实管道打一局，验证
        /// 共享内存读取 → PING/PONG（ExternalEvent 回主线程）→ 击毁 → 结算，写 result.txt。
        /// </summary>
        public static void AutoTest(Scene scene, Link link, string dir)
        {
            Directory.CreateDirectory(dir);
            var log = new List<string>();
            bool ok = true;
            void Add(string s) { log.Add(s); File.WriteAllLines(Path.Combine(dir, "result.txt"), log); }
            Add($"REVIT {scene.RevitYear} · {scene.Build} · 宿主 {scene.HostVer} · 文档「{scene.DocTitle}」视图「{scene.ViewName}」");
            Add($"场景：{scene.ModelElemCount} 个 Revit 构件 · {scene.TriColor.Length} 三角形 · 读共享内存 {scene.LoadMs} ms · 管道 {(link.Connected ? "已连接" : "未连接")}");
            foreach (var b in scene.Bits)
            {
                Add($"  BIT {(b.Status == 0 ? "PASS" : b.Status == 1 ? "WARN" : "FAIL")} {b.Name}: {b.Detail}");
                if (b.Status == 2) ok = false;
            }
            if (!link.Connected) { ok = false; Add("FAIL 管道没连上"); }
            var g = new Game(scene, link);
            if (g.SnapRevitView()) Save(g.Frame, Path.Combine(dir, "0_revit_cam.png"));
            const float dt = 1 / 30f;
            var wall = Stopwatch.StartNew();
            void Tick(float secs, params Keys[] hold)
            {
                foreach (var k in hold) g.KeyDown(k);
                for (float t = 0; t < secs; t += dt) { g.Tick(dt); System.Threading.Thread.Sleep(2); }
                foreach (var k in hold) g.KeyUp(k);
            }
            // 1) BIT 屏：等 PONG（ExternalEvent 要等 Revit 空闲才执行）
            var t0 = wall.Elapsed.TotalSeconds;
            while (g.Pongs == 0 && wall.Elapsed.TotalSeconds - t0 < 30) Tick(0.1f);
            Save(g.Frame, Path.Combine(dir, "1_bit.png"));
            if (g.Pongs > 0) Add($"PASS EXTERNAL EVENT PING 往返 {g.PingMs:0} ms");
            else { ok = false; Add("FAIL EXTERNAL EVENT 30 秒没有 PONG"); }
            // 2) 标题 → 飞行 → 对准模型连射
            Tick(0.2f, Keys.Enter); Tick(1.5f);
            Save(g.Frame, Path.Combine(dir, "2_title.png"));
            Tick(0.2f, Keys.Enter); Tick(0.6f);                 // 标题 → 选机
            Tick(0.1f, Keys.D); Tick(0.3f);                     // 选歼击机
            Save(g.Frame, Path.Combine(dir, "3_select.png"));
            Tick(0.2f, Keys.Enter); Tick(2.0f);
            Save(g.Frame, Path.Combine(dir, "3_fly.png"));
            for (int i = 0; i < 40 && !g.Dead; i++) { g.AimAtCenter(); Tick(0.1f); }          // 先朝模型飞近一点
            for (int i = 0; i < 40 && !g.Dead; i++) { g.AimAtCenter(); Tick(0.1f, Keys.J); }
            Save(g.Frame, Path.Combine(dir, "4_attack.png"));
            Tick(0.6f);
            Save(g.Frame, Path.Combine(dir, "5_boom.png"));
            Add($"击毁 {g.Kills} 个构件 · {g.Stats}");
            if (g.Destroyed == 0) Add("WARN 没打中构件（模型太小/全是碎件？）");
            // 3) 坠毁结算（全程只读，不回写 Revit 选择集）
            g.ForceCrash("自动测试结束");
            Tick(1.5f);
            Save(g.Frame, Path.Combine(dir, "6_dead.png"));
            Add(ok ? "RESULT PASS" : "RESULT FAIL");
        }

        static void Save(int[] buf, string path)
        {
            const int S = 3;
            using (var bmp = new Bitmap(Renderer.W * S, Renderer.H * S, PixelFormat.Format32bppRgb))
            {
                var big = new int[Renderer.W * S * Renderer.H * S];
                for (int y = 0; y < Renderer.H * S; y++) for (int x = 0; x < Renderer.W * S; x++) big[y * Renderer.W * S + x] = buf[(y / S) * Renderer.W + x / S];
                var d = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                Marshal.Copy(big, 0, d.Scan0, big.Length);
                bmp.UnlockBits(d);
                bmp.Save(path, ImageFormat.Png);
            }
        }
    }
}
