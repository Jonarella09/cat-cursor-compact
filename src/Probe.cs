using System.Numerics;
internal sealed partial class FurSurface {
    // Only count pinholes on the ear-root/crown contact, not natural gaps
    // between the end of the head and the next body segment.
    internal int CrownMisses(Pattern p,uint[] frame){
        int holes=0;
        for(int y=4;y<176;y++)for(int x=4;x<176;x++){
            int i=x+y*N;
            if(frame[i]!=0xff000000u+p.Ink[0]&&frame[i]!=0xff000000u+p.Ink[1])continue;
            if(Coordinate(i,x,y,out var v)!=6||v.Y<=13||MathF.Abs(v.Z)>=8||MathF.Abs(MathF.Abs(v.X)-12)>=6)continue;
            int covered=0;
            for(int d=1;d<=4;d++)foreach(int off in new[]{-1,1,-N,N})
                if(frame[i+off*d]==0xff000000u+CoverageTest.Blue)covered++;
            if(covered>=8)holes++;
        }
        return holes;
    }
}
