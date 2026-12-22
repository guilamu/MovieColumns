// MovieColumns - IMDb and Metacritic columns for Windows Explorer
// Copyright (C) 2026 Guilamu
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MovieColumns
{
    /// <summary>What a file name says about the movie.</summary>
    class ParsedName
    {
        public List<string> Titles = new List<string>();     // most likely first
        public int Year;                                     // 0 = unknown
        public int ImdbId;                                   // from names such as "Movie (2010) {imdb-tt1375666}"
    }

    static class Names
    {
        /// <summary>Comparison key: no accents, punctuation, spaces, nor "and"/"et"/"&amp;".</summary>
        public static string Key(string s)
        {
            bool ascii = true;
            foreach (char c in s) if (c > 127) { ascii = false; break; }
            if (!ascii)
                s = s.Replace("œ", "oe").Replace("Œ", "oe").Replace("æ", "ae").Replace("Æ", "ae").Replace("ß", "ss")
                     .Normalize(NormalizationForm.FormKD);
            var key = new StringBuilder(s.Length);
            int word = 0;
            for (int i = 0; i <= s.Length; i++)
            {
                char c = i < s.Length ? s[i] : ' ';
                if (c == '\'' || c == '’' || c == '`' || c == '´' || (c >= 0x300 && c <= 0x36F)) continue;
                if (IsWordChar(c)) { key.Append(char.ToLowerInvariant(c)); continue; }
                int n = key.Length - word;
                if ((n == 3 && key[word] == 'a' && key[word + 1] == 'n' && key[word + 2] == 'd') ||
                    (n == 2 && key[word] == 'e' && key[word + 1] == 't')) key.Length = word;
                word = key.Length;
            }
            return key.ToString();
        }

        static bool IsWordChar(char c)
        {
            if (c < 128) return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
            if (char.IsLetterOrDigit(c) || char.IsSurrogate(c)) return true;
            var cat = CharUnicodeInfo.GetUnicodeCategory(c);        // vowel signs of Indic scripts, etc.
            return cat == UnicodeCategory.NonSpacingMark || cat == UnicodeCategory.SpacingCombiningMark;
        }

        const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;

        // Never part of a title: the title ends here at the latest
        static readonly Regex Technical = new Regex(@"^(\d{3,4}[pi]|4k|uhd|multi|vf[fiq2]|vof|vovf|vost\w*|subfrench|truefrench|" +
            @"blu-?ray|bd-?rip|br-?rip|dvd-?rip|hd-?rip|hdtv|web-?dl|web-?rip|hdlight|remux|[xh]\.?26[45]|hevc|avc|av1|xvid|divx|" +
            @"\d{1,2}-?bits?|hdr\d*|repack|amzn|dsnp|atvp|hmax|pcok|e?ac3|dts\S*|truehd|aac\S*|ddp?\d\S*)(-\S+)?$", Opt);
        // Usually not part of a title, but "The French Dispatch" and "Madame Web" exist
        static readonly Regex Ambiguous = new Regex(@"^(french|english|german|spanish|italian|dubbed|subbed|dual|vo|vf|web|nf|max|doc|proper|" +
            @"criterion|remastered|restored|extended|unrated|uncut|limited|internal|imax|theatrical|edition|cut|dvd|bd|ts|cam)$", Opt);
        static readonly Regex YearWord = new Regex(@"^(19[1-9]\d|20[0-4]\d)$", Opt);
        static readonly Regex Parentheses = new Regex(@"\(([^()]*[^\W\d_][^()]*)\)", Opt);
        static readonly Regex YearInBrackets = new Regex(@"[\[(]((?:19|20)\d\d)[^\])]*[\])]", Opt);
        static readonly Regex Brackets = new Regex(@"\[[^\]]*\]|\{[^}]*\}", Opt);
        static readonly Regex Edition = new Regex(@"( version (restaur|longue|int[eé]gr)\w*| (extended|director'?s|theatrical|final) (cut|edition))$", Opt);
        static readonly Regex Id = new Regex(@"(?<![a-z0-9])tt(\d{7,9})(?!\d)", Opt);
        static readonly Regex Episode = new Regex(@"(?<![a-z0-9])(s\d{1,2}[ ._-]?e\d{1,3}(?!\d)|\d{1,2}x\d{2}(?![\da-z]))", Opt);

        public static bool IsEpisode(string fileName) { return Episode.IsMatch(fileName); }

        public static ParsedName Parse(string stem)
        {
            var r = new ParsedName();
            Match id = Id.Match(stem);
            if (id.Success) r.ImdbId = int.Parse(id.Groups[1].Value, CultureInfo.InvariantCulture);

            var others = new List<string>();                       // "28 semaines plus tard (28 Weeks Later)"
            stem = Parentheses.Replace(stem, delegate(Match m)
            {
                if (YearInBrackets.IsMatch(m.Value)) return m.Value;
                others.Add(Regex.Replace(m.Groups[1].Value, @"[\s._]+", " ").Trim());
                return " ";
            });
            stem = YearInBrackets.Replace(stem, " $1 ");
            stem = Brackets.Replace(stem, " ");

            var words = new List<string>();
            foreach (string w in Regex.Split(stem, @"[\s._]+"))
            {
                string t = w.Trim('(', ')');
                if (t != "" && t != "-") words.Add(t);
            }
            int cut = words.Count, soft = words.Count, year = -1;
            for (int i = words.Count - 1; i > 0; i--)
            {
                if (Technical.IsMatch(words[i])) cut = i;
                if (Ambiguous.IsMatch(words[i])) soft = i;
            }
            for (int i = 1; i < cut; i++) if (YearWord.IsMatch(words[i])) year = i;

            if (year > 0)
            {
                r.Year = int.Parse(words[year], CultureInfo.InvariantCulture);
                Add(r, words, year);
                if (year > 1 && words[year - 1] == words[year]) Add(r, words, year - 1);       // "Movie 2024 2024"
                int end = year;
                while (end > 1 && Ambiguous.IsMatch(words[end - 1])) end--;
                Add(r, words, end);
            }
            else
            {
                for (int i = cut; i < words.Count && r.Year == 0; i++)
                    if (YearWord.IsMatch(words[i])) r.Year = int.Parse(words[i], CultureInfo.InvariantCulture);
                Add(r, words, cut);
                Add(r, words, Math.Min(cut, soft));
            }
            foreach (string o in others) if (!r.Titles.Contains(o)) r.Titles.Add(o);
            return r;
        }

        static void Add(ParsedName r, List<string> words, int count)
        {
            string t = Edition.Replace(string.Join(" ", words.GetRange(0, count).ToArray()), "");
            if (t != "" && !r.Titles.Contains(t)) r.Titles.Add(t);
        }
    }
}
