using V=System.Numerics.Vector3;
using static System.MathF;

internal sealed partial class ModelView
{
    // The source pose bank stores authored stripe and joint ink as distinct
    // coverage values. Keep just two nearby views. Sample the visible 3D
    // point in their camera bases, independent of editor zoom and background.
    readonly DetailFrame[] frames=[new(),new()];
    PoseFile? moving;
    IdleFile? resting;
    DetailFrame? first,second;
    float detailBlend,detailWeight;
    sealed class DetailFrame
    {
        internal int key=-1;
        readonly uint[] data=new uint[180*180];
        readonly System.Numerics.Vector2[] coverage=new System.Numerics.Vector2[180*180];
        float originX,originY;
        Rectangle box;
        readonly byte[] cast=new byte[180*180];
        int yMin,yMax,xMin,xMax;
        public V Frame(int w,int h)=>new(
            (box.Left+box.Width*.5f-originX-.5f)/1.16f,
            (box.Top+box.Height*.5f-originY-.5f)/1.16f,
            1.16f*Min(.87f*w/box.Width,.86f*h/box.Height));
        public float Shadow(float u,float v){
            float x=originX+1.16f*u,y=originY+1.16f*v;
            if(y<yMin||y>=yMax||x<xMin||x>=xMax)return 0;
            int ix=(int)x,iy=(int)y,i=ix+180*iy;
            float a=cast[i]+(cast[i+1]-cast[i])*(x-ix);
            float b=cast[i+180]+(cast[i+181]-cast[i+180])*(x-ix);
            return a+(b-a)*(y-iy);
        }
        V ax,ay;
        internal void Load(ModelView owner,int pose,int n){
            key=IdentityKey(pose,n);
            int dx,dy;
            if(pose==2){
                owner.resting??=new("OrangeIdle",Coat.Calico);
                owner.resting.Expand(key-Atlas.Idle,data,out dx,out dy);
            }else{
                owner.moving??=new("Orange",Atlas.Extra,3,Coat.Calico);
                owner.moving.Expand(key,data,out dx,out dy);
            }
            box=pose==2?owner.resting!.Bounds:owner.moving!.Bounds;
            xMin=yMin=180;xMax=yMax=0;
            originX=89.5f-dx;originY=89.5f-dy;
            var (sin,cos)=SinCos(n*Tau/64);
            ax=(cos*V.UnitX+sin*Front)*1.16f;
            ay=(.3746066f*(cos*Front-sin*V.UnitX)-.927184f*Up)*1.16f;
            for(int i=0;i<data.Length;i++){
                uint m=data[i]>>16;
                cast[i]=0;
                if(data[i]!=0&&(data[i]&0xffffff)==0&&data[i]>>24<255){
                    cast[i]=(byte)(data[i]>>24);
                    int x=i%180,y=i/180;
                    xMin=Math.Min(x,xMin);xMax=Math.Max(x,xMax);
                    yMin=Math.Min(y,yMin);yMax=Math.Max(y,yMax);
                }
                float k=((data[i]>>8)&255)/255f;
                coverage[i]=m switch{2=>new(k,0),3=>new(0,k),_=>default};
            }
            xMin=Math.Max(0,xMin-1);xMax=Math.Min(179,xMax+1);
            yMin=Math.Max(0,yMin-1);yMax=Math.Min(179,yMax+1);
        }
        internal System.Numerics.Vector2 Get(V pt){
            float x=originX+V.Dot(ax,pt),y=originY+V.Dot(ay,pt);
            if(x<0||y<0||x>=179||y>=179)return default;
            int ix=(int)x,iy=(int)y,i=ix+180*iy;
            float tx=x-ix,ty=y-iy;
            var a=coverage[i]+(coverage[i+1]-coverage[i])*tx;
            var b=coverage[i+180]+(coverage[i+181]-coverage[i+180])*tx;
            return a+(b-a)*ty;
        }
    }
    internal static int IdentityKey(int pose,int n)=>pose==0?n:pose==1?64+n*28+9:Atlas.Idle+((n+1)/2%32)*312+274;
    void PrepareDetails(){
        detailWeight=Sat(1-Abs((float)pitch-22)/24f);
        if(detailWeight==0)return;
        int step=pose==2?2:1;
        double u=yaw/(step*5.625);
        int a=(int)Math.Floor(u)*step&63,b=(a+step)&63;
        detailBlend=(float)(u-Math.Floor(u));
        int id=IdentityKey(pose,a),nextId=IdentityKey(pose,b);
        if(frames[1].key==id||frames[0].key==nextId)(frames[0],frames[1])=(frames[1],frames[0]);
        first=frames[0];second=frames[1];
        if(first.key!=id)first.Load(this,pose,a);
        if(detailBlend>0&&second.key!=nextId)second.Load(this,pose,b);
    }
    int Details(Pattern p,V position,V local,int part,int ink){
        if(p.BuiltIn&&!Coats.Tabby(p.Base))return ink;
        bool lines=p.BuiltIn||p.Base is Coat.Marmalade or Coat.Tortie or Coat.Tora;
        float stripe=0,seam=0;
        if(detailWeight>0){
            var s=first!.Get(position);
            if(detailBlend>0)s+=(second!.Get(position)-s)*detailBlend;
            stripe=Sat((s.X-.13f)*1.37f)*detailWeight;seam=s.Y*detailWeight;
        }
        if(lines){
            if(detailWeight<1&&TabbyStripe(part,local))stripe+=1-detailWeight;
            if(stripe>.001f){
                if(p.BuiltIn)ink=Mix(ink,p.Ink[1],stripe);
                else if(p.Base==Coat.Tortie)ink=Mix(ink,0x251520,.2f*stripe);
                else if(ink==p.Ink[0])ink=p.Base==Coat.Tora?Mix(ink,0x873e1c,.25f*stripe):Mix(ink,p.Ink[2],stripe);
            }
        }
        if(seam>.005f){
            var edge=p.BuiltIn?p.Ink[2]:p.Base==Coat.Tuxedo&&ink==p.Ink[0]?p.Ink[2]:0x291f29;
            ink=Mix(ink,edge,p.BuiltIn?seam:.5f*seam);
        }
        return ink;
    }
}
