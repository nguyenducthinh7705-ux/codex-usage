using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Diagnostics;
using System.Text;
using System.Linq;
using CodexUsage;
class MeterTests
{
 static string A="11111111-0000-0000-0000-000000000001", B="22222222-0000-0000-0000-000000000002", C="33333333-0000-0000-0000-000000000003";
 static string root=Path.Combine(Path.GetFullPath("work"),"fixture_"+Guid.NewGuid().ToString("N").Substring(0,8));
 static string Folder(string n) {return Directory.CreateDirectory(Path.Combine(root,n,"sessions","2026","12","11")).FullName;}
 static string FileName(string folder,string thread) {return Path.Combine(folder,"rollout-2026-12-11T11-00-00-"+thread+".jsonl");}
 static int checks;
 static void Check(bool good,string message) {
  if (!good) throw new Exception("FAIL "+message);
  checks++; Console.WriteLine("OK {0}",message);
 }
 static string T(DateTime stamp){return stamp.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'",CultureInfo.InvariantCulture);}
 static string H(string thread, string origin, string acct="acct"){
  return "{\"timestamp\":\""+T(DateTime.UtcNow)+"\",\"ordinal\":0,\"type\":\"session_meta\",\"payload\":{\"creator_account_id\":\""+acct+"\",\"originator\":\""+origin+"\",\"id\":\""+thread+"\"}}\n";
 }
 static string R(string thread, string rid,DateTime stamp,long i=1000,long c=700,long o=100,string model="gpt-6.3-astra"){
  return "{\"timestamp\":\""+T(stamp)+"\",\"ordinal\":18,\"type\":\"token_usage_record\",\"payload\":{\"thread_id\":\""+thread+"\",\"response_id\":\""+rid+"\",\"model\":\""+model+"\",\"usage\":{\"input_tokens\":"+i+",\"cached_input_tokens\":"+c+",\"cache_write_input_tokens\":0,\"output_tokens\":"+o+",\"reasoning_output_tokens\":50,\"total_tokens\":"+(i+o)+"}}}\n";
 }
 static string L(DateTime stamp,double used){
  return "{\"timestamp\":\""+T(stamp)+"\",\"ordinal\":21,\"type\":\"event_msg\",\"payload\":{\"type\":\"token_count\",\"rate_limits\":{\"limit_id\":\"codex\",\"primary\":{\"used_percent\":91,\"window_minutes\":300},\"secondary\":{\"used_percent\":"+used.ToString(CultureInfo.InvariantCulture)+",\"window_minutes\":10080,\"resets_at\":2208988800}}}}\n";
 }
 static string Big(DateTime stamp,int count) {
  return "{\"timestamp\":\""+T(stamp)+"\",\"type\":\"response_item\",\"payload\":{\"data\":\""+new string('k',count)+"\"}}\n";
 }
 static Summary observed;
 static readonly AutoResetEvent changed=new AutoResetEvent(false);
 static void Until(long value) {
  var sw=Stopwatch.StartNew();
  while (sw.ElapsedMilliseconds<4000) {
   Summary s=Interlocked.CompareExchange(ref observed,null,null);
   if (s!=null && !s.Incomplete && s.Total==value) return;
   changed.WaitOne(20);
  }
  throw new Exception("Timed out waiting for "+value+" got "+(observed==null?"null":observed.TokenText));
 }
 static void Main() {
  Console.WriteLine("Directory "+root);
  DateTime t=DateTime.Today.AddHours(12).ToUniversalTime(), yesterday=t.AddDays(-1), tomorrow=t.AddDays(1);
  string dir=Folder("snapshot"), a=FileName(dir,A), b=FileName(dir,B), c=FileName(dir,C);
  File.WriteAllText(a,H(A,"Codex Desktop")+R(A,"old",yesterday)+R(A,"aa",t)+Big(t,700000)+R(A,"ab",t)+R(A,"aa",t)+L(t,26));
  File.WriteAllText(b,H(B,"codex-tui")+R(B,"bb",t)+R(A,"parent",t)+R(B,"ab",t)+R(B,"other",t,300,200,20,"gpt-6.2-astra"));
  File.WriteAllText(c,H(C,"Codex Desktop","different")+R(C,"wrong",t));
  var src=new SessionSource(Path.Combine(root,"snapshot"));
  src.Poll(t,true);
  var s1=src.Build(t,"acct",null);
  Check(s1.Count==3 && s1.Total==3300 && s1.Value==0.02004m,"CLI + Desktop, deduplication, large lines, day, account and model filter, cached pricing");
  Check(s1.WeekText=="74%","weekly secondary window selected over five-hour primary");
  var live=Weekly.Parse(Json.Read("{\"primary\":{\"windowDurationMins\":10080,\"usedPercent\":1,\"resetsAt\":2208988800}}"),t.AddSeconds(2),"acct");
  Check(src.Build(t,"acct",live).WeekText=="99%","read-only quota snapshot supersedes old local percentage");
  string partial=R(B,"partial",t);
  File.AppendAllText(b,partial.Substring(0,61));
  src.Poll(t,false); Check(src.Build(t,"acct",null).Total==3300,"incomplete final line held back");
  File.AppendAllText(b,partial.Substring(61));
  src.Poll(t,false); Check(src.Build(t,"acct",null).Total==4400,"completed partial record applied once");
  src.Poll(t,true); Check(src.Build(t,"acct",null).Total==4400,"rescan adds no duplicates");
  string archive=Directory.CreateDirectory(Path.Combine(root,"snapshot","archived_sessions")).FullName;
  File.Move(b,Path.Combine(archive,Path.GetFileName(b))); src.Poll(t,true);
  Check(src.Build(t,"acct",null).Total==4400,"moving a session to archive keeps exactly one copy");
  File.WriteAllText(a,H(A,"Codex Desktop")+R(A,"new",t,1200));
  src.Poll(t,true);Check(src.Build(t,"acct",null).Total==4600,"shortened session re-indexed while the archived copy of a shared response remains counted");
  File.AppendAllText(a,Big(t,400000)+R(A,"late",t)+R(A,"tomorrow",tomorrow));
  File.SetCreationTimeUtc(a,t.AddHours(-5));File.SetLastWriteTimeUtc(a,t);
  src.Poll(tomorrow,true);
  Check(src.Build(tomorrow,"acct",null).Total==1100,"new day ignores stale Windows timestamps and keeps sessions crossing midnight");
  File.AppendAllText(a,R(A,"more",tomorrow));File.SetLastWriteTimeUtc(a,t);
  src.Poll(tomorrow.AddSeconds(1),true); Check(src.Build(tomorrow,"acct",null).Total==2200,"continued activity keeps counting on the new day");
  Check(Usage.Price(272000,0,100,0)==2.180m && Usage.Price(272001,0,100,0)==4.358016m,"standard/long-context boundary");
  Check(Usage.Price(1000,1000,0,0)==0.0004m && Usage.Price(1000,0,0,1000)==0.01m,"cache reads/writes priced independently");
  Check(new Summary{Total=736209588}.ShortTokens=="736.21M" && new Summary{Total=999999999}.ShortTokens=="999.99M" &&
        new Summary{Total=1000000000}.ShortTokens=="1.0000B" && new Summary{Total=1368101234}.ShortTokens=="1.3681B","M/B display boundary");
  Check(Weekly.Parse(Json.Read("{\"primary\":{\"windowDurationMins\":10080}}"),t,"acct")==null,"no invented 100% for missing server data");
  Check(!Weekly.Parse(Json.Read("{\"primary\":{\"windowDurationMins\":10080,\"usedPercent\":3,\"resetsAt\":1609459200}}"),t,"acct").IsCurrent(t),"expired quota invalidated");
  string flight=Folder("live"), cli=FileName(flight,B), desk=FileName(flight,A);
  DateTime now=DateTime.UtcNow;
  File.WriteAllText(cli,H(B,"codex-tui")+R(B,"c0",now));
  var delays=new List<long>();
  using(var m=new LiveMeter(Path.Combine(root,"live"),false,delegate(Summary s){Interlocked.Exchange(ref observed,s);changed.Set();})){
   m.Start(); Until(1100); Check(true,"background meter initializes and remains alive");
   var sw=Stopwatch.StartNew();
   File.WriteAllText(desk,H(A,"Codex Desktop")+R(A,"d0",now));Until(2200);
   Check(true,"new Desktop file detected while CLI running in "+sw.ElapsedMilliseconds+" ms");
   using(FileStream fc=new FileStream(cli,FileMode.Append,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete))
   using(FileStream fd=new FileStream(desk,FileMode.Append,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete)) {
    for(int i=1;i<=20;i++){
     var d=Encoding.UTF8.GetBytes(R(A,"d"+i,DateTime.UtcNow));var z=Encoding.UTF8.GetBytes(R(B,"c"+i,DateTime.UtcNow));
     sw.Restart();fd.Write(d,0,d.Length);fd.Flush();fc.Write(z,0,z.Length);fc.Flush();
     Until(2200L*(i+1));delays.Add(sw.ElapsedMilliseconds);
    }
   }
   Console.WriteLine("live ms: min {0}, median {1}, max {2}",delays.Min(),delays.OrderBy(x=>x).ElementAt(10),delays.Max());
   Check(observed.Total==46200 && observed.Count==42,"both writers open concurrently, 42/42 unique responses");
   var bulk=new StringBuilder();
   for(int i=0;i<2000;i++) bulk.Append(R(A,"stress"+i,DateTime.UtcNow));
   var timer=Stopwatch.StartNew();
   File.AppendAllText(desk,bulk.ToString());Until(2246200);
   Check(observed.Count==2042,"burst 2000 new records in "+timer.ElapsedMilliseconds+"ms with no drop");
  }
  Console.WriteLine("PASS "+checks);
 }
}
