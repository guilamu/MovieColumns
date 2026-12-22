// MovieColumns - IMDb and Metacritic columns for Windows Explorer
// Copyright (C) 2026 Guilamu
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;

namespace MovieColumns
{
    class Movie
    {
        public int Id, Year, Minutes, Rating, Votes;                // Rating x 10, 0 = not rated
        public bool Feature;
        public string Title;
        public string ImdbId { get { return "tt" + Id.ToString("D7"); } }
    }

    class MatchResult
    {
        public Movie Movie;
        public string Status, Notes = "";                           // sure, check, corrected, not found
    }

    /// <summary>Finds the movie behind a file name, using the title, the year and the actual length of the video.</summary>
    sealed class Matcher : IDisposable
    {
        const string Columns = "t.id, t.type, t.title, t.year, t.mins, t.rating, t.votes";
        readonly Database db = new Database(Data.Index, false);
        readonly Dictionary<int, List<Named>> years = new Dictionary<int, List<Named>>();
        readonly Statement byKey, byId;

        class Named { public string Key; public bool Main; public Movie Movie; }
        class Scored { public double Score; public Movie Movie; }

        public Matcher()
        {
            byKey = db.Prepare("SELECT " + Columns + ", n.main FROM n JOIN t ON t.id=n.id WHERE n.key=?");
            byId = db.Prepare("SELECT " + Columns + " FROM t WHERE t.id=?");
        }

        public void Dispose() { byKey.Dispose(); byId.Dispose(); db.Dispose(); }

        static Movie Read(Statement s)
        {
            return new Movie { Id = (int)s.Int(0), Feature = s.Int(1) == 1, Title = s.Text(2), Year = (int)s.Int(3),
                               Minutes = (int)s.Int(4), Rating = (int)s.Int(5), Votes = (int)s.Int(6) };
        }

        public Movie Get(int id)
        {
            byId.Bind(1, id);
            Movie m = byId.Step() ? Read(byId) : null;
            byId.Reset();
            return m;
        }

        static double? Score(Movie m, bool main, int year, double minutes)
        {
            double s = main ? 10 : 5;
            if (year > 0)
            {
                int d = Math.Abs(m.Year - year);
                if (d > 2) return null;
                s += d == 0 ? 30 : d == 1 ? 20 : 5;
            }
            if (minutes > 0 && m.Minutes > 0)
            {
                double d = Math.Abs(minutes - m.Minutes);
                s += d <= 2.5 ? 30 : d <= 5 ? 20 : d <= 10 ? 5 : d <= 20 ? -5 : -30;
            }
            return s + 6 * Math.Log10(m.Votes + 1) + (m.Feature ? 5 : 0);
        }

        static void Keep(Dictionary<int, Scored> best, Movie m, double score)
        {
            Scored old;
            if (!best.TryGetValue(m.Id, out old) || old.Score < score) best[m.Id] = new Scored { Score = score, Movie = m };
        }

        static List<Scored> Sort(Dictionary<int, Scored> best)
        {
            var l = new List<Scored>(best.Values);
            l.Sort(delegate(Scored a, Scored b) { return b.Score.CompareTo(a.Score); });
            return l;
        }

        List<Scored> Exact(string title, int year, double minutes)
        {
            var best = new Dictionary<int, Scored>();
            string key = Names.Key(title);
            if (key == "") return new List<Scored>();
            byKey.Bind(1, key);
            while (byKey.Step())
            {
                Movie m = Read(byKey);
                double? s = Score(m, byKey.Int(7) == 1, year, minutes);
                if (s != null) Keep(best, m, s.Value);
            }
            byKey.Reset();
            return Sort(best);
        }

        /// <summary>Two titles in one name ("Vice-Versa Inside Out 2"): start or end of it, if year and length agree.</summary>
        List<Scored> Partial(string title, int year, double minutes)
        {
            var best = new Dictionary<int, Scored>();
            string[] w = title.Replace('-', ' ').Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (year == 0 || minutes == 0) return new List<Scored>();
            for (int i = 1; i < w.Length - 1; i++)
                foreach (string part in new[] { string.Join(" ", w, i, w.Length - i), string.Join(" ", w, 0, w.Length - i) })
                    foreach (Scored s in Exact(part, year, minutes))
                        if (s.Movie.Minutes > 0 && Math.Abs(s.Movie.Minutes - minutes) <= 5 && Math.Abs(s.Movie.Year - year) <= 1)
                            Keep(best, s.Movie, s.Score);
            return Sort(best);
        }

        /// <summary>Similar title, same year (+/- 1) and matching length.</summary>
        List<Scored> Fuzzy(string title, int year, double minutes)
        {
            var best = new Dictionary<int, Scored>();
            string k = Names.Key(title);
            if (year == 0 || minutes == 0 || k == "") return new List<Scored>();
            for (int y = year - 1; y <= year + 1; y++)
                foreach (Named n in OfYear(y))
                {
                    if (n.Movie.Minutes == 0 || Math.Abs(n.Movie.Minutes - minutes) > 6) continue;
                    int min = Math.Min(n.Key.Length, k.Length), max = Math.Max(n.Key.Length, k.Length);
                    double ratio;
                    if (min >= 6 && (n.Key.Contains(k) || k.Contains(n.Key))) ratio = 0.8 + 0.2 * min / max;
                    else if (2.0 * min / (min + max) < 0.8 || (ratio = Similarity(n.Key, k)) < 0.8) continue;
                    double? s = Score(n.Movie, n.Main, year, minutes);
                    if (s != null) Keep(best, n.Movie, s.Value + 60 * (ratio - 1));
                }
            return Sort(best);
        }

        List<Named> OfYear(int year)
        {
            List<Named> l;
            if (years.TryGetValue(year, out l)) return l;
            years[year] = l = new List<Named>();
            using (var s = db.Prepare("SELECT " + Columns + ", n.main, n.key FROM t JOIN n ON n.id=t.id WHERE t.year=? AND t.votes>=20"))
            {
                s.Bind(1, year);
                while (s.Step()) l.Add(new Named { Movie = Read(s), Main = s.Int(7) == 1, Key = s.Text(8) });
            }
            return l;
        }

        /// <summary>2 x longest common subsequence / total length: 1 = identical.</summary>
        internal static double Similarity(string a, string b)
        {
            var row = new int[b.Length + 1];
            for (int i = 0; i < a.Length; i++)
            {
                int diagonal = 0;
                for (int j = 1; j <= b.Length; j++)
                {
                    int up = row[j];
                    row[j] = a[i] == b[j - 1] ? diagonal + 1 : Math.Max(up, row[j - 1]);
                    diagonal = up;
                }
            }
            return 2.0 * row[b.Length] / (a.Length + b.Length);
        }

        public MatchResult Find(string path)
        {
            ParsedName name = Names.Parse(Path.GetFileNameWithoutExtension(path));
            if (name.ImdbId > 0)
            {
                Movie m = Get(name.ImdbId);
                if (m != null) return new MatchResult { Movie = m, Status = "sure", Notes = "IMDb id in the name" };
            }
            return Find(name, MediaFile.Minutes(path));
        }

        internal MatchResult Find(ParsedName name, double minutes)
        {
            var res = new List<Scored>();
            bool exact = true;
            foreach (string t in name.Titles) if ((res = Exact(t, name.Year, minutes)).Count > 0) break;
            if (res.Count == 0)
            {
                exact = false;
                foreach (string t in name.Titles)
                {
                    if ((res = Partial(t, name.Year, minutes)).Count > 0) break;
                    if ((res = Fuzzy(t, name.Year, minutes)).Count > 0) break;
                }
            }
            if (res.Count == 0 && minutes > 0)                      // wrong year: exact title and same length
                foreach (string t in name.Titles)
                {
                    foreach (Scored s in Exact(t, 0, minutes))
                        if (s.Movie.Minutes > 0 && Math.Abs(s.Movie.Minutes - minutes) <= 3 && s.Movie.Votes >= 100) res.Add(s);
                    if (res.Count > 0) break;
                }
            if (res.Count == 0) return new MatchResult { Status = "not found" };

            Movie best = res[0].Movie;
            var why = new List<string>();
            bool doubt = !exact;
            if (!exact) why.Add("similar title");
            if (name.Year == 0) { why.Add("no year in the name"); doubt = true; }
            else if (best.Year != name.Year) why.Add("year is " + best.Year);
            if (minutes > 0 && best.Minutes > 0 && Math.Abs(minutes - best.Minutes) > 10)
            {
                why.Add("length is " + Math.Round(minutes) + " min, expected " + best.Minutes);
                doubt = true;
            }
            if (res.Count > 1 && res[0].Score - res[1].Score < 12)
            {
                why.Add("could also be " + res[1].Movie.ImdbId + " (" + res[1].Movie.Year + ")");
                doubt = true;
            }
            return new MatchResult { Movie = best, Status = doubt ? "check" : "sure", Notes = string.Join(", ", why.ToArray()) };
        }
    }
}
