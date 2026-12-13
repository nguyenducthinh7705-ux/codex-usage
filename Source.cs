using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Diagnostics;
using System.Text;
using Obj = System.Collections.Generic.Dictionary<string, object>;

namespace CodexUsage
{
    internal sealed class SessionSource
    {
        private readonly string root;
        private readonly byte[] block = new byte[256*1024];
        private readonly Dictionary<string,Cursor> files = new Dictionary<string,Cursor>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
        private DateTime day, startUtc, stopUtc, nextScan;
        private bool change = true, bad;
        internal IEnumerable<Cursor> Files { get { return files.Values; } }
        internal SessionSource(string home) { root = home; }

        private void Discover(string folder)
        {
            if (!Directory.Exists(folder)) return;
            try
            {
                DirectoryInfo directory = new DirectoryInfo(folder);
                foreach (FileInfo f in directory.EnumerateFiles("*.jsonl", SearchOption.TopDirectoryOnly))
                {
                    string file = f.FullName;
                    if (files.ContainsKey(file)) continue;
                    files.Add(file,new Cursor(file));
                    change = true;
                }
                foreach (DirectoryInfo d in directory.EnumerateDirectories())
                    if ((d.Attributes & FileAttributes.ReparsePoint) == 0) Discover(d.FullName);
            }
            catch (UnauthorizedAccessException) { bad = true; }
            catch (IOException) { bad = true; }
        }
        internal bool Poll(DateTime nowUtc, bool force, DateTime? fixedStop = null, HashSet<string> touched = null)
        {
            DateTime today = nowUtc.ToLocalTime().Date;
            if (day != today)
            {
                day = today;
                startUtc = today.ToUniversalTime();
                stopUtc = fixedStop ?? today.AddDays(1).ToUniversalTime();
                files.Clear(); change = true; force = true;
            }
            bool oldProblem = bad;
            bool scan = force || nowUtc >= nextScan;
            if (touched != null)
                foreach (var file in touched)
                    if (!files.ContainsKey(file)) { scan = true; break; }
            if (scan)
            {
                bad = !Directory.Exists(Path.Combine(root,"sessions"));
                Discover(Path.Combine(root,"sessions"));
                Discover(Path.Combine(root,"archived_sessions"));
                nextScan = nowUtc.AddSeconds(files.Count < 100 ? 1 : 8);
            }
            List<string> gone = null;
            foreach (KeyValuePair<string,Cursor> pair in files)
            {
                Cursor c = pair.Value;
                try
                {
                    bool signaled = touched != null && touched.Contains(c.FileName);
                    if (!scan && !signaled && !c.Problem && c.LastRecord < startUtc && c.Modified < startUtc && c.Length >= 0) continue;
                    FileInfo f = new FileInfo(c.FileName);
                    if (!f.Exists)
                    {
                        if (gone == null) gone = new List<string>();
                        gone.Add(pair.Key);
                        continue;
                    }
                    // On Windows a directory entry can lag behind a writer's open file handle.
                    bool verify = scan || signaled || c.LastRecord >= startUtc || c.Length < 0;
                    if (c.ReadTail(f,block,startUtc,stopUtc,verify)) change = true;
                }
                catch (UnauthorizedAccessException) { if (!c.Problem) change = true; c.Problem = true; }
                catch (IOException) { if (!c.Problem) change = true; c.Problem = true; }
            }
            if (gone != null)
            {
                foreach (string k in gone) files.Remove(k);
                nextScan = DateTime.MinValue;
                change = true;
            }
            bool publish = change || oldProblem != bad;
            change = false;
            return publish;
        }

        internal Summary Build(DateTime nowUtc, string account, Weekly live, HermesSource hermes=null)
        {
            if (string.IsNullOrEmpty(account)) // Offline: use the most recently active local account.
            {
                DateTime last = DateTime.MinValue;
                foreach (Cursor c in files.Values)
                    if (!string.IsNullOrEmpty(c.Account) && c.LastRecord > last)
                    { last = c.LastRecord; account = c.Account; }
            }
            bool hermesOnly=hermes!=null && hermes.Available && !Directory.Exists(Path.Combine(root,"sessions"));
            Summary summary = new Summary { Account = account, Date = day, Incomplete = bad && !hermesOnly };
            if (live != null && live.IsCurrent(nowUtc) && live.Account == account) summary.Week = live;
            ids.Clear();
            foreach (Cursor c in files.Values)
            {
                if (c.Problem) summary.Incomplete = true;
                if (!string.IsNullOrEmpty(account) && !string.IsNullOrEmpty(c.Account) && c.Account != account) continue;
                if (c.Window != null && c.Window.IsCurrent(nowUtc) &&
                    (summary.Week == null || c.Window.ObservedUtc > summary.Week.ObservedUtc)) summary.Week = c.Window;
                foreach (Usage u in c.Records)
                {
                    if (!ids.Add(u.Id)) continue;
                    summary.Count++; summary.Total += u.Tokens; summary.Value += u.Dollars;
                }
            }
            if (hermes!=null)
            {
                if (summary.Incomplete && hermes.Available)
                {
                    summary.Incomplete=false;
                    summary.TokenPartial=summary.PricePartial=true;
                }
                try { hermes.Merge(summary,ids); }
                catch (Exception) { summary.TokenPartial=summary.PricePartial=true; }
            }
            return summary;
        }
    }

    // Only a read-only client of the installed CLI. No chat, model call, shell, exposed port or
    // manual login credentials. A short-lived child exits when we close the stdio pipe.
    internal sealed class QuotaClient : IDisposable
    {
        private readonly object gate = new object();
        private readonly string exe;
        private Process process;
        private bool disposed;
        internal QuotaClient()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            exe = Path.Combine(local,@"Programs\OpenAI\Codex\bin\codex.exe");
        }
        internal Weekly Fetch(out string account)
        {
            account = null;
            if (!File.Exists(exe)) return null;
            using (Process p = new Process())
            using (ManualResetEvent ready = new ManualResetEvent(false))
            using (ManualResetEvent done = new ManualResetEvent(false))
            {
                Weekly window = null;
                string id = null;
                bool accepted = false;
                object callbackLock = new object();
                bool finished = false;
                p.StartInfo = new ProcessStartInfo {
                    FileName = exe, Arguments = "app-server --stdio",
                    WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false)
                };
                p.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) {
                    lock (callbackLock)
                    {
                        if (finished) return;
                        if (e.Data == null) { ready.Set(); done.Set(); return; }
                        if (e.Data.Length > 131072 || e.Data.IndexOf("\"id\"",StringComparison.Ordinal) < 0) return;
                        try
                        {
                            Obj msg = Json.Read(e.Data);
                            long seq = Json.Num(msg,"id",-1);
                            Obj result = Json.Child(msg,"result");
                            if (seq == 1) { accepted = result != null; ready.Set(); }
                            if (seq == 2)
                            {
                                id = Json.Str(result,"accountId");
                                Obj all = Json.Child(result,"rateLimitsByLimitId");
                                Obj bucket = Json.Child(all,"codex") ?? Json.Child(result,"rateLimits");
                                window = Weekly.Parse(bucket, DateTime.UtcNow, id);
                                done.Set();
                            }
                        }
                        catch (Exception) { }
                    }
                };
                p.ErrorDataReceived += delegate { }; // Drain; do not log CLI output.
                try
                {
                    lock (gate)
                    {
                        if (disposed) return null;
                        if (!p.Start()) return null;
                        process = p;
                    }
                    p.BeginErrorReadLine(); p.BeginOutputReadLine();
                    p.StandardInput.AutoFlush = true;
                    p.StandardInput.WriteLine(@"{""method"":""initialize"",""id"":1,""params"":{""clientInfo"":{""name"":""astra_usage_overlay"",""version"":""1.3.0"",""title"":""Codex Usage""}}}");
                    if (!ready.WaitOne(4500) || !accepted) return null;
                    p.StandardInput.WriteLine(@"{""method"":""initialized"",""params"":{}}");
                    p.StandardInput.WriteLine(@"{""method"":""account/rateLimits/read"",""id"":2}");
                    if (!done.WaitOne(8500)) return null;
                    account = id;
                    return window;
                }
                catch (Exception) { return null; }
                finally
                {
                    lock (callbackLock) { finished = true; }
                    lock (gate)
                    {
                        if (process == p) { EndChild(p); process = null; }
                    }
                }
            }
        }
        private static void EndChild(Process child)
        {
            if (child == null) return;
            try { child.StandardInput.Close(); } catch { }
            try { if (!child.WaitForExit(900)) { child.Kill(); child.WaitForExit(500); } } catch { }
        }
        public void Dispose()
        {
            lock (gate) { disposed = true; EndChild(process); process = null; }
        }
    }
}
