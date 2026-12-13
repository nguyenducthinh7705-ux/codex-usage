using System;
using System.Text.RegularExpressions;

namespace CodexUsage
{
    // Hermes uses disjoint input buckets. A log's "in" already includes reads
    // and writes, whereas the database's input_tokens excludes BOTH.
    internal struct HermesAmounts
    {
        internal long Fresh, Read, Write, Output, Calls;
        internal decimal Actual, Estimate;
        internal long Input { get { return Fresh + Read + Write; } }
        internal long Total { get { return Input + Output; } }
        internal decimal Reported { get { return Actual > 0 ? Actual : Estimate; } }
        internal void Add(HermesAmounts b)
        {
            checked {
                Fresh += b.Fresh; Read += b.Read; Write += b.Write;
                Output += b.Output; Calls += b.Calls;
                Actual += b.Actual; Estimate += b.Estimate;
            }
        }
        internal bool Includes(HermesAmounts b)
        {
            return Fresh >= b.Fresh && Read >= b.Read && Write >= b.Write && Output >= b.Output;
        }
        internal HermesAmounts Minus(HermesAmounts b)
        {
            return new HermesAmounts {
                Fresh=Math.Max(0,Fresh-b.Fresh), Read=Math.Max(0,Read-b.Read),
                Write=Math.Max(0,Write-b.Write), Output=Math.Max(0,Output-b.Output),
                Calls=Math.Max(0,Calls-b.Calls), Actual=Math.Max(0,Actual-b.Actual),
                Estimate=Math.Max(0,Estimate-b.Estimate)
            };
        }
    }

    internal sealed class HermesCall
    {
        internal string Session, Model, Response;
        internal bool UsesCodex;
        internal HermesAmounts Amounts;
        private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.Compiled;
        private static readonly Regex Line = new Regex(
            @"^(?<stamp>\d{4}-\d\d-\d\d[ T]\d\d:\d\d:\d\d(?:[.,]\d{1,7})?)\s+INFO\s+(?:\[(?<session>[^\]\r\n]{0,512})\]\s+)?(?:agent\.[\w.]+|run_agent|hermes\.[\w.]+|conversation_loop):\s+API call #(?<n>\d+):\s+model=(?<m>\S+)\s+provider=(?<provider>\S+)\s+in=(?<i>\d+) out=(?<o>\d+) total=(?<t>\d+)(?:\s|$)",
            Options,TimeSpan.FromMilliseconds(200));
        private static readonly Regex Fields = new Regex(@" (cache|write|id)=(\S+)",Options);
        internal static string ModelName(string name)
        {
            string m=(name??"").Trim().ToLowerInvariant();
            foreach(string prefix in new[]{"openai/","openai-codex/","openai:","openai-codex:"})
                if(m.StartsWith(prefix,StringComparison.Ordinal)) return m.Substring(prefix.Length);
            return m;
        }
        internal static string Key(string session,string model)
        {
            return session+"\u001f"+model;
        }
        internal static HermesCall Parse(string line,string date)
        {
            if (line==null || line.Length>4096 || !line.StartsWith(date,StringComparison.Ordinal) ||
                line.IndexOf(": API call #",StringComparison.Ordinal)<0) return null;
            var m=Line.Match(line);
            if(!m.Success) return null;
            long input,output,total,cached=0,writes=0;
            if(!long.TryParse(m.Groups["i"].Value,out input) || !long.TryParse(m.Groups["o"].Value,out output)
                || !long.TryParse(m.Groups["t"].Value,out total) || input>1000000000L || output>1000000000L
                || input+output!=total || total==0) return null;
            string id=null;
            foreach(Match f in Fields.Matches(line,m.Index+m.Length-1))
            {
                string item=f.Groups[2].Value;
                switch(f.Groups[1].Value)
                {
                    case "cache":
                        int slash=item.IndexOf('/');
                        if(!long.TryParse(slash<0?item:item.Substring(0,slash),out cached)) return null;
                        break;
                    case "write": if(!long.TryParse(item,out writes)) return null; break;
                    case "id": if(item.Length<=256 && item!="-" && item!="None") id=item; break;
                }
            }
            if(cached<0 || cached>input || writes<0 || writes>input-cached) return null;
            string session=m.Groups["session"].Value;
            if(session=="-") session="";
            string model=ModelName(m.Groups["m"].Value);
            if(model.Length==0) return null;
            // Exact timestamp, sequence and counts survive log rotation when a provider omits its ID.
            if(string.IsNullOrEmpty(id))
                id="hermes:"+session+"|"+model+"|"+m.Groups["stamp"].Value+"|"+m.Groups["n"].Value+
                    "|"+input+"|"+output+"|"+cached+"|"+writes;
            return new HermesCall { Session=session, Model=model, Response=id, UsesCodex=m.Groups["provider"].Value=="openai-codex",
                Amounts=new HermesAmounts{ Fresh=input-cached-writes, Read=cached, Write=writes, Output=output, Calls=1 } };
        }
    }

    internal static class HermesPrice
    {
        // Standard token equivalents, USD per million. Do not use a zero from
        // "subscription_included" as a price. Context tiers apply to ONE request.
        internal static bool Estimate(string model,HermesAmounts a,out decimal amount,out bool lowerBound)
        {
            amount=0; lowerBound=false;
            if(a.Total==0) return true;
            lowerBound=a.Input>272000 && a.Calls!=1;
            decimal rate,cache,write,output;
            switch(model)
            {
                case Usage.Model:
                case "gpt-6.2-astra":
                    amount=Usage.Price(a.Input,a.Read,a.Output,a.Write,a.Calls==1);
                    return true;
                case "gpt-6.2-sol": rate=2m; cache=.10m; write=2.50m; output=10m; break;
                case "gpt-6.1-terra": rate=1m; cache=.05m; write=1.25m; output=5m; break;
                case "gpt-6-luna": rate=.10m; cache=.01m; write=.125m; output=.50m; break;
                case "gpt-5.5":
                    if(a.Write>0) return false;
                    rate=5m; cache=.50m; write=0; output=30m; break;
                default: return false;
            }
            bool extended=a.Input>272000 && a.Calls==1;
            decimal prompt=a.Fresh*rate + a.Read*cache + a.Write*write;
            amount=(prompt*(extended?2m:1m)+a.Output*output*(extended?1.5m:1m))/1000000m;
            return true;
        }
    }

    // A database-only counter can reveal individual calls while the overlay
    // is running. Preserve those tiers instead of repricing the entire session.
    internal sealed class HermesTiers
    {
        private HermesAmounts last;
        private decimal? value=0m;
        internal decimal? Update(string model,HermesAmounts amounts)
        {
            if(!amounts.Includes(last) || amounts.Calls<last.Calls ||
                (amounts.Total!=last.Total && amounts.Calls==last.Calls))
            {
                last=new HermesAmounts(); value=0m;
            }
            if(amounts.Total!=last.Total)
            {
                decimal step; bool bound;
                var delta=amounts.Minus(last);
                if(HermesPrice.Estimate(model,delta,out step,out bound) && !bound) value+=step;
                else value=null;
            }
            last=amounts;
            return value;
        }
    }

    // Reconcile a main-loop or auxiliary usage bucket against its individual log calls.
    // Logged includes matches already counted by Codex. They cover the matching
    // database delta too, even though they must not contribute a second time.
    internal sealed class HermesGroup
    {
        internal string Model;
        internal HermesAmounts Stored, Logged, Duplicate;
        internal decimal CallsValue, ReportedValue;
        private decimal? observedValue=0m;
        internal bool Unpriced, Partial, MissingRate, Auxiliary;
        internal void Store(HermesAmounts a,bool free,decimal? observed)
        {
            Stored.Add(a);
            observedValue+=observed;
            // Different routes for the same model can report different cost
            // fields. Choose actual vs estimated for each before adding them.
            ReportedValue+=a.Reported;
            MissingRate|=a.Total!=0 && a.Reported==0 && !free;
        }
        internal void Log(HermesCall call,bool alreadyCounted)
        {
            Logged.Add(call.Amounts);
            if(alreadyCounted) { Duplicate.Add(call.Amounts); return; }
            decimal cost; bool bound;
            if(HermesPrice.Estimate(Model,call.Amounts,out cost,out bound)) CallsValue+=cost;
            else Unpriced=true;
        }
        internal void Merge(Summary result)
        {
            var extra=new HermesAmounts();
            if(Stored.Total>Logged.Total && Stored.Includes(Logged) &&
                (Logged.Calls==0 || Stored.Calls==0 || Stored.Calls>Logged.Calls))
                extra=Stored.Minus(Logged);
            else if(!Logged.Includes(Stored)) Partial=true;
            long additional=Logged.Total-Duplicate.Total+extra.Total;
            if(Partial) result.TokenPartial=result.PricePartial=true;
            if(additional==0) return;
            result.Total=checked(result.Total+additional);
            result.Count+=(int)Math.Min(int.MaxValue-result.Count,Logged.Calls-Duplicate.Calls+extra.Calls);
            decimal value; bool bound;
            if(!Unpriced && HermesPrice.Estimate(Model,extra,out value,out bound))
            {
                if(bound && Duplicate.Total==0 && observedValue.HasValue)
                    result.Value+=observedValue.Value;
                else
                {
                    result.Value+=CallsValue+value;
                    result.PricePartial|=bound;
                }
                return;
            }
            // Hermes-only models use the reported USD amount once for the group.
            if(Duplicate.Total==0 && Stored.Total>0 && (ReportedValue>0 || !MissingRate))
            {
                result.Value+=ReportedValue;
                if(MissingRate || Stored.Total<Logged.Total) result.PricePartial=true;
            }
            else { result.Value+=CallsValue; result.PricePartial=true; }
        }
    }
}
