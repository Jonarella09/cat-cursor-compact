using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

// IDL1 stores exact BGRA colors, sparse replacement runs and 12-frame checkpoints.
// A seek needs at most one read and 12 short patches. For consecutive poses,
// patch the persistent source DIB directly to avoid a full 129600-byte copy.
internal sealed class NativeSteps : IDisposable
{
    const int Side=180, Checkpoint=12;
    readonly int Count;
    readonly Packed.Info file;
    readonly uint[] palette;
    readonly byte[] packed;
    int first=-1,last=-1;
    internal int Hits,Misses;
    internal Rectangle Bounds {get;private set;}

    internal NativeSteps(string name,CoatSource coat,int count=32*312,byte[]? workspace=null)
    {
        Count=count;packed=workspace??new byte[65536];
        if (packed.Length >= 131072 && (count == 64*168/8 || count == 32*384/8))
            history = new Cursor[Checkpoint];
        file=Packed.OpenHandle(Path.Combine(AppContext.BaseDirectory,name+".frames"),
            FileMode.Open,FileAccess.Read,FileShare.Read,FileOptions.RandomAccess);
        try{
            Span<byte> h=stackalloc byte[16];
            Read(0,h);
            if(!h[..4].SequenceEqual("IDL1"u8)||BitConverter.ToInt32(h[4..])!=Side||
                BitConverter.ToInt32(h[8..])!=Count)throw new InvalidDataException("Invalid IDL1 header.");
            int colors=BitConverter.ToInt32(h[12..]);
            if(colors is <200 or >65536)throw new InvalidDataException("Invalid idle palette.");
            palette=new uint[colors];
            if(file.count!=Count)throw new InvalidDataException("Record count");
            if(file.prefix!=16+4*((file.count+1)+colors))
                throw new InvalidDataException("Incomplete idle bank.");
            for(int i=0;i<Count;i++){
                if(file.Size(i)<8)
                    throw new InvalidDataException("Invalid idle pose.");
                if(i%Checkpoint==0&&file.End(i+Checkpoint-1)+2>packed.Length)
                    throw new InvalidDataException("Oversized idle block.");
            }
            Read(16+4*(file.count+1),MemoryMarshal.AsBytes(palette.AsSpan()));
            Coats.Recolor(palette,coat);
        }catch{file.Dispose();throw;}
    }

    void Read(int at,Span<byte> dest)
    {
        while(!dest.IsEmpty){
            int n=Packed.Read(file,dest,at);
            if(n<=0)throw new EndOfStreamException();
            at+=n;dest=dest[n..];
        }
    }

    int split,a,b,header;

    // The dense walking and landing banks often run backwards. Their shared
    // 128 KiB workspace normally uses less than half for the decoded block.
    // The tail holds the latest 8192 changed pixels, including their positions.
    // A new block, a bank switch or a canvas replacement invalidates the history.
    const int RingSize = 8192;
    [StructLayout(LayoutKind.Sequential)]
    struct Cursor(int a, int b, int header, int position)
    {
        internal int A=a, B=b, Header=header, Position=position;
    }
    readonly Cursor[]? history;
    int recordedFrom = -1, written, oldest;
    readonly struct Record {}
    readonly struct Plain {}

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    static void Put<T>(Span<uint> dst, int p, uint value, Span<ulong> history, ref int n) where T:struct
    {
        if (typeof(T) == typeof(Record))
            history[n++ & (RingSize - 1)] = ((ulong)(uint)p << 32) | dst[p];
        dst[p] = value;
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    static void Apply<T>(ReadOnlySpan<byte> codes, ReadOnlySpan<byte> operands,
                      ref int a, ref int b, int end, uint[] palette, Span<uint> dst, Span<ulong> undo, ref int written) where T:struct
    {
        // Both cursors are relative to their own streams. Their sum is the
        // original patch offset, including the header already consumed by the caller.
        int i = a, j = b, p = 0, count = written;
        while (i + j < end)
        {
            int code = codes[i++];
            if (code < 200)
                Put<T>(dst, p++, palette[code], undo, ref count);
            else if (code < 232)
                Put<T>(dst, p++, palette[((code - 200) << 8) | operands[j++]], undo, ref count);
            else if (code < 248)
                p += code - 231;
            else if (code == 248)
                p += operands[j++];
            else if (code == 249)
            {
                p += System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(operands[j..]);
                j += 2;
            }
            else if (code == 250)
            {
                Put<T>(dst, p++, palette[System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(operands[j..])], undo, ref count);
                j += 2;
            }
            else
            {
                int n = operands[j++];
                if (typeof(T) == typeof(Record))
                {
                    uint value = palette[code - 251];
                    for (int k = 0; k < n; ++k) Put<T>(dst, p+k, value, undo, ref count);
                }
                else dst.Slice(p, n).Fill(palette[code - 251]);
                p += n;
            }
        }
        if (i + j != end || (uint)p > (uint)dst.Length)
            throw new System.IO.InvalidDataException("Invalid split idle patch.");
        if (typeof(T) == typeof(Record)) written = count;
        a = i;
        b = j;
    }

    // Private companion DLL beside the executable. The C# implementation is
    // also available for diagnostics and for installations without this DLL.
    static volatile bool nativeEnabled =
        Environment.GetEnvironmentVariable("CATCURSOR_MANAGED_IDLE") != "1";
    internal static bool NativeActive { get; private set; }

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    [DllImport("idlepatch.dll", CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    static extern unsafe int idle_patch_v1(byte* codes, int codeLength, int argLength,
        uint* palette, int colors, uint* dst, int capacity, ushort* ends, int steps,
        int plain, Cursor* state, ulong* undo, Cursor* history);

    unsafe bool TryNative(int key, int bytes, Span<uint> dst, Span<ulong> undo, bool remember)
    {
        int start = last + 1, steps = key - last;
        int saveFrom = remember ? Math.Max(first + 1, key - 5) : key + 1;
        int plain = saveFrom - start;
        Span<ushort> ends = stackalloc ushort[Checkpoint];
        for (int i = 0; i < steps; ++i) ends[i] = checked((ushort)file.End(start + i));

        var state = new Cursor(a, b, header, written);
        var cursors = remember ? history!.AsSpan(saveFrom - first - 1, steps - plain) : default;
        int status;
        try
        {
            fixed (byte* data = packed)
            fixed (uint* colors = palette, pixels = dst)
            fixed (ushort* boundaries = ends)
            fixed (ulong* log = undo)
            fixed (Cursor* saves = cursors)
                status = idle_patch_v1(data + 2, split - 2, bytes - split,
                    colors, palette.Length, pixels, dst.Length, boundaries, steps,
                    plain, &state, log, saves);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            nativeEnabled = false;
            return false;
        }

        if (status != 1)
        {
            Invalidate();
            throw new InvalidDataException("Invalid native split idle patch.");
        }
        if (!NativeActive) NativeActive = true;
        a = state.A; b = state.B; header = state.Header;
        if (remember)
        {
            written = state.Position;
            oldest = Math.Max(0, written - RingSize);
            recordedFrom = saveFrom - 1;
        }
        last = key;
        return true;
    }

    internal void Expand(int key,Span<uint> dst,out int x,out int y,int previous=-1)
    {
        if((uint)key>=Count)throw new InvalidDataException("Invalid idle index.");
        int group=key-key%Checkpoint;
        if(group!=first){
            Misses++;
            split=file.Idle(group,packed);
            first=group;last=-1;
        }else Hits++;
        int bytes = file.End(group + Checkpoint - 1) + 2;
        var codes = packed.AsSpan(2,split-2);
        var args = packed.AsSpan(split,bytes-split);
        Span<ulong> undo = history != null && bytes <= 65536
            ? MemoryMarshal.Cast<byte,ulong>(packed.AsSpan(65536,65536)) : default;
        if (previous == last && key < last && recordedFrom >= 0 && key >= recordedFrom)
        {
            var cursor = history![key-first];
            if (cursor.Position >= oldest)
            {
                while (written > cursor.Position)
                {
                    ulong old = undo[--written & (RingSize-1)];
                    dst[(int)(old>>32)] = (uint)old;
                }
                a = cursor.A; b = cursor.B; header = cursor.Header; previous = last = key;
            }
        }

        // Retain the original replay path on discontinuity, wrap or overflow.
        bool remember = false;
        if (previous != last || last < first || last > key)
        {
            dst.Clear();
            last = first-1; a = b = 0;
            recordedFrom = -1;
            written = oldest = 0;
            remember = !undo.IsEmpty && key < previous && key > first;
        }
        if (last < key && !remember) recordedFrom = -1;
        if (last < key && nativeEnabled)
            TryNative(key, bytes, dst, undo, remember);
        // On success last == key. Missing/incompatible DLLs use Preview 7.
        while (last < key)
        {
            int k = last + 1;
            // Start near the requested sample. The rolling log drops older
            // changes when a particularly dense patch exhausts its capacity.
            bool save = remember && k > first && key-k < 6;
            if (save)
            {
                if (recordedFrom < 0) recordedFrom = last;
                history![last-first] = new Cursor(a,b,header,written);
            }
            header = a;
            a += 8;
            if (save)
            {
                Apply<Record>(codes,args,ref a,ref b,file.End(k),palette,dst,undo,ref written);
                oldest = Math.Max(0, written - RingSize);
            }
            else Apply<Plain>(codes,args,ref a,ref b,file.End(k),palette,dst,default,ref written);
            last = k;
        }
        var h=codes.Slice(header,8);
        x=BitConverter.ToInt16(h);
        y=BitConverter.ToInt16(h[2..]);
        var bounds=new Rectangle(h[4],h[5],h[6],h[7]);
        if(bounds.Width is <1 or >171||bounds.Height is <1 or >149||bounds.Right>Side||bounds.Bottom>Side)
            throw new InvalidDataException("Invalid idle bounds.");
        Bounds=bounds;
    }
    internal void Invalidate(){first=last=recordedFrom=-1;}
    public void Dispose()=>file.Dispose();
}

