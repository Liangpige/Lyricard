// normalize-pe.cs - makes two builds of the same source byte-identical.
//
// The in-box csc.exe (the pre-Roslyn compiler shipped with .NET Framework 4.8) has no
// /deterministic switch, so every build stamps the PE header with the current time and
// generates a fresh module version id (MVID). Two builds differ in exactly three places:
//
//   1. PE COFF TimeDateStamp (4 bytes)
//   2. the MVID GUID in the Module table (16 bytes)
//   3. the compiler-generated "<PrivateImplementationDetails>{MVID}" string (36 chars)
//
// This tool rewrites all three to values derived from the version string, so "same source,
// same version, same compiler" yields the same bytes. It does not fake anything else: the
// MVID only has to identify the module, and the timestamp is metadata nobody reads on a
// portable, unsigned exe.
//
//   csc normalize-pe.cs
//   normalize-pe.exe <exe> <version>     e.g. normalize-pe.exe ..\bin\Lyricard.exe 0.5.9
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

static class NormalizePe
{
    static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine("usage: normalize-pe.exe <exe> <version>");
            return 2;
        }
        string path = args[0];
        string version = args[1];
        try
        {
            return Run(path, version);
        }
        catch (Exception ex)
        {
            Console.WriteLine("normalize failed: " + ex.Message);
            return 1;
        }
    }

    static int Run(string path, string version)
    {
        byte[] file = File.ReadAllBytes(path);

        // --- 1. PE TimeDateStamp ------------------------------------------------
        int lfanew = BitConverter.ToInt32(file, 0x3C);
        if (lfanew <= 0 || lfanew + 0x18 > file.Length ||
            file[lfanew] != (byte)'P' || file[lfanew + 1] != (byte)'E')
            throw new Exception("not a PE file: " + path);
        for (int i = 0; i < 4; i++) file[lfanew + 8 + i] = 0; // 1970-01-01, "not applicable"

        // --- 2/3. MVID ----------------------------------------------------------
        // Deterministic id: MD5(version), shaped like an RFC 4122 v4 GUID.
        byte[] id = new byte[16];
        using (var md5 = MD5.Create()) id = md5.ComputeHash(Encoding.UTF8.GetBytes("Lyricard/" + version));
        id[7] = (byte)((id[7] & 0x0F) | 0x40);
        id[8] = (byte)((id[8] & 0x3F) | 0x80);

        string want = Format(id);
        string marker = "<PrivateImplementationDetails>{";
        int at = Find(file, Encoding.ASCII.GetBytes(marker));
        if (at < 0) throw new Exception("private implementation details class not found");
        int guidAt = at + marker.Length;
        string have = Encoding.ASCII.GetString(file, guidAt, 36);
        if (!LooksLikeGuid(have)) throw new Exception("unexpected class name at " + guidAt);

        // ASCII copy (same length, GUID characters only).
        byte[] wantAscii = Encoding.ASCII.GetBytes(want);
        Buffer.BlockCopy(wantAscii, 0, file, guidAt, 36);

        // Binary copy in the Module table: little-endian data1/data2/data3, raw data4.
        byte[] haveBin = ToBytes(have);
        int binAt = Find(file, haveBin);
        if (binAt < 0) throw new Exception("MVID bytes not found for " + have);
        Buffer.BlockCopy(id, 0, file, binAt, 16);

        File.WriteAllBytes(path, file);
        Console.WriteLine("normalized " + Path.GetFileName(path) + " mvid=" + want);
        return 0;
    }

    /// <summary>GUID bytes (data1..3 little-endian) to the dashed string form.</summary>
    static string Format(byte[] g)
    {
        byte[] raw = new byte[16];
        raw[0] = g[3]; raw[1] = g[2]; raw[2] = g[1]; raw[3] = g[0];
        raw[4] = g[5]; raw[5] = g[4];
        raw[6] = g[7]; raw[7] = g[6];
        for (int i = 8; i < 16; i++) raw[i] = g[i];
        string h = BitConverter.ToString(raw).Replace("-", "");
        return h.Substring(0, 8) + "-" + h.Substring(8, 4) + "-" + h.Substring(12, 4) + "-" +
               h.Substring(16, 4) + "-" + h.Substring(20, 12);
    }

    /// <summary>Dashed string form back to GUID bytes (data1..3 little-endian).</summary>
    static byte[] ToBytes(string s)
    {
        string h = s.Replace("-", "");
        byte[] raw = new byte[16];
        for (int i = 0; i < 16; i++) raw[i] = Convert.ToByte(h.Substring(i * 2, 2), 16);
        byte[] g = new byte[16];
        g[0] = raw[3]; g[1] = raw[2]; g[2] = raw[1]; g[3] = raw[0];
        g[4] = raw[5]; g[5] = raw[4];
        g[6] = raw[7]; g[7] = raw[6];
        for (int i = 8; i < 16; i++) g[i] = raw[i];
        return g;
    }

    static bool LooksLikeGuid(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            bool hex = (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f');
            if (i == 8 || i == 13 || i == 18 || i == 23) { if (c != '-') return false; }
            else if (!hex) return false;
        }
        return true;
    }

    static int Find(byte[] hay, byte[] needle)
    {
        for (int i = 0; i <= hay.Length - needle.Length; i++)
        {
            bool ok = true;
            for (int j = 0; j < needle.Length; j++) if (hay[i + j] != needle[j]) { ok = false; break; }
            if (ok) return i;
        }
        return -1;
    }
}
