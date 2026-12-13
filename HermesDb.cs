using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace CodexUsage
{
    internal sealed class HermesRow
    {
        internal string Session, Model, Task;
        internal long RowId;
        internal double First, Last;
        internal bool Free;
        internal HermesAmounts Amounts;
        internal bool Main { get { return Task=="" || Task=="voice_chat"; } }
        internal string Group { get { return HermesCall.Key(Session,Model)+(Main ? "" : "\u001f"+Task); } }
    }

    // Windows supplies SQLite. Use a short, read-only transaction so WAL changes
    // are visible and both usage tables describe the same point in time.
    internal static class HermesDb
    {
        private const string Library="winsqlite3.dll";
        private const CallingConvention C=CallingConvention.Cdecl;
        [DllImport(Library,CallingConvention=C)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int sqlite3_open_v2(byte[] path,out IntPtr db,int flags,IntPtr vfs);
        [DllImport(Library,CallingConvention=C)] private static extern int sqlite3_close(IntPtr db);
        [DllImport(Library,CallingConvention=C)] private static extern int sqlite3_busy_timeout(IntPtr db,int milliseconds);
        [DllImport(Library,CallingConvention=C)] private static extern int sqlite3_prepare_v2(IntPtr db,byte[] query,int size,out IntPtr statement,IntPtr tail);
        [DllImport(Library,CallingConvention=C)] private static extern int sqlite3_step(IntPtr statement);
        [DllImport(Library,CallingConvention=C)] private static extern int sqlite3_finalize(IntPtr statement);
        [DllImport(Library,CallingConvention=C)] private static extern long sqlite3_column_int64(IntPtr statement,int column);
        [DllImport(Library,CallingConvention=C)] private static extern double sqlite3_column_double(IntPtr statement,int column);
        [DllImport(Library,CallingConvention=C)] private static extern IntPtr sqlite3_column_text(IntPtr statement,int column);
        [DllImport(Library,CallingConvention=C)] private static extern int sqlite3_column_bytes(IntPtr statement,int column);

        private static byte[] Utf8(string value) { return Encoding.UTF8.GetBytes(value+"\0"); }
        private static string Text(IntPtr s,int index)
        {
            IntPtr p=sqlite3_column_text(s,index);
            int n=sqlite3_column_bytes(s,index);
            if(p==IntPtr.Zero || n==0) return "";
            if(n>2048) throw new InvalidDataException("Unexpected usage field length.");
            var buffer=new byte[n];
            Marshal.Copy(p,buffer,0,n);
            return Encoding.UTF8.GetString(buffer);
        }
        private static long Count(IntPtr s,int index)
        {
            long n=sqlite3_column_int64(s,index);
            if(n<0 || n>100000000000000L) throw new InvalidDataException("Invalid usage counter.");
            return n;
        }
        private static decimal Cost(IntPtr s,int index)
        {
            double d=sqlite3_column_double(s,index);
            return d>0 && d<1e12 ? (decimal)d : 0;
        }
        private static void Query(IntPtr db,string query,Action<IntPtr> collect=null)
        {
            IntPtr s;
            if(sqlite3_prepare_v2(db,Utf8(query),-1,out s,IntPtr.Zero)!=0)
                throw new IOException("Hermes usage data is unavailable.");
            try
            {
                int status;
                while((status=sqlite3_step(s))==100) if(collect!=null) collect(s);
                if(status!=101) throw new IOException("The usage snapshot is busy or unreadable.");
            }
            finally { sqlite3_finalize(s); }
        }

        // Columns vary across releases. Only names from the fixed list below
        // enter the SELECT, never names or values supplied by the database.
        private static bool ReadTable(IntPtr db,bool legacy,long since,Action<HermesRow> receive)
        {
            string table=legacy ? "sessions" : "session_model_usage";
            string id=legacy ? "id" : "session_id";
            string first=legacy ? "started_at" : "first_seen";
            var cols=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Query(db,"PRAGMA table_info("+table+")",delegate(IntPtr s){ cols.Add(Text(s,1)); });
            if(!cols.Contains(id) || !cols.Contains("input_tokens") || !cols.Contains("output_tokens") ||
                !cols.Contains(first)) return false;
            Func<string,string> field=delegate(string name){ return cols.Contains(name)?name:"NULL"; };
            string last=legacy ? "max(coalesce("+field("last_activity_at")+",0),coalesce("+field("ended_at")+",0),started_at)" :
                "coalesce("+field("last_seen")+",first_seen)";
            string sql="SELECT rowid,"+id+","+field("model")+","+(legacy?"NULL":field("task"))+","+
                field("api_call_count")+",input_tokens,"+field("cache_read_tokens")+","+field("cache_write_tokens")+
                ",output_tokens,"+field("actual_cost_usd")+","+field("estimated_cost_usd")+","+field("cost_status")+
                ","+first+","+last+" FROM "+table+" WHERE "+last+">="+since.ToString(CultureInfo.InvariantCulture);
            Query(db,sql,delegate(IntPtr s)
            {
                var a=new HermesAmounts { Calls=Count(s,4),Fresh=Count(s,5),Read=Count(s,6),Write=Count(s,7),
                    Output=Count(s,8),Actual=Cost(s,9),Estimate=Cost(s,10) };
                if(a.Total==0) return;
                var row=new HermesRow { RowId=sqlite3_column_int64(s,0),Session=Text(s,1),Model=HermesCall.ModelName(Text(s,2)),
                    Task=Text(s,3),Amounts=a,Free=Text(s,11)=="free",
                    First=sqlite3_column_double(s,12),Last=sqlite3_column_double(s,13) };
                if(row.Session.Length!=0 && row.First>0 && row.Last>=row.First) receive(row);
            });
            return true;
        }

        internal static List<HermesRow> Read(string path,long since)
        {
            var rows=new List<HermesRow>();
            var main=new HashSet<string>(StringComparer.Ordinal);
            IntPtr db=IntPtr.Zero;
            try
            {
                const int readOnly=1, privateCache=0x40000;
                if(sqlite3_open_v2(Utf8(path),out db,readOnly|privateCache,IntPtr.Zero)!=0)
                    throw new IOException("Could not open the Hermes database for reading.");
                sqlite3_busy_timeout(db,60);
                Query(db,"BEGIN");
                bool recognized=ReadTable(db,false,since,delegate(HermesRow row)
                {
                    if(row.Main) main.Add(row.Session);
                    rows.Add(row);
                });
                // A sessions row is a fallback, never a second copy of the model ledger.
                recognized|=ReadTable(db,true,since,delegate(HermesRow row)
                {
                    if(!main.Contains(row.Session)) { row.RowId=-row.RowId; rows.Add(row); }
                });
                if(!recognized) throw new InvalidDataException("Unrecognized Hermes usage schema.");
                Query(db,"COMMIT");
                return rows;
            }
            finally { if(db!=IntPtr.Zero) sqlite3_close(db); }
        }
    }
}
