using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Obj = System.Collections.Generic.Dictionary<string, object>;

namespace CodexUsage
{
    // Session files are opened for shared reading only. Never deserialize chat items.
    internal static class Json
    {
        [ThreadStatic] private static JavaScriptSerializer parser;
        internal static Obj Read(string s)
        {
            if (parser == null) parser = new JavaScriptSerializer { MaxJsonLength = 256 * 1024, RecursionLimit = 24 };
            return parser.DeserializeObject(s) as Obj;
        }
        internal static object Get(Obj o, string k)
        {
            object v;
            return o != null && o.TryGetValue(k, out v) ? v : null;
        }
        internal static Obj Child(Obj o, string k) { return Get(o,k) as Obj; }
        internal static string Str(Obj o, string k) { return Get(o,k) as string; }
        internal static long Num(Obj o, string k, long fallback = 0)
        {
            object n = Get(o,k);
            if (n is int) return (int)n;
            if (n is long) return (long)n;
            long a;
            return n != null && long.TryParse(n.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out a) ? a : fallback;
        }
        internal static bool Date(string text, out DateTime utc)
        {
            return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out utc);
        }
    }

    internal sealed class Weekly
    {
        internal double Remaining;
        internal DateTime ObservedUtc, ExpiresUtc;
        internal string Account;
        internal bool IsCurrent(DateTime utc) { return ExpiresUtc > utc && ObservedUtc <= utc.AddMinutes(2); }
        internal static Weekly Parse(Obj bucket, DateTime at, string account)
        {
            if (bucket == null) return null;
            string key = Json.Str(bucket, "limitId") ?? Json.Str(bucket, "limit_id");
            if (!string.IsNullOrEmpty(key) && key != "codex") return null;
            foreach (string name in new [] { "primary", "secondary" })
            {
                Obj w = Json.Child(bucket, name);
                long span = Json.Num(w, "windowDurationMins", Json.Num(w, "window_minutes", -1));
                if (span != 10080) continue;
                object used = Json.Get(w,"usedPercent") ?? Json.Get(w,"used_percent");
                if (used == null) continue;
                double p;
                if (!double.TryParse(Convert.ToString(used, CultureInfo.InvariantCulture), NumberStyles.Float,
                                     CultureInfo.InvariantCulture, out p) || double.IsInfinity(p) || double.IsNaN(p)) continue;
                long reset = Json.Num(w, "resetsAt", Json.Num(w, "resets_at", 0));
                DateTime expires = reset > 0 && reset < 253402300799L ?
                    new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddSeconds(reset) : at.AddMinutes(10);
                return new Weekly { ObservedUtc = at, ExpiresUtc = expires, Account = account,
                                    Remaining = Math.Max(0.0, Math.Min(100.0, 100.0 - p)) };
            }
            return null;
        }
    }

    internal sealed class Usage
    {
        internal const string Model = "gpt-6.3-astra";
        internal string Id;
        internal long Tokens;
        internal decimal Dollars;

        // Standard USD per million. Cached input is part of input, and reasoning is part of output.
        // https://developers.openai.com/api/docs/models/gpt-6.3-astra
        internal static decimal Price(long input, long cached, long output, long writes, bool individual=true)
        {
            bool extended = individual && input > 272000L;
            long nonCached = input - cached;
            writes = Math.Min(Math.Max(writes,0), nonCached);
            decimal prompt = (nonCached - writes) * 8m + cached * 0.40m + writes * 10m;
            return (prompt * (extended ? 2m : 1m) + output * (extended ? 60m : 40m)) / 1000000m;
        }
        internal static Usage Parse(Obj p, string owner, string fallback)
        {
            if (!string.Equals(Json.Str(p,"model"), Model, StringComparison.OrdinalIgnoreCase)) return null;
            string thread = Json.Str(p,"thread_id");
            if (!string.IsNullOrEmpty(thread) && !string.Equals(owner,thread,StringComparison.OrdinalIgnoreCase)) return null;
            Obj u = Json.Child(p,"usage");
            long i = Json.Num(u,"input_tokens",-1), c = Json.Num(u,"cached_input_tokens"), o = Json.Num(u,"output_tokens",-1);
            if (i < 0 || c < 0 || c > i || o < 0 || i > 1000000000L || o > 1000000000L) return null;
            string id = Json.Str(p,"response_id");
            return new Usage { Id = string.IsNullOrWhiteSpace(id) ? fallback : id, Tokens = i + o,
                               Dollars = Price(i,c,o,Json.Num(u,"cache_write_input_tokens")) };
        }
    }

    internal sealed class Summary
    {
        internal long Total;
        internal decimal Value;
        internal Weekly Week;
        internal bool Incomplete, TokenPartial, PricePartial;
        internal string Account;
        internal DateTime Date;
        internal int Count;
        internal string TokenText { get { return Total.ToString("N0", CultureInfo.InvariantCulture) + (TokenPartial ? "+" : ""); } }
        internal string ShortTokens
        {
            get
            {
                string suffix=TokenPartial ? "+" : "";
                if (Total >= 1000000000L) return (Total / 1000000000m).ToString("0.0000",CultureInfo.InvariantCulture) + "B" + suffix;
                if (Total >= 1000000L) return Math.Min(999.99m, Total / 1000000m).ToString("0.00",CultureInfo.InvariantCulture) + "M" + suffix;
                return TokenText;
            }
        }
        internal string ValueText { get { return PricePartial && Value==0 ? "\u2014" :
            "$" + Value.ToString("N2", CultureInfo.InvariantCulture) + (PricePartial ? "+" : ""); } }
        internal string WeekText { get { return Week == null ? "\u2014" : Week.Remaining.ToString("0.#", CultureInfo.InvariantCulture) + "%"; } }
    }

    // Each cursor consumes complete, newline-terminated records. A partial tail is revisited on the
    // next tick. Large image or tool entries are skipped without allocating a string for their body.
    internal sealed class Cursor
    {
        internal string FileName, Account, Origin;
        internal readonly string ThreadId;
        internal long Offset;
        internal long Length = -1;
        internal DateTime Modified, Created, LastRecord;
        internal readonly List<Usage> Records = new List<Usage>();
        internal Weekly Window;
        internal bool Problem;
        private bool skipping;
        private static readonly Regex Header = new Regex(@"""(creator_account_id|originator)""\s*:\s*""([^""\\]{1,128})""",RegexOptions.CultureInvariant);
        private static readonly Regex FileId = new Regex(@"([a-fA-F0-9]{8}-[a-fA-F0-9]{4}-[a-fA-F0-9]{4}-[a-fA-F0-9]{4}-[a-fA-F0-9]{12})\.jsonl$",RegexOptions.IgnoreCase);
        internal Cursor(string path)
        {
            FileName = path;
            Match m = FileId.Match(Path.GetFileName(path));
            ThreadId = m.Success ? m.Groups[1].Value : Path.GetFileNameWithoutExtension(path);
        }
        private void Reset()
        {
            Offset = 0; Length = -1; Records.Clear(); Account = null; Origin = null;
            Window = null; LastRecord = DateTime.MinValue; skipping = false;
        }
        private void ParseLine(byte[] data, int from, int count, long position, DateTime start, DateTime stop)
        {
            if (count < 50 || data[from] != (byte)'{') return;
            string prefix = Encoding.UTF8.GetString(data,from,Math.Min(156,count));
            if (position == 0 && prefix.IndexOf("\"session_meta\"", StringComparison.Ordinal) >= 0)
            {
                string s = Encoding.UTF8.GetString(data,from,Math.Min(count,4096));
                foreach (Match m in Header.Matches(s))
                {
                    if (m.Groups[1].Value == "creator_account_id") Account = m.Groups[2].Value;
                    if (m.Groups[1].Value == "originator") Origin = m.Groups[2].Value;
                }
                return;
            }
            bool usage = prefix.IndexOf("\"token_usage_record\"",StringComparison.Ordinal) >= 0;
            if (!usage && prefix.IndexOf("\"token_count\"",StringComparison.Ordinal) < 0) return;
            if (count > 65536) return;
            try
            {
                Obj x = Json.Read(Encoding.UTF8.GetString(data,from,count));
                DateTime when;
                if (!Json.Date(Json.Str(x,"timestamp"),out when) || when >= stop) return;
                Obj p = Json.Child(x,"payload");
                string type = Json.Str(x,"type");
                if (type == "token_usage_record")
                {
                    if (when < start) return;
                    Usage u = Usage.Parse(p,ThreadId,ThreadId+"#"+position.ToString(CultureInfo.InvariantCulture));
                    if (u != null) Records.Add(u);
                    if (when > LastRecord) LastRecord = when;
                }
                else if (type == "event_msg" && Json.Str(p,"type") == "token_count")
                {
                    if (Window != null && Window.ObservedUtc > when) return;
                    Weekly w = Weekly.Parse(Json.Child(p,"rate_limits"),when,Account);
                    if (w != null) Window = w;
                    if (when > LastRecord) LastRecord = when;
                }
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (FormatException) { }
        }

        // Windows can retain yesterday's directory time while an active writer keeps a file open.
        // Use a timestamp from the actual tail before excluding an older file from today's scan.
        private bool BeforeToday(FileStream s, long len, byte[] block, DateTime start, DateTime stop)
        {
            if (len < 65536) return false;
            int head = s.Read(block, 0, 4096);
            ParseLine(block,0,head,0,start,stop);
            int size = 65536;
            s.Position = len - size;
            if (s.Read(block,0,size) != size) return false;
            int last = Array.LastIndexOf<byte>(block,10,size-1,size);
            if (last < 1) return false;
            int before = Array.LastIndexOf<byte>(block,10,last-1,last);
            if (before < 0 || last-before < 35) return false;
            string p = Encoding.UTF8.GetString(block,before+1,Math.Min(80,last-before-1));
            const string field = "{\"timestamp\":\"";
            if (!p.StartsWith(field,StringComparison.Ordinal)) return false;
            int q = p.IndexOf('"',field.Length);
            DateTime stamp;
            if (q < 0 || !Json.Date(p.Substring(field.Length,q-field.Length),out stamp) || stamp >= start) return false;
            Offset = len - size + last + 1;
            Length = len;
            return true;
        }

        internal bool ReadTail(FileInfo file, byte[] block, DateTime start, DateTime stop, bool checkHandle)
        {
            bool wasBad = Problem;
            long len = file.Length;
            DateTime birth = file.CreationTimeUtc;
            if (!wasBad && !checkHandle && len == Length && birth == Created && file.LastWriteTimeUtc == Modified) return false;
            using (FileStream s = new FileStream(FileName, FileMode.Open, FileAccess.Read,
                   FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan))
            {
                len = s.Length;
                bool replaced = (Length >= 0 && (len < Length || birth != Created ||
                    (len == Length && file.LastWriteTimeUtc != Modified && Modified != DateTime.MinValue)));
                if (replaced) Reset();
                Problem = false;
                if (len == Length && !wasBad) return false;
                Created = birth; Modified = file.LastWriteTimeUtc;
                if (Length < 0 && Modified < start && Created < start && BeforeToday(s,len,block,start,stop)) return true;
                if (Offset > len) Reset();
                s.Position = Offset;
                int kept = 0;
                long basePosition = Offset;
                while (s.Position < len)
                {
                    int n = s.Read(block,kept,(int)Math.Min(block.Length-kept,len-s.Position));
                    if (n == 0) break;
                    int end = kept + n, pos = 0;
                    while (pos < end)
                    {
                        int eol = Array.IndexOf<byte>(block, (byte)10, pos, end - pos);
                        if (eol < 0) break;
                        if (!skipping) ParseLine(block,pos,eol-pos,basePosition+pos,start,stop);
                        skipping = false;
                        pos = eol + 1;
                    }
                    if (end - pos > 65536 || skipping)
                    {
                        if (!skipping && basePosition+pos == 0)
                            ParseLine(block,pos,Math.Min(end-pos,4096),0,start,stop);
                        skipping = true;
                        pos = end;
                    }
                    kept = end-pos;
                    if (kept > 0 && pos > 0) Buffer.BlockCopy(block,pos,block,0,kept);
                    basePosition += pos;
                    Offset = basePosition;
                }
                Length = len;
                return true;
            }
        }
    }
}
