// MovieColumns - IMDb and Metacritic columns for Windows Explorer
// Copyright (C) 2026 Guilamu
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;

namespace MovieColumns
{
    /// <summary>Progress of a long task: percentage (-1 = unknown) and what is going on.</summary>
    delegate void Report(int percent, string text);

    /// <summary>Reads a gzipped tab-separated file without decoding the lines that are skipped.</summary>
    sealed class TsvReader : IDisposable
    {
        readonly FileStream file;
        readonly Stream stream;
        byte[] buf = new byte[1 << 20];
        int pos, end, lineEnd;
        readonly int[] starts = new int[16];
        int fields;

        public TsvReader(string path)
        {
            file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            stream = new GZipStream(file, CompressionMode.Decompress);
            Next();                                                 // header
        }

        public int Percent { get { return (int)(100 * file.Position / Math.Max(1, file.Length)); } }

        public bool Next()
        {
            int start = lineEnd == 0 && pos == 0 ? 0 : lineEnd + 1;
            while (true)
            {
                int nl = start < end ? Array.IndexOf(buf, (byte)'\n', start, end - start) : -1;
                if (nl >= 0) { pos = start; lineEnd = nl; fields = 1; starts[0] = pos; return true; }
                int left = Math.Max(0, end - start);
                if (left == buf.Length) Array.Resize(ref buf, buf.Length * 2);
                if (left > 0) Buffer.BlockCopy(buf, start, buf, 0, left);
                end = left;
                start = 0;
                int n = stream.Read(buf, end, buf.Length - end);
                if (n == 0)
                {
                    if (left == 0) return false;
                    buf[end++] = (byte)'\n';                        // last line without a line break
                }
                end += n;
            }
        }

        void Locate(int i)
        {
            while (fields <= i + 1)
            {
                int t = Array.IndexOf(buf, (byte)'\t', starts[fields - 1], lineEnd - starts[fields - 1]);
                starts[fields++] = t < 0 ? lineEnd + 1 : t + 1;
                if (t < 0) { while (fields <= i + 1) starts[fields++] = lineEnd + 1; }
            }
        }

        int Length(int i) { Locate(i); return Math.Max(0, starts[i + 1] - 1 - starts[i]); }

        public string Text(int i) { int n = Length(i); return n == 0 ? "" : Encoding.UTF8.GetString(buf, starts[i], n); }

        public bool Is(int i, string ascii)
        {
            if (Length(i) != ascii.Length) return false;
            for (int k = 0; k < ascii.Length; k++) if (buf[starts[i] + k] != ascii[k]) return false;
            return true;
        }

        /// <summary>Digits of a field ("tt0111161" gives 111161, "8.1" gives 81), -1 if there are none ("\N").</summary>
        public int Digits(int i)
        {
            int v = -1, n = Length(i);
            for (int k = starts[i], e = k + n; k < e; k++)
                if (buf[k] >= '0' && buf[k] <= '9') v = (v < 0 ? 0 : v * 10) + buf[k] - '0';
            return v;
        }

        public void Dispose() { stream.Dispose(); file.Dispose(); }
    }

    /// <summary>Local index of movie titles and ratings, built from the public IMDb files (https://datasets.imdbws.com).</summary>
    static class ImdbIndex
    {
        const string Site = "https://datasets.imdbws.com/";

        static string Download(string name, Report report, int from, int to, string label)
        {
            string path = Path.Combine(Data.Dir, name + ".tsv.gz");
            Directory.CreateDirectory(Data.Dir);
            var req = (HttpWebRequest)WebRequest.Create(Site + name + ".tsv.gz");
            req.UserAgent = "MovieColumns/" + Program.Version;
            req.Timeout = req.ReadWriteTimeout = 60000;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (Stream s = resp.GetResponseStream())
            {
                long size = resp.ContentLength, got = 0;
                var b = new byte[1 << 17];
                using (var f = new FileStream(path, FileMode.Create, FileAccess.Write))
                {
                    int n;
                    while ((n = s.Read(b, 0, b.Length)) > 0)
                    {
                        f.Write(b, 0, n);
                        got += n;
                        if (size > 0) report(from + (int)((to - from) * got / size), label + " (" + (got >> 20) + " of " + (size >> 20) + " MB)");
                    }
                }
                if (size > 0 && got != size) throw new IOException(name + ": incomplete download");
            }
            return path;
        }

        static void Delete(params string[] files)
        {
            foreach (string f in files) try { if (f != null) File.Delete(f); } catch (IOException) { }
        }

        /// <summary>Downloads everything (about 750 MB, deleted afterwards) and rebuilds the index.</summary>
        public static void Rebuild(Report report)
        {
            string ratings = null, basics = null, akas = null, tmp = Data.Index + ".tmp";
            try
            {
                ratings = Download("title.ratings", report, 0, 1, "Downloading ratings");
                basics = Download("title.basics", report, 1, 14, "Downloading titles");
                akas = Download("title.akas", report, 14, 40, "Downloading international titles");
                Build(ratings, basics, akas, tmp, report);
                Data.Replace(tmp, Data.Index);
            }
            finally { Delete(ratings, basics, akas, tmp); }
        }

        internal static void Build(string ratingsFile, string basicsFile, string akasFile, string path, Report report)
        {
            Delete(path);
            var ratings = new Dictionary<int, KeyValuePair<int, int>>(1800000);      // id -> rating x 10, votes
            using (var r = new TsvReader(ratingsFile))
                while (r.Next()) ratings[r.Digits(0)] = new KeyValuePair<int, int>(r.Digits(1), r.Digits(2));

            using (var db = new Database(path, true))
            {
                db.Execute("PRAGMA journal_mode=OFF; PRAGMA synchronous=OFF; PRAGMA cache_size=-100000;" +
                    "CREATE TABLE t(id INTEGER PRIMARY KEY, type INT, title TEXT, year INT, mins INT, rating INT, votes INT);" +
                    "CREATE TABLE n(key TEXT, id INT, main INT); BEGIN");
                var kept = new Dictionary<int, string[]>(1300000);
                using (var name = db.Prepare("INSERT INTO n VALUES(?,?,?)"))
                {
                    using (var title = db.Prepare("INSERT OR REPLACE INTO t VALUES(?,?,?,?,?,?,?)"))
                    using (var r = new TsvReader(basicsFile))
                        for (int line = 0; r.Next(); line++)
                        {
                            if (line % 50000 == 0) report(40 + r.Percent * 15 / 100, "Indexing titles");
                            bool movie = r.Is(1, "movie") || r.Is(1, "tvMovie");
                            // shorts, specials and videos: only the rated ones
                            if (!movie && !r.Is(1, "short") && !r.Is(1, "video") && !r.Is(1, "tvSpecial") && !r.Is(1, "tvShort")) continue;
                            int id = r.Digits(0);
                            KeyValuePair<int, int> rate;
                            bool rated = ratings.TryGetValue(id, out rate);
                            if ((!movie && !rated) || r.Is(4, "1")) continue;
                            string primary = r.Text(2), a = Names.Key(primary), b = Names.Key(r.Text(3));
                            title.Bind(1, id).Bind(2, r.Is(1, "movie") ? 1 : 0).Bind(3, primary).Bind(4, Math.Max(0, r.Digits(5)))
                                 .Bind(5, Math.Max(0, r.Digits(7))).Bind(6, rated ? rate.Key : 0).Bind(7, rated ? rate.Value : 0).Run();
                            kept[id] = new[] { a, b };
                            if (a != "") name.Bind(1, a).Bind(2, id).Bind(3, 1).Run();
                            if (b != "" && b != a) name.Bind(1, b).Bind(2, id).Bind(3, 1).Run();
                        }
                    using (var r = new TsvReader(akasFile))
                    {
                        var seen = new HashSet<string>();
                        int current = -1;
                        string[] main = null;
                        for (int line = 0; r.Next(); line++)
                        {
                            if (line % 100000 == 0) report(55 + r.Percent * 35 / 100, "Indexing international titles");
                            int id = r.Digits(0);
                            if (id != current)
                            {
                                current = id;
                                seen.Clear();
                                if (kept.TryGetValue(id, out main)) { seen.Add(main[0]); seen.Add(main[1]); }
                            }
                            if (main == null) continue;
                            string k = Names.Key(r.Text(2));
                            if (k != "" && seen.Add(k)) name.Bind(1, k).Bind(2, id).Bind(3, 0).Run();
                        }
                    }
                }
                report(91, "Sorting the index");
                db.Execute("COMMIT; CREATE INDEX nk ON n(key); CREATE INDEX ni ON n(id); CREATE INDEX ty ON t(year);");
                long names = db.Scalar("SELECT count(*) FROM n");
                Data.WriteLog("Index: " + kept.Count + " titles, " + names + " names");
                if (Program.CheckIndexSize && (kept.Count < 800000 || names < 1500000))
                    throw new InvalidDataException("The IMDb files look incomplete; the previous index is kept.");
            }
        }

        /// <summary>Refreshes the ratings only (about 8 MB).</summary>
        public static void RefreshRatings(Report report)
        {
            string file = null;
            try
            {
                file = Download("title.ratings", report, 0, 20, "Downloading ratings");
                using (var db = new Database(Data.Index, true))
                {
                    db.Execute("BEGIN");
                    using (var up = db.Prepare("UPDATE t SET rating=?, votes=? WHERE id=?"))
                    using (var r = new TsvReader(file))
                        for (int line = 0; r.Next(); line++)
                        {
                            if (line % 50000 == 0) report(20 + r.Percent * 70 / 100, "Updating ratings");
                            up.Bind(1, r.Digits(1)).Bind(2, r.Digits(2)).Bind(3, r.Digits(0)).Run();
                        }
                    db.Execute("COMMIT");
                }
            }
            finally { Delete(file); }
        }
    }
}
