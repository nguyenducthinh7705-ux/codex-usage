using System;
using System.IO;
using System.Text;

namespace CodexUsage
{
    // A shared writer can leave a line unfinished. Keep its offset and read it
    // again when the terminating newline arrives. Never queue unbounded text.
    internal sealed class HermesLog
    {
        private long offset, length=-1;
        private DateTime created, written;
        private bool skipping;
        private readonly byte[] line=new byte[4096];
        private ulong checkpoint;
        // NTFS can reuse the previous creation time for a quickly replaced file.
        // Check that the old tail is still there before seeking past it.
        private static ulong Tail(FileStream stream,long end,byte[] scratch)
        {
            int count=(int)Math.Min(192,end);
            stream.Position=end-count;
            int size=stream.Read(scratch,0,count);
            ulong hash=14695981039346656037UL;
            for(int i=0;i<size;i++) hash=unchecked((hash^scratch[i])*1099511628211UL);
            return hash;
        }
        internal void Read(string path,byte[] block,Action<string> consume)
        {
            var file=new FileInfo(path);
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,
                FileShare.ReadWrite|FileShare.Delete,4096,FileOptions.SequentialScan))
            {
                long end=stream.Length;
                DateTime stamp=file.LastWriteTimeUtc, birth=file.CreationTimeUtc;
                if(length>=0 && (birth!=created || end<length || (end==length && stamp!=written) ||
                    (length>0 && Tail(stream,length,block)!=checkpoint)))
                { offset=0; skipping=false; }
                created=birth; written=stamp; length=end;
                if(end==offset) return;
                checkpoint=Tail(stream,end,block);
                stream.Position=offset;
                int filled=0;
                while(stream.Position<end)
                {
                    long start=stream.Position;
                    int size=stream.Read(block,0,(int)Math.Min(block.Length,end-start));
                    if(size==0) break;
                    int pos=0;
                    while(pos<size)
                    {
                        int nl=Array.IndexOf<byte>(block,10,pos,size-pos);
                        int count=(nl==-1?size:nl)-pos;
                        if(filled+count>line.Length) skipping=true;
                        if(!skipping)
                        {
                            Buffer.BlockCopy(block,pos,line,filled,count);
                            filled+=count;
                        }
                        if(nl<0)
                        {
                            if(skipping) offset=start+size;
                            break;
                        }
                        if(!skipping && filled>55 && line[4]=='-' && line[7]=='-')
                            consume(Encoding.UTF8.GetString(line,0,filled).TrimEnd('\r'));
                        skipping=false; filled=0;
                        pos=nl+1;
                        offset=start+pos;
                    }
                }
            }
        }
    }
}
