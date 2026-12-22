// MovieColumns - IMDb and Metacritic columns for Windows Explorer
// Copyright (C) 2026 Guilamu
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace MovieColumns
{
    /// <summary>User data: settings, index, results. Everything lives in one folder.</summary>
    static class Data
    {
        public static string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MovieColumns");

        public static string Settings { get { return Path.Combine(Dir, "settings.txt"); } }
        public static string Index { get { return Path.Combine(Dir, "imdb.sqlite"); } }
        public static string Ratings { get { return Path.Combine(Dir, "ratings.tsv"); } }        // read by the DLL
        public static string Metascores { get { return Path.Combine(Dir, "metascores.tsv"); } }
        public static string Corrections { get { return Path.Combine(Dir, "corrections.txt"); } }
        public static string Results { get { return Path.Combine(Dir, "results.csv"); } }
        public static string Log { get { return Path.Combine(Dir, "log.txt"); } }

        public static void WriteAtomically(string path, IEnumerable<string> lines)
        {
            Directory.CreateDirectory(Dir);
            string tmp = path + ".tmp";
            using (var w = new StreamWriter(tmp, false, new UTF8Encoding(false)))
            {
                w.NewLine = "\n";
                foreach (string l in lines) w.WriteLine(l);
            }
            Replace(tmp, path);
        }

        public static void Replace(string tmp, string path)
        {
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        static readonly object logLock = new object();
        public static void WriteLog(string text)
        {
            lock (logLock)
            {
                try
                {
                    Directory.CreateDirectory(Dir);
                    var f = new FileInfo(Log);
                    if (f.Exists && f.Length > 300000)
                    {
                        File.Copy(Log, Log + ".old", true);
                        File.Delete(Log);
                    }
                    File.AppendAllText(Log, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ", CultureInfo.InvariantCulture) + text + Environment.NewLine);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    /// <summary>settings.txt: one "name = value" per line, "folder" may be repeated.</summary>
    class Settings
    {
        public List<string> Folders = new List<string>();
        public string OmdbKey = "";
        public DateTime LastFull = DateTime.MinValue;        // UTC, titles and ratings
        public DateTime LastRatings = DateTime.MinValue;     // UTC, ratings only

        public static Settings Load()
        {
            var s = new Settings();
            if (!File.Exists(Data.Settings)) return s;
            foreach (string line in File.ReadAllLines(Data.Settings))
            {
                int eq = line.IndexOf('=');
                if (eq < 0 || line.StartsWith("#")) continue;
                string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                if (k == "folder" && v != "") s.Folders.Add(v);
                else if (k == "omdb_key") s.OmdbKey = v;
                else if (k == "last_full") s.LastFull = ParseDate(v);
                else if (k == "last_ratings") s.LastRatings = ParseDate(v);
            }
            return s;
        }

        static DateTime ParseDate(string v)
        {
            DateTime d;
            return DateTime.TryParse(v, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out d) ? d : DateTime.MinValue;
        }

        public void Save()
        {
            var l = new List<string> { "# MovieColumns settings" };
            foreach (string f in Folders) l.Add("folder = " + f);
            l.Add("omdb_key = " + OmdbKey);
            l.Add("last_full = " + LastFull.ToString("s", CultureInfo.InvariantCulture));
            l.Add("last_ratings = " + LastRatings.ToString("s", CultureInfo.InvariantCulture));
            Data.WriteAtomically(Data.Settings, l);
        }
    }
}
