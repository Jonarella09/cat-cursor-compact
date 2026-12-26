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
    void PaintOriginal(Rectangle rect,Span<uint> output,bool mapped,bool compiled){
        if(mapped&&brushes==null)return;
        int pigment=pattern.Ink[0],eye=pattern.Ink[3],pupil=Coats.For(pattern.Base).Pupil;
        for(int y=rect.Top;y<rect.Bottom;y++){
            int stop=y*N+rect.Right;
            for(int i=y*N+rect.Left;i<stop;i++){
                int id=colors[i];
                if(!mapped){
                    if(depth[i]<-500)continue;
                    colors[i]=id=1<<26|1<<25;
                }
                if(brushes==null||id<0)continue;
                int color;
                if(compiled){
                    if((id&1<<26)!=0)continue;
                    color=id&0xffffff;
                }else{
                    if((id&1<<25)==0)continue;
                    int part=Coordinate(i,i%N,y,out Vector3 v);
                    if(part==6&&ModelView.EyeArea(v))continue;
                    color=brushes.Lookup(part,v,-1);
                    if(color<0)continue;
                }
                if(OnFur(output[i],pigment,eye,pupil))output[i]=0xff000000u|(uint)color;
            }
        }
    }
}
