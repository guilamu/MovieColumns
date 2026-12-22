// MovieColumns - IMDb and Metacritic columns for Windows Explorer
// Copyright (C) 2026 Guilamu
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace MovieColumns
{
    class Summary
    {
        public int Files, Rated, WithMetascore, ToCheck, NotFound;
        public string Sample;                                       // a rated file, to test the columns with
        public string Warning;
        public override string ToString()
        {
            return Files + " videos: " + Rated + " with an IMDb rating, " + WithMetascore + " with a Metacritic score, " +
                   NotFound + " not recognised, " + ToCheck + " worth a check";
        }
    }

    /// <summary>The nightly job: refresh the index, recognise the files, write the ratings for the columns.</summary>
    static class Updater
    {
        static readonly HashSet<string> Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".mkv", ".mp4", ".m4v", ".avi", ".mov", ".webm" };

        class Item { public string Path; public MatchResult Result; }

        public static Summary Run(Report report)
        {
            using (var mutex = new Mutex(false, @"Local\MovieColumnsUpdate"))
            {
                bool mine;
                try { mine = mutex.WaitOne(0); } catch (AbandonedMutexException) { mine = true; }
                if (!mine) throw new InvalidOperationException("An update is already running. Try again in a few minutes.");
                try { return RunLocked(report); }
                finally { mutex.ReleaseMutex(); }
            }
        }

        static Summary RunLocked(Report report)
        {
            Settings s = Settings.Load();
            string warning = null;
            DateTime now = DateTime.UtcNow;
            bool full = !File.Exists(Data.Index) || now - s.LastFull > TimeSpan.FromDays(7);
            try
            {
                if (full) Full(report);
                else if (now - s.LastRatings > TimeSpan.FromHours(20))
                {
                    ImdbIndex.RefreshRatings(report);
                    Touch(false);
                }
            }
            catch (Exception e)                                     // offline, disk full...: go on with the previous index
            {
                Data.WriteLog("Refresh failed: " + e);
                if (!File.Exists(Data.Index)) throw;
                warning = "The IMDb data could not be refreshed: " + e.Message;
            }

            var before = UnrecognisedNames();
            List<Item> items = Recognise(s.Folders, report);
            // A movie the index does not know yet: worth a full refresh, once a day at most
            if (!full && warning == null && now - s.LastFull > TimeSpan.FromHours(20) &&
                items.Exists(delegate(Item i) { return i.Result.Movie == null && !before.Contains(Path.GetFileName(i.Path)); }))
            {
                try { Full(report); items = Recognise(s.Folders, report); }
                catch (Exception e) { Data.WriteLog("Full refresh failed: " + e); warning = "The IMDb data could not be refreshed: " + e.Message; }
            }

            var movies = new Dictionary<int, Movie>();
            foreach (Item i in items) if (i.Result.Movie != null) movies[i.Result.Movie.Id] = i.Result.Movie;
            report(95, "Metacritic scores");
            Dictionary<int, int> scores = Metascores.Get(movies.Values, s.OmdbKey, report);
            Summary sum = Write(items, scores, s.Folders);
            sum.Warning = warning;
            Data.WriteLog(sum + (warning == null ? "" : " - " + warning));
            report(100, "Done");
            return sum;
        }

        static void Full(Report report) { ImdbIndex.Rebuild(report); Touch(true); }

        static void Touch(bool full)
        {
            Settings s = Settings.Load();                           // the window may have changed it meanwhile
            s.LastRatings = DateTime.UtcNow;
            if (full) s.LastFull = s.LastRatings;
            s.Save();
        }

        internal static IEnumerable<string> Videos(string folder)
        {
            var stack = new Stack<string>();
            stack.Push(folder);
            while (stack.Count > 0)
            {
                string d = stack.Pop();
                string[] files, dirs;
                try { files = Directory.GetFiles(d); dirs = Directory.GetDirectories(d); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                foreach (string f in files)
                    if (Extensions.Contains(Path.GetExtension(f)) && !Names.IsEpisode(Path.GetFileName(f))) yield return f;
                foreach (string sub in dirs)
                    if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) == 0) stack.Push(sub);
            }
        }

        static List<Item> Recognise(List<string> folders, Report report)
        {
            var paths = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in folders) foreach (string v in Videos(f)) if (seen.Add(v)) paths.Add(v);
            Dictionary<string, int> fixes = Corrections();
            var items = new List<Item>();
            using (var matcher = new Matcher())
                foreach (string p in paths)
                {
                    if (items.Count % 5 == 0) report(92 + 3 * items.Count / paths.Count, "Recognising movies (" + items.Count + " of " + paths.Count + ")");
                    int id;
                    MatchResult r;
                    if (fixes.TryGetValue(Path.GetFileName(p), out id))
                    {
                        Movie m = matcher.Get(id);
                        r = new MatchResult { Movie = m, Status = m != null ? "corrected" : "not found", Notes = m != null ? "" : "unknown id in corrections.txt" };
                    }
                    else r = matcher.Find(p);
                    items.Add(new Item { Path = p, Result = r });
                }
            return items;
        }

        const string CorrectionsHelp =
            "# One correction per line: file name | IMDb id (it is in the address of the movie's page)\r\n" +
            "# Example:\r\n# Some Movie (2010).mkv | tt1375666\r\n";

        public static void CreateCorrections()
        {
            Directory.CreateDirectory(Data.Dir);
            if (!File.Exists(Data.Corrections)) File.WriteAllText(Data.Corrections, CorrectionsHelp, new UTF8Encoding(true));
        }

        static Dictionary<string, int> Corrections()
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(Data.Corrections))
                foreach (string line in File.ReadAllLines(Data.Corrections))
                {
                    int bar = line.LastIndexOf('|'), id;
                    if (bar < 0 || line.StartsWith("#")) continue;
                    if (int.TryParse(line.Substring(bar + 1).Trim().TrimStart('t', 'T'), NumberStyles.None, CultureInfo.InvariantCulture, out id))
                        d[line.Substring(0, bar).Trim()] = id;
                }
            return d;
        }

        static string UnrecognisedFile { get { return Path.Combine(Data.Dir, "unrecognised.txt"); } }
        static HashSet<string> UnrecognisedNames()
        {
            return File.Exists(UnrecognisedFile)
                ? new HashSet<string>(File.ReadAllLines(UnrecognisedFile), StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        static Summary Write(List<Item> items, Dictionary<int, int> scores, List<string> folders)
        {
            var sum = new Summary { Files = items.Count };
            var lines = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var owner = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            // A folder that is missing (unplugged drive) keeps its ratings
            if (folders.Exists(delegate(string f) { return !Directory.Exists(f); }) && File.Exists(Data.Ratings))
                foreach (string l in File.ReadAllLines(Data.Ratings))
                {
                    int tab = l.IndexOf('\t');
                    if (tab > 0) lines[l.Substring(0, tab)] = l;
                }

            var unknown = new List<string>();
            var csv = new List<string>();
            string sep = CultureInfo.CurrentCulture.TextInfo.ListSeparator;      // what Excel expects here
            csv.Add(string.Join(sep, new[] { "File", "IMDb", "Metacritic", "Votes", "Title", "Year", "IMDb id", "Status", "Notes", "Folder" }));
            foreach (Item i in items)
            {
                string name = Path.GetFileName(i.Path);
                Movie m = i.Result.Movie;
                int meta = 0, other;
                if (m == null) { unknown.Add(name); sum.NotFound++; }
                else
                {
                    scores.TryGetValue(m.Id, out meta);
                    if (m.Rating > 0) sum.Rated++;
                    if (meta > 0) sum.WithMetascore++;
                    if (i.Result.Status == "check") sum.ToCheck++;
                }
                // The columns only know the file name: two different movies both called "movie.mkv" get no rating
                bool clash = owner.TryGetValue(name, out other) && other != (m == null ? 0 : m.Id);
                owner[name] = clash ? -1 : m == null ? 0 : m.Id;
                if (clash || m == null || (m.Rating == 0 && meta == 0)) lines.Remove(name);
                else
                {
                    lines[name] = name + "\t" + m.Rating + "\t" + m.Votes + "\t" + meta;
                    if (sum.Sample == null && m.Rating > 0) sum.Sample = i.Path;
                }
                string notes = i.Result.Notes;
                if (clash) notes = "same file name as another movie";
                else if (m != null && m.Rating == 0) notes = notes == "" ? "not rated yet" : notes + ", not rated yet";
                csv.Add(string.Join(sep, new[] {
                    Quote(name, sep), m == null || m.Rating == 0 ? "" : (m.Rating / 10.0).ToString("0.0", CultureInfo.CurrentCulture),
                    meta == 0 ? "" : meta.ToString(), m == null ? "" : m.Votes.ToString(), m == null ? "" : Quote(m.Title, sep),
                    m == null ? "" : m.Year.ToString(), m == null ? "" : m.ImdbId, i.Result.Status, Quote(notes, sep),
                    Quote(Path.GetDirectoryName(i.Path), sep) }));
            }
            Data.WriteAtomically(Data.Ratings, lines.Values);
            Data.WriteAtomically(UnrecognisedFile, unknown);
            try { File.WriteAllLines(Data.Results, csv, new UTF8Encoding(true)); }
            catch (IOException) { Data.WriteLog("results.csv is open in another program: not updated"); }
            return sum;
        }

        static string Quote(string s, string sep)
        {
            return s.Contains(sep) || s.Contains("\"") ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }
    }
}
