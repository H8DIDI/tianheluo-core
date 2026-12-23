using System.IO;

namespace KaifaTools.ViewAnim;

/// <summary>写动图：固定 252 色 + 有序抖动，循环播放。像素是 0xRRGGBB。</summary>
internal static class Gif
{
    public static void Write(string file, int w, int h, IEnumerable<int[]> frames, int delayCs)
    {
        using var f = new BinaryWriter(File.Create(file)); void S(string s) { foreach (char c in s) f.Write((byte)c); } S("GIF89a"); f.Write((ushort)w); f.Write((ushort)h); f.Write((byte)0xF7); f.Write((byte)0); f.Write((byte)0);
        for (int i = 0; i < 256; i++) { if (i < 252) { f.Write((byte)(i / 42 * 51)); f.Write((byte)(i / 6 % 7 * 255 / 6)); f.Write((byte)(i % 6 * 51)); } else { byte g = (byte)(i == 252 ? 25 : i == 253 ? 128 : i == 254 ? 178 : 230); f.Write(g); f.Write(g); f.Write(g); } }
        f.Write((byte)0x21); f.Write((byte)0xFF); f.Write((byte)11); S("NETSCAPE2.0"); f.Write((byte)3); f.Write((byte)1); f.Write((ushort)0); f.Write((byte)0); int[] bayer = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
        foreach (var px in frames)
        {
            if (px.Length != w * h) throw new ArgumentException("帧大小不一致"); f.Write((byte)0x21); f.Write((byte)0xF9); f.Write((byte)4); f.Write((byte)4); f.Write((ushort)delayCs); f.Write((byte)0); f.Write((byte)0); f.Write((byte)0x2C); f.Write((ushort)0); f.Write((ushort)0); f.Write((ushort)w); f.Write((ushort)h); f.Write((byte)0); var ix = new byte[px.Length];
            for (int i = 0; i < px.Length; i++) { double t = (bayer[i / w % 4 * 4 + i % w % 4] + 0.5) / 16; int c = px[i]; int Q(int v, int n) => (int)Math.Min(n, Math.Floor(v * n / 255.0 + t)); ix[i] = (byte)(Q(c >> 16 & 255, 5) * 42 + Q(c >> 8 & 255, 6) * 6 + Q(c & 255, 5)); } Lzw(f, ix);
        }
        f.Write((byte)0x3B);
    }
    private static void Lzw(BinaryWriter f, byte[] d)
    {
        f.Write((byte)8); var buf = new byte[255]; int n = 0; long acc = 0; int bits = 0; void Byte(byte b) { buf[n++] = b; if (n == 255) { f.Write((byte)255); f.Write(buf, 0, 255); n = 0; } } int size = 9; void Out(int code) { acc |= (long)code << bits; bits += size; while (bits >= 8) { Byte((byte)acc); acc >>= 8; bits -= 8; } }
        var dic = new Dictionary<int, int>(); int next = 258; Out(256); int cur = d[0]; for (int i = 1; i < d.Length; i++) { int key = cur << 8 | d[i]; if (dic.TryGetValue(key, out int v)) { cur = v; continue; } Out(cur); if (next < 4096) { dic[key] = next++; if (next - 1 == 1 << size && size < 12) size++; } else { Out(256); dic.Clear(); next = 258; size = 9; } cur = d[i]; } Out(cur); Out(257); if (bits > 0) Byte((byte)acc); if (n > 0) { f.Write((byte)n); f.Write(buf, 0, n); } f.Write((byte)0);
    }
    public static string Html(IList<string> files, string title, int ms)
    {
        string E(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace("\"", "&quot;"); return "<!doctype html><meta charset=utf-8><title>" + E(title) + "</title><style>body{margin:0;font:15px/1.5 system-ui,'Microsoft YaHei',sans-serif;background:#f4f5f7;color:#1f2933}main{max-width:1300px;margin:auto;padding:16px}img{width:100%;background:#fff;border:1px solid #d5dae0}.b{display:flex;gap:12px;align-items:center;margin:10px 0}input{flex:1}button{padding:6px 18px}</style><main><h2>" + E(title) + "</h2><img id=i alt=\"\"><div class=b><button id=p>播放</button><input id=r type=range min=0 value=0 aria-label=\"进度\"></div></main><script>const F=[" + string.Join(",", files.Select(x => "\"" + x.Replace("\\", "/").Replace("\"", "").Replace("<", "\\u003c") + "\"")) + "],$=i=>document.getElementById(i);let k=0,h=0;$('r').max=F.length-1;function s(n){k=n;$('i').src=F[k];$('r').value=k}$('r').addEventListener('input',e=>s(+e.target.value));$('p').addEventListener('click',()=>{if(h){clearInterval(h);h=0;$('p').textContent='播放'}else{$('p').textContent='暂停';h=setInterval(()=>s((k+1)%F.length)," + ms + ")}});F.forEach(x=>{new Image().src=x});s(0)</script>";
    }
}
