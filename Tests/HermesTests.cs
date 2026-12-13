using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using CodexUsage;

internal static class HermesTests
{
    // Create only synthetic databases under this run's fixture directory.
    private sealed class FixtureDb : IDisposable
    {
        [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
        private static extern int sqlite3_open_v2(byte[] path,out IntPtr db,int flags,IntPtr vfs);
        [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
        private static extern int sqlite3_exec(IntPtr db,byte[] sql,IntPtr callback,IntPtr arg,IntPtr error);
        [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
        private static extern int sqlite3_close(IntPtr db);
        private IntPtr handle;
        internal FixtureDb(string folder,bool legacy=false)
        {
            string name=Path.Combine(folder,"state.db");
            if(sqlite3_open_v2(Encoding.UTF8.GetBytes(name+"\0"),out handle,6,IntPtr.Zero)!=0)
                throw new IOException("Cannot create test fixture.");
            Execute("PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0; PRAGMA busy_timeout=2000;");
            Execute("CREATE TABLE sessions (id TEXT,model TEXT,started_at REAL,last_activity_at REAL,"+
                "input_tokens INTEGER,output_tokens INTEGER,cache_read_tokens INTEGER,reasoning_tokens INTEGER);");
            if(!legacy)
                Execute("CREATE TABLE session_model_usage(session_id TEXT,model TEXT,task TEXT,api_call_count INTEGER,"+
                    "input_tokens INTEGER,output_tokens INTEGER,cache_read_tokens INTEGER,cache_write_tokens INTEGER,"+
                    "reasoning_tokens INTEGER,estimated_cost_usd REAL,actual_cost_usd REAL,cost_status TEXT,first_seen REAL,last_seen REAL);");
        }
        internal void Execute(string sql)
        {
            if(sqlite3_exec(handle,Encoding.UTF8.GetBytes(sql+"\0"),IntPtr.Zero,IntPtr.Zero,IntPtr.Zero)!=0)
                throw new IOException("Test SQL failed: "+sql);
        }
        internal void Row(string session,string task,long calls,long fresh,long output,long read=0,long write=0,
            string model="gpt-6.3-astra",string dollars="0,0,'included'",long first=0,long last=0)
        {
            if(first==0) first=unix;
            if(last==0) last=first;
            Execute("INSERT INTO session_model_usage VALUES('"+session+"','"+model+"','"+task+"',"+
                calls+","+fresh+","+output+","+read+","+write+","+output/2+","+dollars+","+first+","+last+")");
        }
        public void Dispose() { sqlite3_close(handle); }
    }

    private static readonly string root=Path.Combine(Path.GetFullPath("work"),"hermes_"+Guid.NewGuid().ToString("N"));
    private static readonly DateTime noon=DateTime.Today.AddHours(12);
    private static readonly DateTime utc=noon.ToUniversalTime();
    private static readonly long unix=(long)(utc-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds;
    private static int checks;
    private static void Check(bool ok,string why)
    {
        if(!ok) throw new Exception("FAIL "+why);
        Console.WriteLine("OK "+why);
        checks++;
    }
    private static string Folder(string name)
    {
        string path=Path.Combine(root,name);
        Directory.CreateDirectory(Path.Combine(path,"logs"));
        return path;
    }
    private static string Log(string path) { return Path.Combine(path,"logs","agent.log"); }
    private static string Line(string session,string response,int seq=1,int input=1000,int output=100,int read=600,int write=100,
        string model="gpt-6.3-astra",int day=0)
    {
        return noon.AddDays(day).ToString("yyyy-MM-dd HH:mm:ss,fff",CultureInfo.InvariantCulture)+" INFO "+
            (session==null ? "" : "["+session+"] ")+"agent.conversation_loop: API call #"+seq+": model="+model+
            " provider=openai-codex in="+input+" out="+output+" total="+(input+output)+" latency=0.8s"+
            (read==0?"":" cache="+read+"/"+input+" (60%)")+(write==0?"":" write="+write)+
            (response==null?"":" id="+response)+" upstream=example\n";
    }
    private static Summary Snapshot(HermesSource source,int day=0,params string[] existing)
    {
        source.Poll(noon.AddDays(day).ToUniversalTime(),true);
        var result=new Summary();
        source.Merge(result,new HashSet<string>(existing));
        return result;
    }
    private const decimal each=.00764m;
    private static void LogReading()
    {
        string path=Folder("logs-only"), file=Log(path);
        string call=Line("a","resp_a");
        File.WriteAllText(file,new string('x',150000)+"\n"+call.TrimEnd('\n'));
        using(var source=new HermesSource(path))
        {
            Check(Snapshot(source).Total==0,"unfinished log tail and oversized non-usage lines are skipped");
            File.AppendAllText(file,"\n");
            var a=Snapshot(source);
            Check(a.Count==1 && a.Total==1100 && a.Value==each && !a.PricePartial,
                "one call counts input, reads, writes and output once at distinct rates");
            File.AppendAllText(file,call+Line("a","resp_bad",2,100,2,80,21)+
                Line("a","resp_yesterday",day:-1)+Line("a","resp_tomorrow",day:1)+call.Replace("total=1100","total=9999")+
                "2020-01-01 10:00:00,000 INFO [a] agent.conversation_loop: API call #1: model=x provider=y in=? out=? total=?\n");
            Check(Snapshot(source).Total==1100,"invalid counters, different dates and repeated IDs cannot inflate usage");
            File.Move(file,file+".1"); File.WriteAllText(file,Line("a","resp_b",2)+Line("b",null,1)+Line("b",null,2));
            File.Copy(file,file+".2");
            a=Snapshot(source);
            Check(a.Count==4 && a.Value==4*each,"rotations and copies deduplicate with or without IDs");
            File.WriteAllText(file,Line("a","resp_c",3));
            Check(Snapshot(source).Total==5500,"truncation keeps completed calls already observed today");
            File.WriteAllText(file,Line("a","resp_d",4)+Line("a","resp_e",5));
            Check(Snapshot(source).Total==7700,"replacement followed by rapid regrowth does not lose the first call");
            Check(Snapshot(source,1).Total==1100,"new local day rebuilds from complete dated log rows only");
        }
    }
    private static void Pricing()
    {
        string path=Folder("tiers");
        File.WriteAllText(Log(path),Line("short","aa",1,150000,15,0,0)+Line("short","ab",2,150000,15,0,0)+
            Line("long","ac",1,272001,100,10000,1000)+Line("edge","ad",1,272000,100,0,0));
        using(var source=new HermesSource(path))
        {
            var a=Snapshot(source);
            Check(a.Total==844231 && a.Value==2.4012m+4.210016m+2.18m && !a.PricePartial,
                "the 272k threshold is per call, including cached input and writes");
            Check(Snapshot(source,0,"ac").Value==4.5812m,"a response in Codex is removed at its own tier");
        }
        decimal cost; bool bound;
        var simple=new HermesAmounts{Fresh=1000,Read=200,Write=100,Output=100,Calls=1};
        Check(HermesPrice.Estimate("gpt-6.2-sol",simple,out cost,out bound) && cost==.00327m,"Sol rates");
        Check(HermesPrice.Estimate("gpt-6.1-terra",simple,out cost,out bound) && cost==.001635m,"Terra rates");
        Check(HermesPrice.Estimate("gpt-6-luna",simple,out cost,out bound) && cost==.0001645m,"Luna rates");
        Check(!HermesPrice.Estimate("example-private-model",simple,out cost,out bound),"unknown models never inherit the Astra rate");
        string dbOnly=Folder("database-prices");
        using(var db=new FixtureDb(dbOnly))
        using(var h=new HermesSource(dbOnly))
        {
            db.Row("cumulative","",1,150000,15);
            Snapshot(h);
            db.Execute("UPDATE session_model_usage SET api_call_count=2,input_tokens=300000,output_tokens=30");
            var a=Snapshot(h);
            Check(a.Total==300030 && !a.PricePartial && a.Value==2.4012m,"two observed database-only calls keep their short rates");
            db.Execute("UPDATE session_model_usage SET api_call_count=3,input_tokens=572001,output_tokens=130");
            a=Snapshot(h);
            Check(a.Total==572131 && !a.PricePartial && a.Value==2.4012m+4.358016m,
                "one long database-only call changes the price of that call alone");
        }
    }
    private static void Reconcile()
    {
        string path=Folder("together"),file=Log(path);
        using(var db=new FixtureDb(path))
        using(var source=new HermesSource(path))
        {
            db.Execute("INSERT INTO sessions VALUES('main','gpt-6.3-astra',"+unix+","+unix+",400,100,600,50)");
            db.Row("main","",1,300,100,600,100);
            db.Row("main","title_generation",1,200,10);
            db.Row("child","",1,100,20);
            db.Row("closed","",1,2000,100,first:unix-86400);
            File.WriteAllText(file,Line("main","resp_a")+Line("deleted","resp_del"));
            var a=Snapshot(source);
            Check(a.Total==2530 && a.Count==4 && a.Value==2*each+.002m+.0016m && !a.TokenPartial,
                "WAL snapshot reconciles main, subagent, log-only and auxiliary calls without the sessions summary");
            var b=Snapshot(source,0,"resp_a");
            Check(b.Total==1430 && b.Count==3 && b.Value==a.Value-each,"shared response ID covers the associated database count too");
            File.AppendAllText(file,Line("main","resp_b",2));
            b=Snapshot(source);
            Check(b.Total==a.Total+1100 && b.Value==a.Value+each,"log leads the database");
            db.Execute("UPDATE session_model_usage SET api_call_count=2,input_tokens=600,cache_read_tokens=1200,"+
                "cache_write_tokens=200,output_tokens=200 WHERE session_id='main' AND task=''");
            Check(Snapshot(source).Total==b.Total,"database catch-up adds no duplicate");
            db.Execute("UPDATE session_model_usage SET api_call_count=3,input_tokens=900,cache_read_tokens=1800,"+
                "cache_write_tokens=300,output_tokens=300 WHERE session_id='main' AND task=''");
            Check(Snapshot(source).Total==b.Total+1100,"database leads the log");
            File.AppendAllText(file,Line("main","resp_c",3));
            Check(Snapshot(source).Value==b.Value+each,"log catch-up adds no duplicate");
            db.Row("main","voice_chat",1,500,10,model:"openai/gpt-6.2-sol");
            db.Row("main","compression",1,600,20);
            var c=Snapshot(source);
            Check(c.Total==b.Total+1100+510+620 && c.Value==b.Value+each+.0011m+.0056m,
                "mixed models and compression are priced separately inside one total");
            db.Execute("BEGIN IMMEDIATE");
            db.Row("pending","",1,1000,10);
            Check(Snapshot(source).Total==c.Total,"uncommitted changes remain invisible to the read-only connection");
            db.Execute("COMMIT");
            Check(Snapshot(source).Total==c.Total+1010,"committed call becomes visible without closing Hermes");
            var codex=new SessionSource(Path.Combine(root,"no-codex"));
            codex.Poll(utc,true);
            var only=codex.Build(utc,null,null,source);
            Check(!only.Incomplete && only.Total==c.Total+1010 && only.Week==null,"Hermes-only install has totals and no invented quota");
        }
        string legacy=Folder("legacy");
        using(var db=new FixtureDb(legacy,true))
        using(var source=new HermesSource(legacy))
        {
            db.Execute("INSERT INTO sessions VALUES('old','gpt-6.3-astra',"+unix+","+unix+",300,100,600,75)");
            var a=Snapshot(source);
            Check(a.Total==1000 && a.Value==.00664m,"legacy schema uses disjoint input and output without adding reasoning twice");
        }
    }
    private static void Quality()
    {
        string unlabeled=Folder("untagged");
        using(var db=new FixtureDb(unlabeled))
        using(var source=new HermesSource(unlabeled))
        {
            db.Row("worker","",1,300,100,600,100);
            File.WriteAllText(Log(unlabeled),Line(null,"anonymous"));
            var a=Snapshot(source);
            Check(a.Total==1100 && a.Value==each && !a.TokenPartial,"an untagged worker log matches the same usage in the database");
            db.Row("s1","",1,300,100,600,100);
            db.Row("s2","",1,300,100,600,100);
            File.AppendAllText(Log(unlabeled),Line("s1","replayed")+Line("s2","replayed"));
            a=Snapshot(source);
            Check(a.Count==2 && a.Total==2200 && a.Value==2*each,"a replay in a second session covers its second database bucket");
            db.Row("fees","",1,60,4,model:"custom",dollars:"0.35,0.1,'actual'");
            db.Row("fees","",1,50,5,model:"custom",dollars:"0.08,NULL,'estimated'");
            a=Snapshot(source);
            Check(a.Value==2*each+.18m && !a.PricePartial,"multiple billing routes choose the cost separately for each row");
            File.AppendAllText(Log(unlabeled),Line("extra","new"));
            source.Poll(utc,false);
            Check(source.NewCodexCalls,"a new Hermes call routed through Codex requests a weekly refresh");
            File.AppendAllText(Log(unlabeled),Line("extra","other").Replace("provider=openai-codex","provider=local"));
            source.Poll(utc,false);
            Check(!source.NewCodexCalls,"an unrelated provider does not trigger extra Codex quota lookups");
        }
        string path=Folder("fallback");
        using(var db=new FixtureDb(path))
        using(var source=new HermesSource(path))
        {
            db.Row("first","",1,100,50,model:"vendor/self-hosted",dollars:"0,0,'unknown'");
            var a=Snapshot(source);
            Check(a.Total==150 && a.PricePartial && a.ValueText=="\u2014","unavailable rates never display a false zero");
            db.Row("second","",1,100,50,model:"vendor/other",dollars:"0.8,0.42,'actual'");
            db.Row("third","vision",1,100,50,model:"vendor/other",dollars:"0.07,NULL,'estimated'");
            File.WriteAllText(Log(path),Line("second","r",1,100,50,0,0,"vendor/other"));
            a=Snapshot(source);
            Check(a.Total==450 && a.Value==.49m && a.ValueText=="$0.49+" && !a.TokenPartial,
                "reported costs take precedence over estimates, missing rates mark only the USD subtotal");
            db.Execute("UPDATE session_model_usage SET estimated_cost_usd=0.11 WHERE session_id='first'");
            a=Snapshot(source);
            Check(!a.PricePartial && a.ValueText=="$0.60","late provider price completes the subtotal");
            db.Row("bulk","",2,300000,100);
            a=Snapshot(source);
            Check(a.Total==300550 && a.PricePartial && a.Value==3.004m,"a multi-call aggregate without tiers uses a marked minimum");
            File.AppendAllText(Log(path),Line("bulk","b1",1,150000,50,0,0)+Line("bulk","b2",2,150000,50,0,0));
            Check(!Snapshot(source).PricePartial,"per-call evidence removes the tier warning");
        }
        string other=Folder("errors");
        File.WriteAllText(Path.Combine(other,"state.db"),"Invalid fixture");
        File.WriteAllText(Log(other),Line("ok","available"));
        using(var source=new HermesSource(other))
        {
            var a=Snapshot(source);
            Check(a.Total==1100 && a.TokenPartial && a.Value==each && a.PricePartial,"a damaged database cannot take down live logs");
            File.Move(Path.Combine(other,"state.db"),Path.Combine(other,"invalid.fixture"));
            using(var db=new FixtureDb(other))
            {
                db.Row("ok","",1,300,100,600,100);
                a=Snapshot(source);
                Check(a.Total==1100 && !a.TokenPartial && !a.PricePartial,"recovery clears the partial marker");
            }
        }
    }
    private static void Midnight()
    {
        string path=Folder("overnight");
        using(var db=new FixtureDb(path))
        using(var source=new HermesSource(path))
        {
            db.Row("ongoing","",1,300,100,600,100);
            db.Row("other","vision",1,50,5,model:"custom",dollars:"0.04,0,'estimated'");
            File.WriteAllText(Log(path),Line("ongoing","p1"));
            Check(Snapshot(source).Total==1155,"first local day includes main and auxiliary usage");
            db.Execute("UPDATE session_model_usage SET api_call_count=2,input_tokens=input_tokens*2,output_tokens=output_tokens*2,"+
                "cache_read_tokens=cache_read_tokens*2,cache_write_tokens=cache_write_tokens*2,"+
                "estimated_cost_usd=estimated_cost_usd*2,last_seen="+(unix+86400));
            File.AppendAllText(Log(path),Line("ongoing","p2",2,day:1));
            var a=Snapshot(source,1);
            Check(a.Total==1155 && a.Value==each+.04m && !a.TokenPartial,"midnight uses only the new token and cost deltas");
            using(var restarted=new HermesSource(path))
            {
                a=Snapshot(restarted,1);
                Check(a.Total==1100 && a.Value==each && a.TokenPartial,"restart counts logged calls and flags unsplittable lifetime counters");
                db.Execute("UPDATE session_model_usage SET api_call_count=3,input_tokens=150,output_tokens=15,"+
                    "estimated_cost_usd=0.12 WHERE session_id='other'");
                a=Snapshot(restarted,1);
                Check(a.Total==1155 && a.Value==each+.04m && a.TokenPartial,
                    "new auxiliary usage after a restart remains measurable even with a historical gap");
                db.Execute("DELETE FROM session_model_usage WHERE session_id='other'");
                a=Snapshot(restarted,1);
                Check(a.Total==1100 && !a.TokenPartial && !a.PricePartial,"retained logs recover a cross-midnight session after restart");
            }
        }
    }
    private static Summary observed;
    private static AutoResetEvent updated=new AutoResetEvent(false);
    private static void WaitFor(long total)
    {
        var sw=Stopwatch.StartNew();
        while(sw.ElapsedMilliseconds<5000)
        {
            var value=Interlocked.CompareExchange(ref observed,null,null);
            if(value!=null && !value.Incomplete && value.Total==total) return;
            updated.WaitOne(15);
        }
        throw new Exception("Timeout. Expected "+total+", observed "+(observed==null?"no publish":observed.TokenText));
    }
    private static void Live()
    {
        string path=Folder("live"),other=Folder(Path.Combine("live","profiles","kitten"));
        string codex=Directory.CreateDirectory(Path.Combine(root,"codex","sessions")).FullName;
        string thread="33333333-cccc-ffff-0000-000000000001";
        string record="{\"timestamp\":\""+utc.ToString("o",CultureInfo.InvariantCulture)+"\",\"type\":\"token_usage_record\",\"payload\":{\"thread_id\":\""+
            thread+"\",\"response_id\":\"overlap\",\"model\":\"gpt-6.3-astra\",\"usage\":{\"input_tokens\":1000,\"output_tokens\":100,\"cached_input_tokens\":600,\"cache_write_input_tokens\":100}}}\n";
        File.WriteAllText(Path.Combine(codex,"rollout-"+thread+".jsonl"),record);
        File.WriteAllText(Log(path),Line("s","overlap"));
        File.WriteAllText(Log(other),Line("second","unique"));
        using(var db=new FixtureDb(path))
        using(var meter=new LiveMeter(Path.GetDirectoryName(codex),false,delegate(Summary s){
            Interlocked.Exchange(ref observed,s);updated.Set();
        },path))
        {
            meter.Start(); WaitFor(2200);
            Check(observed.Count==2 && observed.Value==2*each,"a Codex response, Hermes profile and repeated log ID reconcile in the running reader");
            using(var exclusive=new FileStream(Path.Combine(codex,"rollout-"+thread+".jsonl"),FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            using(var h=new HermesSource(path))
            {
                h.Poll(utc,true);
                var locked=new SessionSource(Path.GetDirectoryName(codex));
                locked.Poll(utc,true);
                var a=locked.Build(utc,null,null,h);
                Check(a.Total==2200 && a.TokenPartial && !a.Incomplete,"a locked Codex file leaves confirmed Hermes records visible");
            }
            var watch=Stopwatch.StartNew();
            db.Row("title","title_generation",1,100,10);
            WaitFor(2310);
            Check(observed.Value==2*each+.0012m,"live WAL-only update in "+watch.ElapsedMilliseconds+" ms");
            var buf=new StringBuilder();
            for(int n=0;n<2000;n++) buf.Append(Line("s","burst"+n,n+2));
            using(var output=new FileStream(Log(path),FileMode.Append,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete))
            {
                var bytes=Encoding.UTF8.GetBytes(buf.ToString());
                watch.Restart(); output.Write(bytes,0,bytes.Length); output.Flush();
                WaitFor(2202310);
                Check(observed.Count==2003 && observed.Value==2002*each+.0012m && !observed.PricePartial,
                    "all 2,000 unique appends counted while the writer remains open in "+watch.ElapsedMilliseconds+" ms");
            }
            var week=new Weekly {Account="test",Remaining=62.5,ObservedUtc=utc,ExpiresUtc=utc.AddHours(1)};
            var cs=new SessionSource(Path.GetDirectoryName(codex)); cs.Poll(utc,true);
            using(var h=new HermesSource(path))
            {
                h.Poll(utc,true);
                var a=cs.Build(utc,"test",week,h);
                Check(a.Total==observed.Total && a.WeekText=="62.5%","Hermes never subtracts a second time from the account allowance");
            }
        }
        long final=observed.Total;
        File.AppendAllText(Log(path),Line("s","later"));
        Thread.Sleep(100);
        Check(observed.Total==final,"disposing the meter stops all updates");
    }
    public static void Main()
    {
        LogReading(); Pricing(); Reconcile(); Quality(); Midnight(); Live();
        Console.WriteLine("Hermes suite: "+checks+" successful");
    }
}
