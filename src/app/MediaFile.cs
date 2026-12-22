// MovieColumns - IMDb and Metacritic columns for Windows Explorer
// Copyright (C) 2026 Guilamu
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.IO;

namespace MovieColumns
{
    /// <summary>Reads the length of a video from its header: the best way to tell two movies with the same title apart.</summary>
    static class MediaFile
    {
        /// <summary>Length in minutes, 0 if unknown.</summary>
        public static double Minutes(string path)
        {
            try
            {
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var b = new byte[1 << 18];
                    int n = Fill(f, b);
                    double m = 0;
                    if (n > 64 && b[0] == 0x1A && b[1] == 0x45 && b[2] == 0xDF && b[3] == 0xA3) m = Matroska(b);
                    else if (n > 64 && Tag(b, 4) == "ftyp") m = Mp4(f);
                    else if (n > 64 && Tag(b, 0) == "RIFF" && Tag(b, 8) == "AVI ") m = Avi(b, n);
                    return m >= 1 && m < 6000 ? m : 0;
                }
            }
            catch (IOException) { return 0; }
            catch (UnauthorizedAccessException) { return 0; }
            catch (IndexOutOfRangeException) { return 0; }
        }

        static int Fill(Stream s, byte[] b)
        {
            int n = 0, r;
            while (n < b.Length && (r = s.Read(b, n, b.Length - n)) > 0) n += r;
            return n;
        }

        static string Tag(byte[] b, int p) { return "" + (char)b[p] + (char)b[p + 1] + (char)b[p + 2] + (char)b[p + 3]; }

        static ulong Big(byte[] b, long p, long n)
        {
            ulong v = 0;
            for (long i = 0; i < n; i++) v = v << 8 | b[p + i];
            return v;
        }

        // EBML variable-length integer
        static ulong VarInt(byte[] b, ref long p, bool keepMarker)
        {
            int n = 1;
            while (n <= 8 && (b[p] & (0x80 >> (n - 1))) == 0) n++;
            if (n > 8) throw new IndexOutOfRangeException();
            ulong v = Big(b, p, n);
            p += n;
            return keepMarker ? v : v & ((1UL << (7 * n)) - 1);
        }

        static double Matroska(byte[] b)
        {
            long p = 4;
            ulong size = VarInt(b, ref p, false);
            p += (long)size + 4;                                    // EBML header, then the Segment id
            VarInt(b, ref p, false);
            while (true)                                            // up to the Info element
            {
                ulong id = VarInt(b, ref p, true);
                size = VarInt(b, ref p, false);
                if (id == 0x1549A966) break;
                if (size > (ulong)b.Length) return 0;
                p += (long)size;
            }
            double scale = 1000000, length = 0;
            for (long end = p + (long)size; p < end; p += (long)size)
            {
                ulong id = VarInt(b, ref p, true);
                size = VarInt(b, ref p, false);
                if (id == 0x2AD7B1) scale = Big(b, p, (long)size);
                else if (id == 0x4489)
                    length = size == 4 ? BitConverter.ToSingle(BitConverter.GetBytes((uint)Big(b, p, 4)), 0)
                                       : BitConverter.Int64BitsToDouble((long)Big(b, p, 8));
            }
            return length * scale / 6e10;
        }

        static double Mp4(FileStream f)
        {
            var h = new byte[16];
            for (long pos = 0; pos < f.Length; )
            {
                f.Position = pos;
                if (Fill(f, h) < 16) return 0;
                long size = (long)Big(h, 0, 4);
                if (size == 1) size = (long)Big(h, 8, 8);
                if (Tag(h, 4) == "moov")
                {
                    var m = new byte[4096];
                    f.Position = pos + 8;
                    Fill(f, m);
                    int q = 0;
                    while (Tag(m, q) != "mvhd") q++;
                    q += 4;
                    double scale = m[q] == 1 ? Big(m, q + 20, 4) : Big(m, q + 12, 4);
                    double length = m[q] == 1 ? Big(m, q + 24, 8) : Big(m, q + 16, 4);
                    return scale > 0 ? length / scale / 60 : 0;
                }
                if (size < 8) return 0;
                pos += size;
            }
            return 0;
        }

        static double Avi(byte[] b, int n)
        {
            double perFrame = 0, frames = 0;
            for (int p = 12; p < Math.Min(n, 1 << 16) - 40; p++)
            {
                if (b[p] == 'a' && Tag(b, p) == "avih") { perFrame = BitConverter.ToUInt32(b, p + 8); frames = BitConverter.ToUInt32(b, p + 24); }
                else if (b[p] == 'd' && Tag(b, p) == "dmlh") { frames = BitConverter.ToUInt32(b, p + 8); break; }     // files over 1 GB
            }
            return perFrame * frames / 6e7;
        }
    }
}
