using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;

namespace CodexUsage
{
    internal sealed class HermesSource : IDisposable
    {
        private readonly string home;
        private readonly Dictionary<string,Folder> folders=new Dictionary<string,Folder>(StringComparer.OrdinalIgnoreCase);
        private readonly byte[] block=new byte[65536];
        private readonly Action signal;
        private DateTime nextScan,day;
        private bool discoveryFailed;
        internal bool Available { get; private set; }
        internal bool NewCodexCalls { get; private set; }
        internal HermesSource(string path,Action wake=null) { home=path; signal=wake; }

        internal static string LocalHome()
        {
            string custom=Environment.GetEnvironmentVariable("HERMES_HOME");
            string user=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if(!string.IsNullOrWhiteSpace(custom))
            {
                custom=Environment.ExpandEnvironmentVariables(custom.Trim());
                if(custom.StartsWith("~/") || custom.StartsWith(@"~\")) custom=Path.Combine(user,custom.Substring(2));
                if(Path.IsPathRooted(custom)) return custom;
            }
            string suffix=Environment.GetEnvironmentVariable("HERMES_DATA_DIR_SUFFIX")??"";
            if(suffix.IndexOfAny(Path.GetInvalidFileNameChars())>=0) suffix="";
            string local=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"hermes"+suffix);
            string legacy=Path.Combine(user,".hermes"+suffix);
            return !Directory.Exists(local) && Directory.Exists(legacy) ? legacy : local;
        }

        private void Discover(string path)
        {
            if(!folders.ContainsKey(path) && Directory.Exists(path)) folders.Add(path,new Folder(path,signal));
        }
        internal bool Poll(DateTime nowUtc,bool force)
        {
            DateTime today=nowUtc.ToLocalTime().Date;
            bool reset=today!=day;
            day=today; NewCodexCalls=false;
            bool changed=reset || force;
            if(changed || nowUtc>=nextScan)
            {
                bool failed=false;
                try
                {
                    Discover(home);
                    var profiles=new DirectoryInfo(Path.Combine(home,"profiles"));
                    if(profiles.Exists)
                        foreach(var dir in profiles.EnumerateDirectories())
                            if(!dir.Name.StartsWith(".",StringComparison.Ordinal) &&
                                (dir.Attributes&FileAttributes.ReparsePoint)==0) Discover(dir.FullName);
                }
                catch(UnauthorizedAccessException) { failed=true; }
                catch(IOException) { failed=true; }
                catch(ArgumentException) { failed=true; }
                changed|=discoveryFailed!=failed;
                discoveryFailed=failed;
                nextScan=nowUtc.AddSeconds(folders.Count==0 ? 2 : 5);
            }
            bool available=false;
            foreach(var folder in folders.Values)
            {
                changed|=folder.Poll(nowUtc,today,force,block);
                NewCodexCalls|=!reset && folder.NewCodexCalls;
                available|=folder.Available;
            }
            changed|=Available!=available; Available=available;
            return changed;
        }
        private static HermesGroup Group(Dictionary<string,HermesGroup> groups,string key,string model)
        {
            HermesGroup group;
            if(!groups.TryGetValue(key,out group)) groups.Add(key,group=new HermesGroup { Model=model });
            return group;
        }
        private static HermesGroup MatchUntagged(Dictionary<string,HermesGroup> groups,HermesCall call)
        {
            // A Hermes worker thread sometimes has no session context. An
            // unclaimed main-loop bucket with the exact counters is the best
            // match. Mark a subtotal if more than one bucket is plausible.
            HermesGroup match=null;
            int candidates=0;
            foreach(var group in groups.Values)
            {
                if(group.Auxiliary || group.Model!=call.Model || group.Stored.Total<=group.Logged.Total) continue;
                var left=group.Stored.Minus(group.Logged);
                if(!left.Includes(call.Amounts)) continue;
                if(left.Total==call.Amounts.Total) return group;
                if(left.Calls==1) continue;
                match=group; candidates++;
            }
            if(candidates==1) return match;
            if(candidates>1) { match.Partial=true; return match; }
            return Group(groups,HermesCall.Key("",call.Model),call.Model);
        }
        internal void Merge(Summary summary,HashSet<string> codexIds)
        {
            var groups=new Dictionary<string,HermesGroup>(StringComparer.Ordinal);
            var seen=new HashSet<string>(StringComparer.Ordinal);
            var covered=new HashSet<string>(StringComparer.Ordinal);
            var untagged=new List<HermesCall>();
            var ledgers=new HashSet<string>(StringComparer.Ordinal);
            bool partial=discoveryFailed;
            foreach(var f in folders.Values)
            {
                partial|=f.Problem;
                foreach(var call in f.Calls.Values)
                {
                    if(call.Session.Length==0) { untagged.Add(call); continue; }
                    string key=HermesCall.Key(call.Session,call.Model);
                    if(!covered.Add(key+"\u001f"+call.Response)) continue;
                    bool repeated=!seen.Add(call.Response) || codexIds.Contains(call.Response);
                    Group(groups,key,call.Model).Log(call,repeated);
                }
            }
            foreach(var f in folders.Values)
            {
                foreach(var row in f.Rows)
                {
                    if(row.Last<f.Start || row.Last>=f.Stop || row.First>=f.Stop) continue;
                    string key=row.Group;
                    if(!ledgers.Add(Folder.Identity(row))) continue;
                    var group=Group(groups,key,row.Model);
                    HermesAmounts amounts=row.Amounts;
                    if(row.First<f.Start)
                    {
                        // Only the increase since midnight belongs to today. Never
                        // apply a lifetime total to the day of the most recent call.
                        HermesAmounts previous;
                        if(f.Baseline(row,group.Logged,out previous) && amounts.Includes(previous))
                            amounts=amounts.Minus(previous);
                        else
                        {
                            if(group.Logged.Includes(amounts)) continue;
                            group.Partial=true;
                            amounts=f.SinceFirstObservation(row,group.Logged);
                        }
                    }
                    group.Auxiliary=!row.Main;
                    group.Store(amounts,row.Free,f.Price(row,amounts));
                }
            }
            foreach(var call in untagged)
                if(seen.Add(call.Response)) MatchUntagged(groups,call).Log(call,codexIds.Contains(call.Response));
            var addition=new Summary();
            foreach(var g in groups.Values) g.Merge(addition);
            summary.Total=checked(summary.Total+addition.Total);
            summary.Value+=addition.Value;
            summary.Count+=(int)Math.Min(int.MaxValue-summary.Count,addition.Count);
            summary.TokenPartial|=partial || addition.TokenPartial;
            summary.PricePartial|=partial || addition.PricePartial;
        }
        public void Dispose() { foreach(var f in folders.Values) f.Dispose(); }

        private sealed class Folder : IDisposable
        {
            private static readonly DateTime Epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
            private readonly string db,logs;
            private readonly Action wake;
            private readonly Dictionary<string,HermesLog> files=new Dictionary<string,HermesLog>(StringComparer.OrdinalIgnoreCase);
            private readonly HashSet<string> earlierIds=new HashSet<string>(StringComparer.Ordinal);
            private readonly Dictionary<string,HermesAmounts> earlier=new Dictionary<string,HermesAmounts>(StringComparer.Ordinal);
            private readonly Dictionary<string,HermesAmounts> before=new Dictionary<string,HermesAmounts>(StringComparer.Ordinal);
            private readonly Dictionary<string,HermesAmounts> uncertain=new Dictionary<string,HermesAmounts>(StringComparer.Ordinal);
            private readonly Dictionary<string,HermesTiers> tiers=new Dictionary<string,HermesTiers>(StringComparer.Ordinal);
            private FileSystemWatcher logWatcher,dbWatcher;
            private int dirty;
            private string date;
            private long dbStamp,walStamp;
            private DateTime nextRead,nextList;
            private bool logProblem,dbProblem;
            internal bool Available,Problem,NewCodexCalls;
            internal long Start,Stop;
            internal readonly Dictionary<string,HermesCall> Calls=new Dictionary<string,HermesCall>(StringComparer.Ordinal);
            internal List<HermesRow> Rows=new List<HermesRow>();
            internal Folder(string root,Action signal)
            {
                wake=signal; logs=Path.Combine(root,"logs"); db=Path.Combine(root,"state.db");
            }
            internal static string Identity(HermesRow row)
            {
                return row.Group+"\u001f"+row.RowId+"\u001f"+row.First.ToString("R",CultureInfo.InvariantCulture);
            }
            internal decimal? Price(HermesRow row,HermesAmounts amounts)
            {
                string key=Identity(row);
                HermesTiers history;
                if(!tiers.TryGetValue(key,out history)) tiers.Add(key,history=new HermesTiers());
                return history.Update(row.Model,amounts);
            }
            internal HermesAmounts SinceFirstObservation(HermesRow row,HermesAmounts logged)
            {
                // When a historical split is impossible, new increases remain
                // measurable. Never import the unallocated lifetime cost.
                string key=Identity(row);
                HermesAmounts initial;
                if(!uncertain.TryGetValue(key,out initial) || !row.Amounts.Includes(initial))
                    uncertain[key]=initial=row.Amounts.Includes(logged) ? row.Amounts.Minus(logged) : row.Amounts;
                return row.Amounts.Minus(initial);
            }
            internal bool Baseline(HermesRow row,HermesAmounts logged,out HermesAmounts previous)
            {
                if(before.TryGetValue(Identity(row),out previous)) return true;
                // After a restart the retained rotations can supply the pre-midnight
                // portion, but only if the entire bucket can be accounted for.
                HermesAmounts past;
                if(!earlier.TryGetValue(row.Group,out past) || !row.Amounts.Includes(past)) return false;
                var sum=past; sum.Add(logged);
                if(!sum.Includes(row.Amounts)) return false;
                previous=past;
                // Log lines supply counts, not the dollar split of a lifetime bill.
                previous.Actual=row.Amounts.Actual; previous.Estimate=row.Amounts.Estimate;
                return true;
            }
            private void LogLine(string line)
            {
                if(line.IndexOf(": API call #",StringComparison.Ordinal)<0) return;
                string day=line.Substring(0,10);
                int order=string.CompareOrdinal(day,date);
                if(order>0) return;
                HermesCall call=HermesCall.Parse(line,day);
                if(call==null) return;
                if(order==0)
                {
                    string identity=HermesCall.Key(call.Session,call.Response);
                    if(!Calls.ContainsKey(identity)) { Calls.Add(identity,call); NewCodexCalls|=call.UsesCodex; }
                }
                else if(earlierIds.Add(call.Response))
                {
                    string key=HermesCall.Key(call.Session,call.Model);
                    HermesAmounts a;
                    earlier.TryGetValue(key,out a); a.Add(call.Amounts); earlier[key]=a;
                }
            }

            private void Wake(object sender,FileSystemEventArgs e)
            {
                if(sender==dbWatcher && e.Name!="state.db" && e.Name!="state.db-wal") return;
                Interlocked.Exchange(ref dirty,1);
                wake();
            }
            private FileSystemWatcher Watch(string root,string filter)
            {
                if(wake==null || !Directory.Exists(root)) return null;
                try
                {
                    var watcher=new FileSystemWatcher(root,filter);
                    watcher.NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite|NotifyFilters.Size;
                    watcher.Created+=Wake; watcher.Changed+=Wake; watcher.Deleted+=Wake; watcher.Renamed+=Wake;
                    watcher.Error+=delegate { Interlocked.Exchange(ref dirty,1); wake(); };
                    watcher.EnableRaisingEvents=true;
                    return watcher;
                }
                catch(IOException) { return null; }
                catch(ArgumentException) { return null; }
                catch(UnauthorizedAccessException) { return null; }
            }
            private void ListLogs()
            {
                var present=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if(Directory.Exists(logs))
                {
                    foreach(string file in Directory.EnumerateFiles(logs,"agent.log*"))
                    {
                        string name=Path.GetFileName(file);
                        int index;
                        if(name!="agent.log" && !(name.StartsWith("agent.log.",StringComparison.Ordinal) &&
                            int.TryParse(name.Substring(10),out index))) continue;
                        present.Add(file);
                        if(!files.ContainsKey(file)) files.Add(file,new HermesLog());
                    }
                }
                foreach(string path in new List<string>(files.Keys)) if(!present.Contains(path)) files.Remove(path);
            }
            private static long Stamp(string file)
            {
                var info=new FileInfo(file);
                return info.Exists ? info.LastWriteTimeUtc.Ticks ^ info.Length : 0;
            }
            private static bool Different(List<HermesRow> a,List<HermesRow> b)
            {
                if(a.Count!=b.Count) return true;
                for(int i=0;i<a.Count;i++)
                {
                    var x=a[i]; var y=b[i];
                    if(x.RowId!=y.RowId || x.First!=y.First || x.Last!=y.Last || x.Session!=y.Session ||
                        x.Model!=y.Model || x.Task!=y.Task || x.Free!=y.Free || !x.Amounts.Equals(y.Amounts)) return true;
                }
                return false;
            }
            internal bool Poll(DateTime now,DateTime today,bool force,byte[] block)
            {
                bool wasAvailable=Available, wasProblem=Problem;
                NewCodexCalls=false;
                string local=today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                bool reset=date!=local;
                if(reset)
                {
                    date=local;
                    Start=(long)(today.ToUniversalTime()-Epoch).TotalSeconds;
                    Stop=(long)(today.AddDays(1).ToUniversalTime()-Epoch).TotalSeconds;
                    before.Clear(); uncertain.Clear(); tiers.Clear();
                    foreach(var row in Rows) if(row.Last<Start) before[Identity(row)]=row.Amounts;
                    Rows.Clear(); Calls.Clear(); files.Clear(); earlier.Clear(); earlierIds.Clear();
                }
                int count=Calls.Count;
                bool notify=Interlocked.Exchange(ref dirty,0)!=0;
                try
                {
                    if(reset || force || notify || now>=nextList || logProblem)
                    {
                        if(logWatcher==null) logWatcher=Watch(logs,"agent.log*");
                        if(dbWatcher==null) dbWatcher=Watch(Path.GetDirectoryName(db),"state.db*");
                        ListLogs(); nextList=now.AddSeconds(2);
                    }
                    logProblem=false;
                    foreach(var file in files)
                    {
                        try { file.Value.Read(file.Key,block,LogLine); }
                        catch(FileNotFoundException) { nextList=DateTime.MinValue; }
                        catch(IOException) { logProblem=true; }
                        catch(UnauthorizedAccessException) { logProblem=true; }
                    }
                }
                catch(Exception) { logProblem=true; }
                bool changed=count!=Calls.Count || reset;
                try
                {
                    long ds=Stamp(db),ws=Stamp(db+"-wal");
                    if(ds==0)
                    {
                        dbProblem=false;
                        if(Rows.Count!=0) { Rows.Clear(); changed=true; }
                    }
                    else if(force || changed || notify || ds!=dbStamp || ws!=walStamp || now>=nextRead)
                    {
                        // Seed recent prior rows once for sessions crossing midnight.
                        // Poll even a fixed-size WAL, whose timestamp can lag on Windows.
                        var next=HermesDb.Read(db,reset ? Start-86400 : Start);
                        foreach(var r in next) if(r.Last<Start) before[Identity(r)]=r.Amounts;
                        next.RemoveAll(delegate(HermesRow r){return r.Last<Start;});
                        changed|=Different(Rows,next);
                        Rows=next; dbProblem=false;
                        nextRead=now.AddSeconds(3);
                    }
                    dbStamp=ds; walStamp=ws;
                }
                catch(Exception)
                {
                    // Preserve the last coherent snapshot during a busy database or schema migration.
                    dbProblem=true; nextRead=now.AddSeconds(1);
                }
                Available=files.Count!=0 || File.Exists(db) || Calls.Count!=0;
                Problem=logProblem || dbProblem;
                return changed || wasAvailable!=Available || wasProblem!=Problem;
            }
            public void Dispose()
            {
                if(logWatcher!=null) logWatcher.Dispose();
                if(dbWatcher!=null) dbWatcher.Dispose();
            }
        }
    }
}
