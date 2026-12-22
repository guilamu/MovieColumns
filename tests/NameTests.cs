// Checks of the file name parser. Built and run by tests\run.ps1.
// Copyright (C) 2026 Guilamu
// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MovieColumns
{
    static class NameTests
    {
        static int failures;

        static void Name(string stem, string title, int year)
        {
            ParsedName p = Names.Parse(stem);
            Check(stem, p.Titles.Contains(title) && p.Year == year, string.Join(" | ", p.Titles.ToArray()) + " / " + p.Year);
        }

        static void Check(string what, bool ok, string got)
        {
            if (ok) return;
            failures++;
            Console.WriteLine("FAILED: " + what + "\n     got: " + got);
        }

        static int Main()
        {
            Name("Some.Movie.2010.1080p.BluRay.x264-GRP", "Some Movie", 2010);
            Name("Some Movie (2010)", "Some Movie", 2010);
            Name("Some Movie [2010, PG-13, 7.4]", "Some Movie", 2010);
            Name("Some_Movie_2010_720p", "Some Movie", 2010);
            Name("Some.Movie.2024.2024.1080p.WEB-DL", "Some Movie", 2024);
            Name("Some.Movie.VOSTFR.1985.1080p", "Some Movie", 1985);
            Name("Some.Movie.1080p.BluRay", "Some Movie", 0);
            Name("The.French.Dispatch.2021.1080p.WEB-DL", "The French Dispatch", 2021);
            Name("The Italian Job (1969)", "The Italian Job", 1969);
            Name("Madame.Web.2024.2160p", "Madame Web", 2024);
            Name("Mad.Max.1979.1080p", "Mad Max", 1979);
            Name("Some.Movie.FRENCH.1080p.WEB.H264", "Some Movie", 0);
            Name("Some.Movie.EXTENDED.2010.1080p", "Some Movie", 2010);
            Name("Some Movie Extended Cut (2010)", "Some Movie", 2010);
            Name("1917.2019.1080p", "1917", 2019);
            Name("2001.A.Space.Odyssey.1968.1080p", "2001 A Space Odyssey", 1968);
            Name("Blade.Runner.2049.2017.1080p", "Blade Runner 2049", 2017);
            Name("28 semaines plus tard (2007) 1080p (28 Weeks Later)", "28 Weeks Later", 2007);
            Name("Maman, j'ai raté l'avion (Home.Alone).1990.1080p", "Home Alone", 1990);
            Name("[GRP].Some.Movie.2010.1080p", "Some Movie", 2010);
            Name("Some Movie (2010) {edition-Director's Cut}", "Some Movie", 2010);
            Check("imdb id", Names.Parse("Some Movie (2010) {imdb-tt1375666}").ImdbId == 1375666, "");
            Check("imdb id in brackets", Names.Parse("Some Movie [tt0111161]").ImdbId == 111161, "");

            foreach (string e in new[] { "Show.S01E02.1080p.mkv", "Show - s1e2.mkv", "Show 1x02.mkv", "Show_S01E27.mkv" }) Check(e, Names.IsEpisode(e), "movie");
            foreach (string m in new[] { "Some.Movie.2010.1920x1080.mkv", "Some.Movie.2010.x264.mkv", "Se7en (1995).mkv" }) Check(m, !Names.IsEpisode(m), "episode");

            foreach (string[] k in new[] {
                new[] { "Spider-Man: Into the Spider-Verse", "Spider Man Into the Spider Verse" }, new[] { "Deadpool & Wolverine", "Deadpool and Wolverine" },
                new[] { "L'Âge de glace", "L Age de glace" }, new[] { "Amélie", "Amelie" }, new[] { "Straße", "Strasse" }, new[] { "千と千尋の神隠し", "千と千尋の神隠し" } })
                Check(k[0], Names.Key(k[0]) == Names.Key(k[1]) && Names.Key(k[0]) != "", Names.Key(k[0]) + " / " + Names.Key(k[1]));
            Check("and inside a word", Names.Key("Sandlot Land") == "sandlotland", Names.Key("Sandlot Land"));

            Console.WriteLine(failures == 0 ? "Names: OK" : failures + " failures");
            return failures == 0 ? 0 : 1;
        }
    }
}
