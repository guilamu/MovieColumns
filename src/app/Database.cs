// MovieColumns - IMDb and Metacritic columns for Windows Explorer
// Copyright (C) 2026 Guilamu
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Runtime.InteropServices;
using System.Text;

namespace MovieColumns
{
    /// <summary>Thin wrapper around the SQLite that ships with Windows 10 and 11.</summary>
    sealed class Database : IDisposable
    {
        const string Dll = "winsqlite3.dll";
        [DllImport(Dll)] static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(Dll)] static extern int sqlite3_close_v2(IntPtr db);
        [DllImport(Dll)] static extern IntPtr sqlite3_errmsg16(IntPtr db);
        [DllImport(Dll)] static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr cb, IntPtr arg, IntPtr err);
        [DllImport(Dll, CharSet = CharSet.Unicode)] static extern int sqlite3_prepare16_v2(IntPtr db, string sql, int bytes, out IntPtr st, IntPtr tail);
        [DllImport(Dll)] internal static extern int sqlite3_step(IntPtr st);
        [DllImport(Dll)] internal static extern int sqlite3_reset(IntPtr st);
        [DllImport(Dll)] internal static extern int sqlite3_finalize(IntPtr st);
        [DllImport(Dll, CharSet = CharSet.Unicode)] internal static extern int sqlite3_bind_text16(IntPtr st, int i, string v, int bytes, IntPtr destructor);
        [DllImport(Dll)] internal static extern int sqlite3_bind_int64(IntPtr st, int i, long v);
        [DllImport(Dll)] internal static extern int sqlite3_bind_null(IntPtr st, int i);
        [DllImport(Dll)] internal static extern long sqlite3_column_int64(IntPtr st, int i);
        [DllImport(Dll)] internal static extern IntPtr sqlite3_column_text16(IntPtr st, int i);

        IntPtr db;

        public Database(string path, bool write)
        {
            const int ReadOnly = 1, ReadWrite = 2, Create = 4;
            int rc = sqlite3_open_v2(Encoding.UTF8.GetBytes(path + "\0"), out db, write ? ReadWrite | Create : ReadOnly, IntPtr.Zero);
            if (rc != 0) { string m = Message(); Dispose(); throw new InvalidOperationException("Cannot open the index: " + m); }
        }

        string Message() { return Marshal.PtrToStringUni(sqlite3_errmsg16(db)); }

        internal void Check(int rc) { if (rc != 0 && rc != 100 && rc != 101) throw new InvalidOperationException("SQLite: " + Message()); }

        public void Execute(string sql) { Check(sqlite3_exec(db, Encoding.UTF8.GetBytes(sql + "\0"), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero)); }

        public Statement Prepare(string sql)
        {
            IntPtr st;
            Check(sqlite3_prepare16_v2(db, sql, -1, out st, IntPtr.Zero));
            return new Statement(this, st);
        }

        public long Scalar(string sql) { using (var s = Prepare(sql)) return s.Step() ? s.Int(0) : 0; }

        public void Dispose()
        {
            if (db != IntPtr.Zero) sqlite3_close_v2(db);
            db = IntPtr.Zero;
        }
    }

    sealed class Statement : IDisposable
    {
        static readonly IntPtr Transient = new IntPtr(-1);          // SQLite copies the text
        readonly Database owner;
        IntPtr st;

        internal Statement(Database d, IntPtr s) { owner = d; st = s; }

        public Statement Bind(int i, string v) { owner.Check(Database.sqlite3_bind_text16(st, i, v, v.Length * 2, Transient)); return this; }
        public Statement Bind(int i, long v) { owner.Check(Database.sqlite3_bind_int64(st, i, v)); return this; }

        /// <summary>True while there is a row to read.</summary>
        public bool Step() { int rc = Database.sqlite3_step(st); owner.Check(rc); return rc == 100; }
        public void Reset() { Database.sqlite3_reset(st); }
        public void Run() { Step(); Reset(); }
        public long Int(int i) { return Database.sqlite3_column_int64(st, i); }
        public string Text(int i) { return Marshal.PtrToStringUni(Database.sqlite3_column_text16(st, i)) ?? ""; }
        public void Dispose() { Database.sqlite3_finalize(st); st = IntPtr.Zero; }
    }
}
