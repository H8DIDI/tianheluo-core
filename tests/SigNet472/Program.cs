using System;
using System.IO;
using System.IO.Compression;
using THL.Host;

static class P
{
    static int Main(string[] a)
    {
        int bad = 0;
        foreach (var f in a)
        {
            using var z = ZipFile.OpenRead(f);
            var r = PkgSig.CheckZip(z);
            Console.WriteLine(r.Level + "  " + Path.GetFileName(f) + "  " + r.Detail);
            if (r.Level != SigLevel.Verified) bad++;
        }
        return bad;
    }
}
