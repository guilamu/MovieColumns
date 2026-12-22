// MovieColumns - IMDb and Metacritic columns for Windows Explorer
// Copyright (C) 2026 Guilamu
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace MovieColumns
{
    /// <summary>The only window: installer the first time, settings afterwards.</summary>
    class MainForm : Form
    {
        readonly ListBox folders = new ListBox();
        readonly TextBox key = new TextBox();
        readonly Button add = new Button(), remove = new Button(), main = new Button(), show = new Button();
        readonly ProgressBar bar = new ProgressBar();
        readonly Label intro = new Label(), status = new Label();
        readonly LinkLabel getKey = new LinkLabel(), results = new LinkLabel(), corrections = new LinkLabel(), uninstall = new LinkLabel();
        bool busy;

        public MainForm()
        {
            Text = "MovieColumns " + Program.Version;
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Font;
            Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(520, 500);
            ClientSize = new Size(580, 490);

            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(14) };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Controls.Add(grid);

            intro.AutoSize = true;
            intro.Margin = new Padding(3, 0, 3, 12);
            Row(grid, intro, null, false);

            Row(grid, new Label { Text = "&Movie folders (subfolders are included)", AutoSize = true }, null, false);
            folders.Dock = DockStyle.Fill;
            folders.IntegralHeight = false;
            folders.HorizontalScrollbar = true;
            folders.SelectedIndexChanged += delegate { Refresh(null); };
            var side = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Margin = Padding.Empty };
            Prepare(add, "&Add...", AddFolder);
            Prepare(remove, "&Remove", delegate { folders.Items.RemoveAt(folders.SelectedIndex); Refresh(null); });
            side.Controls.Add(add);
            side.Controls.Add(remove);
            Row(grid, folders, side, true);

            Row(grid, new Label { Text = "OMDb &key for the Metacritic column (optional)", AutoSize = true, Margin = new Padding(3, 12, 3, 0) }, null, false);
            key.Dock = DockStyle.Fill;
            Link(getKey, "Get a free key", delegate { Open("https://www.omdbapi.com/apikey.aspx"); });
            getKey.Anchor = AnchorStyles.Left;
            Row(grid, key, getKey, false);

            bar.Dock = DockStyle.Fill;
            bar.Margin = new Padding(3, 16, 3, 3);
            Row(grid, bar, null, false);
            status.AutoSize = true;
            status.MinimumSize = new Size(0, 34);
            Row(grid, status, null, false);

            var links = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty, Anchor = AnchorStyles.Left };
            Link(results, "Recognised movies", delegate { Open(Data.Results); });
            Link(corrections, "Fix a match", delegate { Updater.CreateCorrections(); Open(Data.Corrections); });
            Link(uninstall, "Uninstall", delegate { Uninstall(this); });
            links.Controls.AddRange(new Control[] { results, corrections, uninstall });
            Row(grid, links, null, false);
            var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 10, 0, 0), Anchor = AnchorStyles.Right };
            Prepare(show, "&Show the columns", ShowColumns);
            Prepare(main, "", Start);
            buttons.Controls.Add(show);
            buttons.Controls.Add(main);
            AcceptButton = main;
            Row(grid, buttons, null, false);    // both on rows of their own: next to each other they do not fit

            Settings s = Settings.Load();
            foreach (string f in s.Folders) folders.Items.Add(f);
            if (folders.Items.Count == 0 && !Setup.UserReady)
            {
                string videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
                if (Directory.Exists(videos)) foreach (string v in Updater.Videos(videos)) { folders.Items.Add(videos); break; }
            }
            key.Text = s.OmdbKey;
            Refresh("");
        }

        static void Row(TableLayoutPanel grid, Control left, Control right, bool grow)
        {
            grid.RowStyles.Add(grow ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            int row = grid.RowStyles.Count - 1;
            grid.RowCount = row + 1;
            grid.Controls.Add(left, 0, row);
            if (right == null) grid.SetColumnSpan(left, 2); else grid.Controls.Add(right, 1, row);
            left.TabIndex = row * 2;
            if (right != null) right.TabIndex = row * 2 + 1;
        }

        static void Prepare(Button b, string text, Action click)
        {
            b.Text = text;
            b.AutoSize = true;
            b.MinimumSize = new Size(90, 28);
            b.Click += delegate { click(); };
        }

        static void Link(LinkLabel l, string text, Action click)
        {
            l.Text = text;
            l.AutoSize = true;
            l.Margin = new Padding(3, 8, 10, 3);
            l.LinkClicked += delegate { click(); };
        }

        static void Open(string target)
        {
            try { Process.Start(target); }
            catch (Win32Exception e) { MessageBox.Show(target + "\n\n" + e.Message, "MovieColumns"); }
        }

        void Refresh(string message)
        {
            bool installed = Setup.UserReady && Setup.MachineReady;
            intro.Text = installed ? "The IMDb and Metacritic columns are on. Ratings are refreshed every night."
                                   : "Adds IMDb and Metacritic columns to Windows Explorer for your movie files.";
            main.Text = installed ? "&Save and update" : "&Install";
            main.Enabled = !busy && folders.Items.Count > 0;
            add.Enabled = key.Enabled = folders.Enabled = !busy;
            remove.Enabled = !busy && folders.SelectedIndex >= 0;
            show.Visible = uninstall.Visible = installed;
            show.Enabled = uninstall.Enabled = !busy;
            results.Visible = File.Exists(Data.Results);
            corrections.Visible = installed;
            if (message != null)
                status.Text = message != "" ? message : folders.Items.Count == 0 ? "Add the folder where you keep your movies."
                    : installed ? "" : "The first installation downloads about 750 MB from IMDb. It takes a few minutes.";
        }

        void AddFolder()
        {
            using (var d = new FolderBrowserDialog { Description = "Choose a folder that contains movies", ShowNewFolderButton = false })
                if (d.ShowDialog(this) == DialogResult.OK && !folders.Items.Contains(d.SelectedPath)) folders.Items.Add(d.SelectedPath);
            Refresh("");
        }

        void Report(int percent, string text)
        {
            if (IsDisposed) return;
            BeginInvoke((Action)delegate
            {
                bar.Value = Math.Max(0, Math.Min(100, percent));
                status.Text = text + "...";
            });
        }

        void Start()
        {
            string k = key.Text.Trim();
            Settings s = Settings.Load();
            bool newKey = k != "" && k != s.OmdbKey, firstTime = !Setup.UserReady || !Setup.MachineReady;
            s.OmdbKey = k;
            s.Folders.Clear();
            foreach (string f in folders.Items) s.Folders.Add(f);
            s.Save();
            Work(delegate
            {
                if (newKey)
                {
                    Report(0, "Checking the OMDb key");
                    string problem = Metascores.CheckKey(k);
                    if (problem != null) throw new SetupException(problem + "\n\nCorrect the key, or clear the box to go on without the Metacritic column.");
                }
                if (!Setup.MachineReady) { Report(0, "Waiting for administrator approval"); Setup.InstallMachine(); }
                Summary sum = Updater.Run(Report);
                if (sum.Rated == 0 && firstTime)
                    throw new SetupException(sum.Files == 0 ? "There is no video in these folders (.mkv, .mp4, .m4v, .mov, .avi, .webm). TV episodes are ignored."
                                                            : "None of the " + sum.Files + " videos could be recognised. File names should contain the title and the year of the movie.");
                if (firstTime) { Report(99, "Turning the columns on"); Setup.InstallUser(sum.Sample); }
                return sum + "." + (sum.Warning == null ? "" : "\n" + sum.Warning);
            }, delegate { if (firstTime) AfterInstall(s.Folders[0]); });
        }

        void AfterInstall(string folder)
        {
            if (MessageBox.Show(this, "The columns are installed. Explorer has to restart to show them: the taskbar disappears for a few seconds and open folders are closed, then reopened.\n\nRestart Explorer now?",
                "MovieColumns", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            string done = status.Text;
            Work(delegate { Report(100, "Restarting Explorer"); Setup.RestartExplorer(); Setup.Show(folder); return done; }, null);
        }

        void ShowColumns()
        {
            string folder = (folders.SelectedItem ?? (folders.Items.Count > 0 ? folders.Items[0] : null)) as string;
            string text = status.Text;
            if (folder != null) Work(delegate { Setup.Show(folder); return text; }, null);
        }

        /// <summary>Runs a task outside the window's thread and shows its result.</summary>
        void Work(Func<string> task, Action after)
        {
            busy = true;
            Refresh(null);
            var t = new Thread((ThreadStart)delegate
            {
                string message = null; Exception error = null;
                try { message = task(); } catch (Exception e) { error = e; Data.WriteLog(e.ToString()); }
                if (IsDisposed) return;
                BeginInvoke((Action)delegate
                {
                    busy = false;
                    bar.Value = 0;
                    Refresh(error == null ? message : "");
                    if (error != null) MessageBox.Show(this, error.Message, "MovieColumns", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    else if (after != null) after();
                });
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (busy && e.CloseReason == CloseReason.UserClosing &&
                MessageBox.Show(this, "Work is in progress. Stop and close?", "MovieColumns", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                e.Cancel = true;
            base.OnFormClosing(e);
        }

        public static void Uninstall(MainForm owner)
        {
            if (MessageBox.Show(owner, "Remove the IMDb and Metacritic columns?\n\nYour movies are not touched.", "MovieColumns",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            bool data = MessageBox.Show(owner, "Also delete the settings, corrections and movie index?\n\n" + Data.Dir, "MovieColumns",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            try { Setup.Uninstall(data); }
            catch (Exception e)
            {
                Data.WriteLog(e.ToString());
                MessageBox.Show(owner, e.Message, "MovieColumns", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                if (owner != null) owner.Refresh("");
                return;
            }
            if (MessageBox.Show(owner, "MovieColumns is removed. Explorer keeps the old columns until it restarts.\n\nRestart Explorer now?", "MovieColumns",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) Setup.RestartExplorer();
            Application.Exit();
        }
    }
}
