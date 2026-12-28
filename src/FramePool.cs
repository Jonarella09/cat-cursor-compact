using System.Runtime.CompilerServices;

// A per-coat FIFO of exact painted pixels. Headers pair literal blocks with
// repeat runs. No disk cache, background tasks, lossy conversion or animations
// baked into the user's saved design. Offset and post-gaze bounds are per pose.
internal sealed class FramePool(bool painted=false,bool cycles=false) : IDisposable
{
    const int Slots=1024,Mask=Slots-1,MaxWords=16384;
    readonly CoatPages pages=new((cycles?3072:painted?2048:1536)*1024);
    internal int CommittedBytes=>pages.Length*4;
    internal void OnHidden(){
        if(pages.Length==0)return;
        Reset();
        pages.Discard();
    }
    public void Dispose()=>pages.Dispose();
    readonly uint[] scratch=GC.AllocateUninitializedArray<uint>(MaxWords);
    readonly int[] tags=new int[Slots];
    readonly Entry[] entries=new Entry[Slots];
    readonly record struct Entry(long Absolute,int Start,int End,int X,int Y,Rectangle Bounds);
    int first,count;
    long position;
    internal bool Skipped;
    internal int Hits,Misses;
    internal void Reset(){Array.Clear(tags);first=count=0;position=0;Skipped=true;}
    // A zero tag is unused. A given pool belongs to one immutable pattern.
    internal bool TryRestore(int key,int variant,Span<uint> pixels,out int x,out int y,out Rectangle box){
        int slot=Array.IndexOf(tags,1+(key<<6)+variant);
        if(slot<0){x=y=0;box=default;Misses++;return false;}
        ref var e=ref entries[slot];
        x=e.X;y=e.Y;box=e.Bounds;
        int pos=e.Start,dest=0;
        var words=pages.View();
        while(pos<e.End){
            var h=words[pos++];
            int literal=(int)h&65535,repeat=(int)(h>>16);
            if(literal!=0){
                words.Slice(pos,literal).CopyTo(pixels.Slice(dest,literal));
                pos+=literal;dest+=literal;
            }
            if(repeat!=0){
                pixels.Slice(dest,repeat).Fill(words[pos++]);dest+=repeat;
            }
        }
        GC.KeepAlive(pages);
        Hits++;Skipped=true;
        return true;
    }

    internal void Store(int key,int variant,ReadOnlySpan<uint> pixels,int x,int y,Rectangle box)
    {
        int used=Pack(pixels,scratch);
        if(used==0)return;
        int cursor=(int)(position%pages.Capacity);
        if(cursor+used>pages.Capacity){position+=pages.Capacity-cursor;cursor=0;}
        // Circular FIFO. Both the high tail and the wrapped low entries
        // can coexist. Evict in insertion order until the new range is free.
        while(count>0){
            ref var e=ref entries[first];
            if(count<Slots&&position+used<=e.Absolute+pages.Capacity)break;
            tags[first]=0;first=(first+1)&Mask;count--;
        }
        if(!pages.Ensure(cursor+used))return;
        int slot=(first+count)&Mask;
        scratch.AsSpan(0,used).CopyTo(pages.View()[cursor..]);
        GC.KeepAlive(pages);
        entries[slot]=new(position,cursor,cursor+used,x,y,box);
        tags[slot]=1+(key<<6)+variant;
        count++;position+=used;
    }
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static int Pack(ReadOnlySpan<uint> pixels,Span<uint> output){
        int pos=0,i=0,start=0;
        int limit=pixels.Length-3;
        while(i<limit){
            uint c=pixels[i];
            if(pixels[i+1]!=c||pixels[i+2]!=c||pixels[i+3]!=c){i++;continue;}
            int n=pixels[(i+4)..].IndexOfAnyExcept(c);
            int run=n<0?pixels.Length-i:n+4;
            int literal=i-start;
            if(pos+literal+2>output.Length)return 0;
            output[pos++]=((uint)run<<16)|(uint)literal;
            if(literal>0){pixels.Slice(start,literal).CopyTo(output[pos..]);pos+=literal;}
            output[pos++]=c;
            i+=run;start=i;
        }
        int left=pixels.Length-start;
        if(left>0){
            if(pos+left+1>output.Length)return 0;
            output[pos++]=(uint)left;pixels[start..].CopyTo(output[pos..]);pos+=left;
        }
        return pos;
    }
}
