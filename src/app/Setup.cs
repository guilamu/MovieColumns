// MovieColumns - IMDb and Metacritic columns for Windows Explorer
// Copyright (C) 2026 Guilamu
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace MovieColumns
{
    class SetupException : Exception { public SetupException(string m) : base(m) { } }

    /// <summary>
    /// Installation in two halves. Machine (administrator): program files and declaration of the columns.
    /// Current user (no privileges): redirection of the video property handlers, nightly task.
    /// </summary>
    static class Setup
    {
        // Property handlers of Windows, wrapped by moviecolumns.dll (same list as in moviecolumns.cpp)
        static readonly string[] Handlers =
        {
            "{C591F150-4106-4141-B5C1-30B2101453BD}",               // .mkv .webm
            "{F81B1B56-7613-4EE4-BC05-1FAB5DE5C07E}",               // .mp4 .m4v .mov
            "{E2FB4720-F45F-4A3C-8CB2-2060E12425C3}",               // .avi
        };
        const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\MovieColumns";
        const string UserClasses = @"Software\Classes\CLSID\";

        public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MovieColumns");
        public static string Exe { get { return Path.Combine(Folder, "MovieColumns.exe"); } }
        static string Dll { get { return Path.Combine(Folder, "moviecolumns.dll"); } }
        static string Schema { get { return Path.Combine(Folder, "moviecolumns.propdesc"); } }
        static string Shortcut { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "MovieColumns.lnk"); } }
        static string TaskName { get { return "MovieColumns (" + Environment.UserName + ")"; } }

        [DllImport("propsys.dll", CharSet = CharSet.Unicode)] static extern int PSRegisterPropertySchema(string path);
        [DllImport("propsys.dll", CharSet = CharSet.Unicode)] static extern int PSUnregisterPropertySchema(string path);
        [DllImport("shell32.dll")] static extern void SHChangeNotify(int ev, uint flags, IntPtr a, IntPtr b);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool MoveFileEx(string from, string to, int flags);

        public static bool MachineReady
        {
            get
            {
                if (!File.Exists(Dll) || !File.Exists(Schema) || !File.Exists(Exe)) return false;
                return FileVersionInfo.GetVersionInfo(Exe).FileVersion == FileVersionInfo.GetVersionInfo(Assembly.GetExecutingAssembly().Location).FileVersion;
            }
        }
        public static bool UserReady { get { return IsOurs(Override(Handlers[0])); } }

        static string Override(string clsid)
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(UserClasses + clsid + @"\InProcServer32"))
                return k == null ? null : k.GetValue("") as string;
        }
        static bool IsOurs(string path)
        {
            return path != null && string.Equals(Path.GetFileName(path), "moviecolumns.dll", StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------ machine, elevated

        /// <summary>Restarts this program as administrator for one operation. Returns its exit code.</summary>
        static int Elevate(string argument)
        {
            var info = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, argument) { UseShellExecute = true, Verb = "runas" };
            try
            {
                using (Process p = Process.Start(info)) { p.WaitForExit(); return p.ExitCode; }
            }
            catch (Win32Exception e)
            {
                if (e.NativeErrorCode == 1223) throw new SetupException("Administrator approval is needed to install or remove the columns.");
                throw;
            }
        }

        public static void InstallMachine()
        {
            int rc = Elevate("--install-machine");
            if (rc != 0) throw new SetupException("Windows refused the installation (error 0x" + rc.ToString("X8") + ").");
        }

        public static int ElevatedInstall()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                foreach (string old in Directory.GetFiles(Folder, "*.old")) try { File.Delete(old); } catch (UnauthorizedAccessException) { } catch (IOException) { }
                string self = Assembly.GetExecutingAssembly().Location;
                if (!string.Equals(self, Exe, StringComparison.OrdinalIgnoreCase)) { MakeRoom(Exe); File.Copy(self, Exe); }
                MakeRoom(Dll); Extract("moviecolumns.dll", Dll);
                if (File.Exists(Schema)) PSUnregisterPropertySchema(Schema);
                MakeRoom(Schema); Extract("moviecolumns.propdesc", Schema);
                int hr = PSRegisterPropertySchema(Schema);
                if (hr != 0) { ElevatedUninstall(); return hr; }

                using (RegistryKey k = Registry.LocalMachine.CreateSubKey(UninstallKey))
                {
                    k.SetValue("DisplayName", "MovieColumns");
                    k.SetValue("DisplayVersion", Program.Version);
                    k.SetValue("Publisher", "Guilamu");
                    k.SetValue("DisplayIcon", Exe);
                    k.SetValue("InstallLocation", Folder);
                    k.SetValue("UninstallString", "\"" + Exe + "\" --uninstall");
                    k.SetValue("URLInfoAbout", Program.Site);
                    k.SetValue("EstimatedSize", 1000, RegistryValueKind.DWord);
                    k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                }
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                dynamic link = shell.CreateShortcut(Shortcut);
                link.TargetPath = Exe;
                link.Description = "IMDb and Metacritic columns for Windows Explorer";
                link.Save();
                return 0;
            }
            catch (Exception e) { return Marshal.GetHRForException(e); }
        }

        static void Extract(string resource, string path)
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
            using (var f = new FileStream(path, FileMode.CreateNew)) s.CopyTo(f);
        }

        /// <summary>Removes a file; one that is in use can still be renamed, and goes at the next restart.</summary>
        static void MakeRoom(string path)
        {
            if (!File.Exists(path)) return;
            try { File.Delete(path); }
            catch (Exception e)
            {
                if (!(e is IOException) && !(e is UnauthorizedAccessException)) throw;
                string old = path + "." + Guid.NewGuid().ToString("N") + ".old";
                File.Move(path, old);
                MoveFileEx(old, null, 4);
            }
        }

        public static int ElevatedUninstall()
        {
            try
            {
                if (File.Exists(Schema)) PSUnregisterPropertySchema(Schema);
                // Other signed-in accounts must not keep pointing to a DLL that is about to go
                foreach (string sid in Registry.Users.GetSubKeyNames())
                    try { RemoveOverrides(Registry.Users, sid + @"\" + UserClasses); }
                    catch (SecurityException) { }
                    catch (UnauthorizedAccessException) { }
                Registry.LocalMachine.DeleteSubKey(UninstallKey, false);
                if (File.Exists(Shortcut)) File.Delete(Shortcut);
                if (Directory.Exists(Folder))
                {
                    foreach (string f in Directory.GetFiles(Folder)) if (!f.EndsWith(".old")) MakeRoom(f);
                    MoveFileEx(Folder, null, 4);                    // at the next restart, if something was in use
                    try { Directory.Delete(Folder); } catch (IOException) { }
                }
                SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
                return 0;
            }
            catch (Exception e) { return Marshal.GetHRForException(e); }
        }

        // ------------------------------------------------------------ current user

        static void RemoveOverrides(RegistryKey root, string classes)
        {
            foreach (string id in Handlers)
            {
                string path;
                using (RegistryKey k = root.OpenSubKey(classes + id + @"\InProcServer32")) path = k == null ? null : k.GetValue("") as string;
                if (IsOurs(path)) root.DeleteSubKeyTree(classes + id, false);
            }
        }

        static void AddOverrides()
        {
            foreach (string id in Handlers)
                using (RegistryKey original = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Classes\CLSID\" + id))
                {
                    if (original == null) continue;                 // this Windows has no handler for that format
                    using (RegistryKey k = Registry.CurrentUser.CreateSubKey(UserClasses + id))
                    {
                        foreach (string name in original.GetValueNames()) k.SetValue(name, original.GetValue(name), original.GetValueKind(name));
                        k.SetValue("", "MovieColumns, wrapping " + original.GetValue(""));
                        using (RegistryKey server = k.CreateSubKey("InProcServer32"))
                        {
                            server.SetValue("ThreadingModel", "Both");
                            server.SetValue("", Dll);
                        }
                    }
                }
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        }

        /// <summary>Turns the columns on, then reads a file the way Explorer does. Undone if anything looks wrong.</summary>
        public static void InstallUser(string sample)
        {
            foreach (string id in Handlers)
            {
                string other = Override(id);
                if (other != null && !IsOurs(other))
                    throw new SetupException("Another program already replaces a video property handler for this account:\n" + other + "\nRemove it first.");
            }
            RemoveOverrides(Registry.CurrentUser, UserClasses);
            ProbeResult before = sample == null ? null : Probe(sample);
            try
            {
                AddOverrides();
                if (sample != null)
                {
                    ProbeResult after = Probe(sample);
                    Data.WriteLog("Check on " + Path.GetFileName(sample) + ": before " + before + ", after " + after);
                    if (after.Length != before.Length) throw new SetupException("The Length column would no longer be right. Everything was put back as it was.");
                    if (!after.Columns) throw new SetupException("Windows does not recognise the new columns. Everything was put back as it was.");
                    if (after.Rating <= 0) throw new SetupException("Windows does not read the ratings. Everything was put back as it was.");
                }
                CreateTask();
            }
            catch
            {
                RemoveOverrides(Registry.CurrentUser, UserClasses);
                throw;
            }
        }

        class ProbeResult
        {
            public ulong Length; public double Rating; public bool Columns;
            public override string ToString() { return string.Format(CultureInfo.InvariantCulture, "[length {0}, rating {1:0.0}, columns {2}]", Length, Rating, Columns); }
        }

        [DllImport("moviecolumns.dll", CharSet = CharSet.Unicode)]
        static extern int ProbeFile(string file, out ulong length, out double rating, out bool schema);
        [DllImport("moviecolumns.dll", CharSet = CharSet.Unicode)]
        static extern int ShowColumns(string folder, out IntPtr window);

        /// <summary>--probe: runs in a fresh process, from the installation folder.</summary>
        public static int ProbeMain(string file)
        {
            ulong length; double rating; bool columns;
            int hr = ProbeFile(file, out length, out rating, out columns);
            Console.Out.Write(string.Format(CultureInfo.InvariantCulture, "{0}|{1}|{2}", length, rating, columns ? 1 : 0));
            return hr;
        }

        static ProbeResult Probe(string file)
        {
            var info = new ProcessStartInfo(Exe, "--probe " + Quote(file)) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
            using (Process p = Process.Start(info))
            {
                string[] f = p.StandardOutput.ReadToEnd().Split('|');
                p.WaitForExit();
                if (p.ExitCode != 0 || f.Length != 3) throw new SetupException("The check could not run (0x" + p.ExitCode.ToString("X8") + "). Everything was put back as it was.");
                return new ProbeResult { Length = ulong.Parse(f[0], CultureInfo.InvariantCulture), Rating = double.Parse(f[1], CultureInfo.InvariantCulture), Columns = f[2] == "1" };
            }
        }

        internal static string Quote(string path) { return "\"" + path + (path.EndsWith("\\") ? "\\" : "") + "\""; }

        static int Schtasks(string arguments)
        {
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), arguments)
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
            using (Process p = Process.Start(info))
            {
                p.OutputDataReceived += delegate { };
                p.BeginOutputReadLine();
                string error = p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0) Data.WriteLog("schtasks: " + error.Trim());
                return p.ExitCode;
            }
        }

        static void CreateTask()
        {
            // Between 3:00 and 5:59, different on each computer: not everybody at the same time on the IMDb server
            int minute = new Random().Next(180);
            string start = "2026-01-01T0" + (3 + minute / 60) + ":" + (minute % 60).ToString("00") + ":00";
            string xml = "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
                "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">" +
                "<RegistrationInfo><Description>Refreshes the movie ratings shown in Explorer.</Description></RegistrationInfo>" +
                "<Triggers><CalendarTrigger><StartBoundary>" + start + "</StartBoundary><ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay></CalendarTrigger></Triggers>" +
                "<Principals><Principal id=\"Author\"><UserId>" + SecurityElement.Escape(System.Security.Principal.WindowsIdentity.GetCurrent().User.Value) +
                "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>" +
                "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>" +
                "<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><StartWhenAvailable>true</StartWhenAvailable>" +
                "<RunOnlyIfNetworkAvailable>true</RunOnlyIfNetworkAvailable><ExecutionTimeLimit>PT2H</ExecutionTimeLimit><Priority>7</Priority></Settings>" +
                "<Actions Context=\"Author\"><Exec><Command>" + SecurityElement.Escape(Exe) + "</Command><Arguments>--update</Arguments></Exec></Actions></Task>";
            string file = Path.Combine(Path.GetTempPath(), "MovieColumns-" + Guid.NewGuid().ToString("N") + ".xml");
            File.WriteAllText(file, xml, Encoding.Unicode);
            try
            {
                if (Schtasks("/Create /F /TN \"" + TaskName + "\" /XML \"" + file + "\"") != 0)
                    throw new SetupException("The nightly update could not be scheduled; see log.txt.");
            }
            finally { File.Delete(file); }
        }

        public static void Uninstall(bool deleteData)
        {
            RemoveOverrides(Registry.CurrentUser, UserClasses);
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
            Schtasks("/Delete /F /TN \"" + TaskName + "\"");
            int rc = Elevate("--uninstall-machine");
            if (rc != 0) throw new SetupException("The columns are off, but some files could not be removed (error 0x" + rc.ToString("X8") + ").");
            if (deleteData && Directory.Exists(Data.Dir)) Directory.Delete(Data.Dir, true);
        }

        // ------------------------------------------------------------ Explorer

        /// <summary>Closes the folder windows properly (so that they save their layout), restarts Explorer, reopens them.</summary>
        public static void RestartExplorer()
        {
            var open = new List<string>();
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                dynamic windows = shell.Windows();
                for (int i = windows.Count - 1; i >= 0; i--)
                {
                    dynamic w = windows.Item(i);
                    if (w == null) continue;
                    string path = null;
                    try { path = w.Document.Folder.Self.Path; } catch (Exception) { }
                    if (path != null && (path.StartsWith("::") || Directory.Exists(path))) open.Add(path);
                    try { w.Quit(); } catch (Exception) { }
                }
            }
            catch (Exception e) { Data.WriteLog("Folder windows: " + e.Message); }
            Thread.Sleep(1000);

            int session = Process.GetCurrentProcess().SessionId;
            foreach (Process p in Process.GetProcessesByName("explorer"))
                if (p.SessionId == session) try { p.Kill(); p.WaitForExit(5000); } catch (Win32Exception) { } catch (InvalidOperationException) { }
            bool back = false;
            for (int i = 0; i < 20 && !back; i++)                   // Windows normally restarts it by itself
            {
                Thread.Sleep(500);
                foreach (Process p in Process.GetProcessesByName("explorer")) if (p.SessionId == session) back = true;
            }
            if (!back) Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
            Thread.Sleep(3000);
            foreach (string path in open) OpenFolder(path.StartsWith("::") ? "shell:" + path : path);   // "::{...}" = This PC, Recycle Bin...
        }

        static void OpenFolder(string path)
        {
            Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), Quote(path));
        }

        /// <summary>--show: opens a folder and adds the two columns next to the name.</summary>
        public static int ShowMain(string folder)
        {
            IntPtr window;
            int hr = ShowColumns(folder, out window);
            if (hr == 1) OpenFolder(folder);
            for (int i = 0; i < 40 && hr == 1; i++) { Thread.Sleep(500); hr = ShowColumns(folder, out window); }
            return hr;
        }

        public static void Show(string folder)
        {
            using (Process p = Process.Start(new ProcessStartInfo(Exe, "--show " + Quote(folder)) { UseShellExecute = false }))
            {
                p.WaitForExit(30000);
                if (p.HasExited && p.ExitCode != 0) Data.WriteLog("Columns not added to " + folder + ": 0x" + p.ExitCode.ToString("X8"));
            }
        }
    }
}
