using System.Numerics;

internal sealed partial class FurSurface
{
    // Geometry labels alone do not include the native stripes and pupils.
    // Keep the cursor's exact source pixels, replacing only explicit marks.
    bool OnFur(uint pixel,int pigment,int eye,int pupil){
        if(pixel>>24!=255)return false;
        int rgb=(int)pixel&0xffffff;
        if(rgb==pigment||rgb==pattern.Ink[1]||rgb==pattern.Ink[2])return true;
        if(rgb==pattern.Ink[4]||rgb==eye||rgb==pupil)return false;
        return true;
    }
    // Reserve invalid premultiplied pixels (alpha 126 or 127 and red >=128)
    // in the private scratch canvas. Store red's high bit in alpha's low bit.
    // Even black and white custom pigments can be recovered exactly.
    internal static void TagNative(uint[] original,Span<uint> palette,bool orange){
        if(orange)Materials(original);
        var mask=orange?null:BlackMask.Shared.Value;
        for(int i=0;i<palette.Length;i++){
            uint p=original[i];
            if(orange?p==0||p>>24!=0||p==0x01ff00:!mask!.Fur.Contains(p))continue;
            uint rgb=palette[i]&0xffffff;
            palette[i]=0x7e800000u|rgb|((rgb&0x800000)<<1);
        }
    }

    void PaintOriginal(Rectangle rect,Span<uint> output,int index){
        const int natural=1<<26;
        for(int y=rect.Top;y<rect.Bottom;y++){
            int stop=y*N+rect.Right;
            for(int i=y*N+rect.Left;i<stop;i++){
                uint p=output[i];
                if((p&0xfe800000u)!=0x7e800000u)continue;
                colors[i]=natural;
                output[i]=0xff000000u|(p&0x7fffff)|((p>>1)&0x800000);
            }
        }
        if(!Coats.Tabby(pattern.Base))BlackMask.Shared.Value.Correct(index,colors,natural);
        projected=false;
        if(brushes==null)return;
        bool compiled=plan!=null&&plan.Apply(index,colors);
        if(!compiled){Project(lastKey,lastVariant,lastX,lastY);projected=true;}
        int pigment=pattern.Ink[0],eye=pattern.Ink[3],pupil=Coats.For(pattern.Base).Pupil;
        for(int y=rect.Top;y<rect.Bottom;y++){
            int stop=y*N+rect.Right;
            for(int i=y*N+rect.Left;i<stop;i++){
                int id=colors[i];
                if(id<0)continue;
                int color;
                if(compiled){
                    if((id&natural)!=0)continue;
                    color=id&0xffffff;
                }else{
                    int part=Coordinate(i,i%N,y,out Vector3 v);
                    if(part==6&&ModelView.EyeArea(v))continue;
                    color=brushes.Lookup(part,v,-1);
                    if(color<0)continue;
                }
                if(OnFur(output[i],pigment,eye,pupil))output[i]=0xff000000u|(uint)color;
            }
        }
    }

    // The Black bank has the same placement as Orange. For opaque pixels a
    // small raw-palette set and sparse per-pose exceptions recover its exact
    // Orange material membership. Load only for native Black or Midnight edits.
    sealed class BlackMask {
        internal static readonly Lazy<BlackMask> Shared=new(()=>new BlackMask());
        internal readonly HashSet<uint> Fur=new();
        readonly int[] offsets=new int[Poses+FineBank.Total+1];
        readonly byte[] deltas;
        BlackMask(){
            using var input=File.OpenRead(Path.Combine(AppContext.BaseDirectory,"BlackMask.dat"));
            using var reader=new BinaryReader(input);
            if(!reader.ReadBytes(4).AsSpan().SequenceEqual("BM70"u8)||reader.ReadInt32()!=6697)
                throw new InvalidDataException("Invalid Black material mask.");
            for(int i=0;i<6697;i++)
                if(!Fur.Add(0xff000000u|reader.ReadByte()|((uint)reader.ReadByte()<<8)|((uint)reader.ReadByte()<<16)))
                    throw new InvalidDataException("Duplicate Black material.");
            using var decoder=new System.IO.Compression.BrotliStream(input,System.IO.Compression.CompressionMode.Decompress);
            var lengths=new ushort[offsets.Length-1];
            decoder.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(lengths.AsSpan()));
            for(int i=0;i<lengths.Length;i++)offsets[i+1]=checked(offsets[i]+lengths[i]);
            if(offsets[^1]!=3160028)throw new InvalidDataException("Invalid Black pose lengths.");
            deltas=new byte[offsets[^1]];
            decoder.ReadExactly(deltas);
            if(decoder.ReadByte()!=-1)throw new InvalidDataException("Trailing Black data.");
        }
        internal void Correct(int pose,int[] mask,int natural){
            int i=0,end=offsets[pose+1];
            for(int at=offsets[pose];at<end;){
                int d=0,shift=0,b;
                do{
                    if(at==end||shift>14)throw new InvalidDataException("Invalid Black material delta.");
                    b=deltas[at++];d|=(b&127)<<shift;shift+=7;
                }while(b>=128);
                i+=d;
                if((uint)i>=Size)throw new InvalidDataException("Invalid Black material position.");
                mask[i]=mask[i]<0?natural:-1;
            }
        }
    }
}
