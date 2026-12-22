// MovieColumns - IMDb and Metacritic columns for Windows Explorer
// Copyright (C) 2026 Guilamu
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace MovieColumns
{
    /// <summary>Metascores from OMDb (https://www.omdbapi.com), with a local cache. Only IMDb ids are sent.</summary>
    static class Metascores
    {
        const int DailyLimit = 900;                                 // the free plan allows 1,000 requests a day

        class Entry { public int Score; public long Seen; }

        static string Ask(string key, string imdbId)
        {
            var req = (HttpWebRequest)WebRequest.Create("https://www.omdbapi.com/?i=" + imdbId + "&apikey=" + Uri.EscapeDataString(key));
            req.UserAgent = "MovieColumns/" + Program.Version;
            req.Timeout = req.ReadWriteTimeout = 20000;
            using (var resp = req.GetResponse())
            using (var r = new StreamReader(resp.GetResponseStream()))
                return r.ReadToEnd();
        }

        /// <summary>Null if the key works, otherwise what to tell the user.</summary>
        public static string CheckKey(string key)
        {
            try { return Ask(key, "tt0111161").Contains("\"Response\":\"True\"") ? null : "OMDb did not accept this key."; }
            catch (WebException e)
            {
                var r = e.Response as HttpWebResponse;
                return r != null && r.StatusCode == HttpStatusCode.Unauthorized
                    ? "OMDb refused this key. New keys must first be activated from the link in the e-mail OMDb sends; a key also stops working for the day after 1,000 requests."
                    : "OMDb cannot be reached: " + e.Message;
            }
        }

        public static Dictionary<int, int> Get(ICollection<Movie> movies, string key, Report report)
        {
            var cache = new Dictionary<int, Entry>();
            if (File.Exists(Data.Metascores))
                foreach (string line in File.ReadAllLines(Data.Metascores))
                {
                    string[] f = line.Split('\t');
                    int id, score; long seen;
                    if (f.Length == 3 && int.TryParse(f[0], out id) && int.TryParse(f[1], out score) && long.TryParse(f[2], out seen))
                        cache[id] = new Entry { Score = score, Seen = seen };
                }

            long now = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;
            int used = 0;
            foreach (Entry e in cache.Values) if (now - e.Seen < 86400) used++;

            var todo = new List<Movie>();
            foreach (Movie m in movies)
            {
                Entry e;
                bool recent = m.Year == 0 || m.Year >= DateTime.Now.Year - 1;
                if (!cache.TryGetValue(m.Id, out e) ||
                    now - e.Seen > 86400L * (e.Score == 0 ? (recent ? 3 : 90) : (recent ? 14 : 180))) todo.Add(m);
            }
            // new movies first, then the oldest answers
            todo.Sort(delegate(Movie a, Movie b)
            {
                Entry x, y;
                long sa = cache.TryGetValue(a.Id, out x) ? x.Seen : 0, sb = cache.TryGetValue(b.Id, out y) ? y.Seen : 0;
                return sa.CompareTo(sb);
            });
            int room = Math.Max(0, DailyLimit - used);
            if (todo.Count > room) todo.RemoveRange(room, todo.Count - room);

            if (!string.IsNullOrEmpty(key) && todo.Count > 0)
            {
                int done = 0, errors = 0;
                string lastError = "";
                ServicePointManager.DefaultConnectionLimit = Math.Max(4, ServicePointManager.DefaultConnectionLimit);
                Parallel.ForEach(todo, new ParallelOptions { MaxDegreeOfParallelism = 4 }, delegate(Movie m, ParallelLoopState state)
                {
                    if (errors >= 5) { state.Stop(); return; }       // key refused, limit reached, network down
                    try
                    {
                        string json = Ask(key, m.ImdbId);
                        if (json.Contains("\"Response\":\"True\"") || json.Contains("Incorrect IMDb ID") || json.Contains("not found"))
                        {
                            Match s = Regex.Match(json, "\"Metascore\":\"(\\d+)\"");
                            lock (cache) cache[m.Id] = new Entry { Seen = now, Score = s.Success ? int.Parse(s.Groups[1].Value, CultureInfo.InvariantCulture) : 0 };
                        }
                        else { Interlocked.Increment(ref errors); lastError = "unexpected answer"; }
                    }
                    catch (WebException e) { Interlocked.Increment(ref errors); lastError = e.Message; }
                    catch (IOException e) { Interlocked.Increment(ref errors); lastError = e.Message; }
                    int n = Interlocked.Increment(ref done);
                    if (n % 10 == 0) report(95 + 4 * n / todo.Count, "Metacritic scores (" + n + " of " + todo.Count + ")");
                });
                var lines = new List<string>();
                foreach (var e in cache) lines.Add(e.Key + "\t" + e.Value.Score + "\t" + e.Value.Seen);
                Data.WriteAtomically(Data.Metascores, lines);
                Data.WriteLog("Metacritic: " + done + " requests, " + errors + " errors " + lastError);
            }
            var result = new Dictionary<int, int>();
            foreach (var e in cache) if (e.Value.Score > 0) result[e.Key] = e.Value.Score;
            return result;
        }
    }
}
