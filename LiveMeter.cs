using System;
using System.IO;
using System.Threading;
using System.Collections.Generic;

namespace CodexUsage
{
    internal sealed class LiveMeter : IDisposable
    {
        private readonly AutoResetEvent wake = new AutoResetEvent(false);
        private readonly QuotaClient client = new QuotaClient();
        private readonly List<FileSystemWatcher> observers = new List<FileSystemWatcher>();
        private readonly object sync = new object();
        private HashSet<string> changedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly SessionSource source;
        private readonly HermesSource hermes;
        private readonly Action<Summary> onUpdate;
        private readonly Thread worker;
        private readonly string root;
        private readonly bool allowQuota;
        private volatile bool stopping;
        private int discover = 1;
        private int fetching;
        private DateTime nextQuota, lastQuota;
        private Weekly latest;
        private string account;
        private bool fresh;
        internal static string LocalHome()
        {
            string custom = Environment.GetEnvironmentVariable("CODEX_HOME");
            if (!string.IsNullOrWhiteSpace(custom) && Path.IsPathRooted(custom)) return custom;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        }
        internal LiveMeter(Action<Summary> publish) : this(LocalHome(), true, publish, HermesSource.LocalHome()) { }
        internal LiveMeter(string home, bool enableQuota, Action<Summary> publish, string hermesHome=null)
        {
            root = home; allowQuota = enableQuota;
            source = new SessionSource(home);
            if (!string.IsNullOrEmpty(hermesHome)) hermes=new HermesSource(hermesHome,Signal);
            onUpdate = publish;
            worker = new Thread(Run) { IsBackground = true, Name = "Codex usage reader", Priority = ThreadPriority.BelowNormal };
        }
        internal void Start() { worker.Start(); }
        private void Signal()
        {
            if (stopping) return;
            try { wake.Set(); } catch (ObjectDisposedException) { }
        }
        internal void Refresh()
        {
            Interlocked.Exchange(ref discover,1);
            Signal();
        }
        private void Watch(string name)
        {
            string folder = Path.Combine(root, name);
            if (!Directory.Exists(folder)) return;
            try
            {
                FileSystemWatcher fs = new FileSystemWatcher(folder,"*.jsonl");
                fs.IncludeSubdirectories = true;
                fs.NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite;
                fs.Changed += delegate(object sender, FileSystemEventArgs evt) {
                    lock (sync) { changedPaths.Add(evt.FullPath); }
                    Signal();
                };
                fs.Created += delegate { Refresh(); };
                fs.Deleted += delegate { Refresh(); };
                fs.Renamed += delegate { Refresh(); };
                fs.Error += delegate { Refresh(); };
                fs.EnableRaisingEvents = true;
                observers.Add(fs);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
        }
        private void ReadQuota(DateTime now)
        {
            if (!allowQuota || stopping || now < nextQuota || Interlocked.CompareExchange(ref fetching,1,0) != 0) return;
            lastQuota = now;
            nextQuota = now.AddMinutes(2);
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string id;
                    Weekly w = client.Fetch(out id);
                    lock (sync)
                    {
                        if (!string.IsNullOrEmpty(id) && id != account) { latest = null; account = id; }
                        if (w != null) latest = w;
                        fresh = true;
                    }
                }
                finally { Interlocked.Exchange(ref fetching,0); Signal(); }
            });
        }
        private void Run()
        {
            Watch("sessions"); Watch("archived_sessions");
            Summary previous = null;
            DateTime lastPublish = DateTime.MinValue;
            while (!stopping)
            {
                try
                {
                    DateTime now = DateTime.UtcNow;
                    bool reset = previous != null && previous.Week != null && previous.Week.ExpiresUtc <= now;
                    if (reset || (now - lastPublish).TotalSeconds < -2) nextQuota = DateTime.MinValue;
                    ReadQuota(now);
                    HashSet<string> touched = null;
                    lock (sync)
                    {
                        if (changedPaths.Count > 0)
                        {
                            touched = changedPaths;
                            changedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        }
                    }
                    bool force = Interlocked.Exchange(ref discover,0) != 0;
                    bool needsUpdate = source.Poll(now, force, null, touched);
                    if (hermes!=null)
                    {
                        needsUpdate |= hermes.Poll(now,force);
                        // Ask the existing account endpoint again after activity.
                        // Never subtract local token totals from a percentage.
                        if (allowQuota && hermes.NewCodexCalls)
                        {
                            DateTime check=now.AddSeconds(2);
                            if (check<lastQuota.AddSeconds(30)) check=lastQuota.AddSeconds(30);
                            if (check<nextQuota) nextQuota=check;
                        }
                    }
                    Weekly snapshot;
                    string active;
                    lock (sync)
                    {
                        needsUpdate |= fresh;
                        fresh = false;
                        snapshot = latest; active = account;
                    }
                    if (previous == null || needsUpdate || reset || (now-lastPublish).TotalSeconds >= 60)
                    {
                        Summary report = source.Build(now,active,snapshot,hermes);
                        if (report.Week != null && report.Week.ExpiresUtc < nextQuota)
                            nextQuota = report.Week.ExpiresUtc;
                        if (!stopping) onUpdate(report);
                        previous = report;
                        lastPublish = now;
                    }
                }
                catch (Exception)
                {
                    if (!stopping) onUpdate(new Summary { Incomplete = true, Date = DateTime.Today });
                }
                if (stopping) break;
                // Coalesce burst writes, then poll open file lengths even if Windows missed an event.
                if (wake.WaitOne(450) && !stopping) Thread.Sleep(45);
            }
            foreach (FileSystemWatcher w in observers) w.Dispose();
            if (hermes!=null) hermes.Dispose();
        }
        public void Dispose()
        {
            stopping = true;
            try { wake.Set(); } catch (ObjectDisposedException) { }
            client.Dispose();
            if (!worker.IsAlive || worker.Join(1200)) wake.Dispose();
        }
    }
}
