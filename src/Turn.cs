using System.Runtime.CompilerServices;
using static System.Math;
internal sealed partial class Renderer {
    // Projection corrects the drawing only. Preserve the hit point, gesture timing,
    // pose cache and decoder's prior-frame buffer for consecutive delta patches.
    internal int TurnUnits {get; private set;}
    internal int TurnYaw {get; private set;}
    internal int AnchorX=>90-dx;
    internal int AnchorY=>90-dy;
    void ProjectHeading(bool free,int key){
        TurnUnits=0;
        if(free&&State==0&&Abs(lean)>.00001&&key>=Atlas.Idle&&key<Atlas.Idle+32*312){
            TurnYaw=Heading32*2;
            TurnUnits=(int)Round(lean*87);
            return;
        }
        if(!free || menuEase>0 || lay>0 || Loading || Playing || Opacity!=255 ||
           !((uint)key<3136 || key>=Atlas.Brake&&key<Atlas.Idle))return;
        int yaw=key>=Atlas.Brake?Heading32*2:heading;
        double remain=IEEERemainder(angle-Step*yaw,Tau);
        if(Abs(remain)>.16)return;
        // The gait solver is authoritative on rapid reversals. Fade the residual
        // before entering a stationary loop to avoid a snap when the tail takes over.
        double weight=(1-Ease(2.6,6.5,Abs(angVel)))*(1-Ease(.12,.38,quiet));
        TurnYaw=yaw;
        TurnUnits=(int)Round(Clamp(remain,-.11,.11)*weight*1024);
    }
}

internal sealed unsafe partial class Surface {
    int turn,turnYaw,turnX,turnY;
    // Use one inverse gather for both the sub-heading correction and the normal
    // display scaling. Compute the slope once per short span, not once per pixel.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    void TurnPixels(int length,int left,int top,int right,int bottom) {
        // Both sides of the seam project through the same midpoint field.
        // A stored unit equals 1/20 pixel over a full 5.625-degree step.
        var field=TurnCalibration.Field;
        int b=((turnYaw+(turn<0?63:0))&63)*37*37*2;
        double step=N/(double)length;
        float scale=(float)(-turn*65536.0/(1024*20*(PI/32)));
        int spacing=Max(3,(int)Round(5/step));
        uint* src=(uint*)source;
        new Span<uint>((void*)dib,crop.Width*crop.Height).Clear();
        int xmin=support.Width,xmax=-1,ymin=support.Height,ymax=-1;
        Span<float> row=stackalloc float[74];
        for(int y=top;y<bottom;y++){
            double sy=(y+.5)*step-.5;
            double v=Clamp((sy+.5-turnY+125)/5,0,35.99999);
            int j=(int)v; float fy=(float)(v-j);
            int off=b+j*74;
            for(int i=0;i<74;i++)
                row[i]=scale*((field[off+i]-128)+(field[off+i+74]-field[off+i])*fy);
            uint* dest=(uint*)dib+(support.Y+y-top)*crop.Width+support.X;
            int end=left;
            int yBase=(int)Round(sy*65536);
            ProjectSpan((left+.5)*step-.5,turnX,row,yBase,out int posX,out int posY);
            while(end<right){
                int begin=end;
                end=Min(right,begin+spacing);
                ProjectSpan((end+.5)*step-.5,turnX,row,yBase,out int next,out int nextY);
                int dx=(next-posX)/(end-begin),vy=(nextY-posY)/(end-begin);
                for(int i=begin;i<end;i++,posX+=dx,posY+=vy){
                    int xx=posX>>16,yy=posY>>16;
                    if((uint)xx>=N-1||(uint)yy>=N-1){*dest++=0;continue;}
                    uint xw=(uint)(((posX&65535)+128)>>8);
                    uint yw=(uint)(((posY&65535)+128)>>8);
                    uint* p=src+yy*N+xx;
                    // Most taps sample a flat interior or transparent exterior.
                    // When all four channels match the filter returns that word.
                    uint a=p[0],b0=p[1],c=p[N],d=p[N+1];
                    *dest++=((a^b0)|(a^c)|(a^d))==0 ? a : Mix(Mix(a,b0,xw),Mix(c,d,xw),yw);
                }
                posX=next;posY=nextY;
            }
            // Scan the completed row with the framework's vectorized comparison.
            // Test all premultiplied channels, including faint antialiasing.
            var line=new ReadOnlySpan<uint>(dest-support.Width,support.Width);
            int firstInk=line.IndexOfAnyExcept(0u);
            if(firstInk<0)continue;
            xmin=Min(xmin,firstInk);xmax=Max(xmax,line.LastIndexOfAnyExcept(0u));
            ymin=Min(ymin,y-top);ymax=y-top;
        }
        if(xmax>=xmin&&ymax>=ymin){
            damage=support=new Rectangle(support.X+xmin,support.Y+ymin,xmax-xmin+1,ymax-ymin+1);
        }
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void ProjectSpan(double x,int anchor,ReadOnlySpan<float> row,int yBase,out int px,out int py){
        double a=Clamp((x+.5-anchor+90)/5,0,35.99999);
        int j=(int)a*2;
        double f=a-(j>>1);
        px=(int)Round(x*65536+row[j]+(row[j+2]-row[j])*f);
        py=yBase+(int)Round(row[j+1]+(row[j+3]-row[j+1])*f);
    }
}
