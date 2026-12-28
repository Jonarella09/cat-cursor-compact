// The field stores twice the depth in five-pixel cells. At occlusions
// the visible surface can change discontinuously. Limit that derivative
// before projection so a five-pixel span cannot collapse onto itself.
internal static class BoundedTurnGrid {
    internal static readonly byte[] Field=Build();
    static byte[] Build(){
        var a=TurnGrid.Values;
        // Mutate once, before the first sample. Never filter the actual artwork.
        Span<byte> tmp=stackalloc byte[1369];
        for(int h=0;h<64;h++){
            var q=a.AsSpan(1369*h,1369);
            for(int pass=0;pass<2;pass++){
                q.CopyTo(tmp);
                for(int y=1;y<36;y++)
                for(int x=1;x<36;x++){
                    int i=y*37+x,c=tmp[i],l=tmp[i-1],r=tmp[i+1],t=tmp[i-37],b=tmp[i+37];
                    if(Math.Abs(l-c)>18||Math.Abs(r-c)>18||Math.Abs(t-c)>18||Math.Abs(b-c)>18)
                        q[i]=(byte)((4*c+2*(l+r+t+b)+tmp[i-38]+tmp[i-36]+tmp[i+36]+tmp[i+38]+8)/16);
                }
            }
            for(int i=0;i<1369;i++){
                int lo=0,hi=255;
                if(i%37!=0){lo=q[i-1]-32;hi=q[i-1]+32;}
                if(i>=37){lo=Math.Max(lo,q[i-37]-32);hi=Math.Min(hi,q[i-37]+32);}
                q[i]=(byte)Math.Clamp((int)q[i],lo,hi);
            }
        }
        return a;
    }
}
