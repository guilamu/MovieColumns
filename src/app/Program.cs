// MovieColumns - IMDb and Metacritic columns for Windows Explorer
// Copyright (C) 2026 Guilamu
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("MovieColumns")]
[assembly: AssemblyDescription("IMDb and Metacritic columns for Windows Explorer")]
[assembly: AssemblyProduct("MovieColumns")]
[assembly: AssemblyCopyright("Copyright (C) 2026 Guilamu. GPL-3.0-or-later.")]
[assembly: AssemblyVersion(MovieColumns.Program.Version)]
[assembly: AssemblyFileVersion(MovieColumns.Program.Version)]

namespace MovieColumns
{
    static class Program
    {
        public const string Version = "1.0.0";
        public const string Site = "https://github.com/Guilamu/MovieColumns";
        internal static bool CheckIndexSize = true;

        [STAThread]
        static int Main(string[] args)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            string command = args.Length > 0 ? args[0] : "", value = args.Length > 1 ? args[1] : null;
            int data = Array.IndexOf(args, "--data");               // another data folder, for tests
            if (data >= 0 && data + 1 < args.Length) Data.Dir = Path.GetFullPath(args[data + 1]);
            switch (command)
            {
                case "--install-machine": return Setup.ElevatedInstall();
                case "--uninstall-machine": return Setup.ElevatedUninstall();
                case "--probe": return Setup.ProbeMain(value);
                case "--show": return Setup.ShowMain(value);
                case "--update":                                    // scheduled task
                    try { Updater.Run(delegate { }); return 0; }
                    catch (Exception e) { Data.WriteLog("Update failed: " + e); return 1; }
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (command == "--uninstall") { MainForm.Uninstall(null); return 0; }
            bool first;
            using (new Mutex(true, @"Local\MovieColumnsWindow", out first))
            {
                if (first) Application.Run(new MainForm());
                else MessageBox.Show("MovieColumns is already open.", "MovieColumns");
            }
            return 0;
        }
    }
}
