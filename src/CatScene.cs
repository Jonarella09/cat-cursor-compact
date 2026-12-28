using System.Drawing.Drawing2D;
using T=CatTheme;

// One short reaction on selection. Repaint only the moving area between frames.
internal sealed class CatScene:Control
{
    Bitmap? art;
    int rgb=OptionalDot.Default,action=-1,last=-1;
    Atlas? film;
    readonly System.Windows.Forms.Timer timer=new(){Interval=16};
    readonly System.Diagnostics.Stopwatch time=new();
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="SystemParametersInfoW")]
    static extern bool Animations(uint flag,uint parameter,out int enabled,uint options);
    Bitmap? pointer;
    internal void SetDot(int value,DotLook look=default){
        rgb=value;
        pointer?.Dispose();pointer=look.Classic?null:look.Image(value,96);Invalidate();
    }
    protected override void OnVisibleChanged(EventArgs e){
        base.OnVisibleChanged(e);
        if(!Visible)Stop();
    }
    void Stop(){
        timer.Stop();time.Reset();film?.Dispose();film=null;last=-1;
    }
    // All poses come from the same paintable animation atlas as the pointer.
    // A selection plays once and releases its decoder. The bitmap stays put.
    internal void Replay(){
        if(shown==null||!Visible||FindForm()?.WindowState==FormWindowState.Minimized)return;
        if(Animations(0x1042,0,out int enabled,0)&&enabled==0)return;
        Stop();
        action=(action+1)%5;
        try{
            film=new Atlas(shown.Value);
            time.Restart();Frame(0);timer.Start();
        }catch(Exception ex)when(ex is IOException or InvalidDataException or UnauthorizedAccessException){Stop();}
    }
    void Advance(){
        if(!Visible||FindForm()?.WindowState==FormWindowState.Minimized){Stop();return;}
        try{Frame(time.Elapsed.TotalSeconds);}
        catch(Exception ex)when(ex is IOException or InvalidDataException or UnauthorizedAccessException){Stop();}
    }
    static (int first,int count,double length) Clip(int id)=>id switch{
        0=>(49*64+11*26,26,.72),
        1=>(Atlas.Purr+2*80,80,2.6),
        2=>(Atlas.Action+5*128,32,.83),
        3=>(Atlas.Spin+2*112,112,3.6),
        _=>(Atlas.Action+5*128+32,96,2.8)
    };
    unsafe void Frame(double seconds){
        if(film==null||art==null)return;
        var (first,count,length)=Clip(action);
        int key=first+Math.Min(count-1,(int)(seconds*count/length));
        if(key!=last){
            var data=art.LockBits(new Rectangle(0,0,180,180),System.Drawing.Imaging.ImageLockMode.WriteOnly,art.PixelFormat);
            try{film.Expand(key,new Span<uint>((void*)data.Scan0,180*180),out _,out _);}
            finally{art.UnlockBits(data);}
            last=key;
            Invalidate(new Rectangle(Width-this.U(305),0,this.U(230),Height));
        }
        if(seconds>=length)Stop();
    }
    internal void CheckMotion(){
        var original=shown!.Value;
        ShowCoat(Coat.Calico,caption);
        if(Animations(0x1042,0,out int yes,0)&&yes!=0&&!timer.Enabled)throw new Exception("Selection missed banner preview");
        ShowCoat(original,caption);Stop();
        var keys=new HashSet<int>();
        for(int i=0;i<5;i++){
            Stop();action=(action+1)%5;film=new Atlas(shown!.Value);
            Frame(0);int first=last;
            Frame(Clip(action).length*.45);
            if(last==first||!keys.Add(last))throw new Exception("Banner action did not change");
            Frame(5);if(timer.Enabled||film!=null)throw new Exception("Banner stayed active");
        }
        Stop();action=0;film=new Atlas(shown!.Value);Frame(.30);Stop();
    }
    string name="",caption="";
    Coat? shown;
    internal CatScene(){DoubleBuffered=true;ResizeRedraw=true;AccessibleRole=AccessibleRole.Graphic;timer.Tick+=(_,_)=>Advance();}
    internal void ShowCoat(Coat selected,string status,bool refresh=false){
        if(refresh||shown!=selected){
            bool changed=shown!=null&&shown!=selected;
            Stop();shown=selected;name=Coats.For(selected).Name;
            if(changed&&art!=null)Replay();
            if(film==null){var next=Desk.Cat(selected);art?.Dispose();art=next;}
        }else if(caption==status)return;
        caption=status;AccessibleName=name+". "+caption;Invalidate();
    }
    protected override void Dispose(bool disposing){if(disposing){Stop();timer.Dispose();art?.Dispose();pointer?.Dispose();}base.Dispose(disposing);}
    protected override void OnPaint(PaintEventArgs e){
        int u(double n)=>this.U(n);
        var g=e.Graphics;g.Clear(T.Paper);g.SmoothingMode=SmoothingMode.AntiAlias;
        int w=Width,h=Height;
        Color c(int day,int night)=>Color.FromArgb(unchecked((int)0xff000000)|(T.Dark?night:day));
        var sky=c(0xffdfb4,0x38334f);
        var fg=c(0x402f2a,0xfff6e5);
        var far=c(0xf1af84,0x584d6e);
        var near=c(0x80b79b,0x36705f);
        var grass=c(0x306952,0x215247);
        void Dot(Color color,float cx,float cy,float radius){
            using var b=new SolidBrush(color);g.FillEllipse(b,cx-radius,cy-radius,radius*2,radius*2);
        }
        using var clip=new GraphicsPath();int k=u(32);
        clip.AddArc(0,0,k,k,180,90);clip.AddArc(w-k,0,k,k,270,90);
        clip.AddArc(w-k,h-k,k,k,0,90);clip.AddArc(0,h-k,k,k,90,90);clip.CloseFigure();
        var state=g.Save();g.SetClip(clip);
        using(var b=new SolidBrush(sky))g.FillPath(b,clip);
        int x=w-u(97),y=u(40);
        Dot(c(0xffefae,0xffdfae),x,y,u(25));
        if(T.Dark)Dot(sky,x-u(10),y-u(10),u(23));
        void Hill(Color col,float y0,float a,float b,float y3){
            using var path=new GraphicsPath();
            path.AddBezier(0,h*y0,w*.44f,h*a,w*.67f,h*b,w,h*y3);path.AddLine(w,h+2,0,h+2);path.CloseFigure();
            using var brush=new SolidBrush(col);g.FillPath(brush,path);
        }
        Hill(far,1.12f,1.07f,.4f,.58f);
        Hill(near,.88f,.69f,1.11f,.43f);
        Hill(grass,.88f,1.09f,.84f,.73f);
        void Sprig(int l,int b,int dh,int lean,Color leaf){
            using var pen=new Pen(leaf,u(2)){EndCap=LineCap.Round};
            g.DrawLine(pen,l,b,l+lean,b-dh);
            for(int i=1;i<=3;i++){
                float d=i*.24f;
                float px=l+d*lean,py=b-d*dh;
                float sign=(i%2==0?-1:1);
                using var p=new GraphicsPath();
                p.AddBezier(px,py,px+u(4)*sign,py-u(11),px+u(14)*sign,py-u(10),px+u(16)*sign,py-u(11));
                p.AddBezier(px+u(16)*sign,py-u(11),px+u(16)*sign,py-u(3),px+u(7)*sign,py,px,py);
                using var f=new SolidBrush(leaf);g.FillPath(f,p);
            }
        }
        Sprig(w-u(18),h,u(79),-u(15),grass);
        Sprig(w-u(57),h,u(49),u(8),c(0x4c8667,0x45846b));
        Sprig(u(16),h+u(7),u(37),u(9),grass);
        for(int j=0;j<5;j++){
            int a=w-u(62+109*j),b=h-u(11+(j%2)*7);
            Dot(c(0xffde93,0xb0dbb8),a,b,u(2));Dot(c(0xffde93,0xb0dbb8),a+u(6),b+u(2),u(1.4));
        }
        for(int j=0;j<5;j++){
            int sx=w-u(135+43*j),sy=u(17+(j*27)%45);
            using var pen=new Pen(c(0xfff8da,0xffdca9),u(1.6f)){StartCap=LineCap.Round,EndCap=LineCap.Round};
            g.DrawLine(pen,sx-u(3),sy,sx+u(3),sy);g.DrawLine(pen,sx,sy-u(4),sx,sy+u(4));
        }
        int size=Math.Min(u(215),(int)(h*1.24)),cx=w-u(191);
        if(art!=null){
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.DrawImage(art,new Rectangle(cx-size/2,h/2-size/2+u(3),size,size));
        }
        float px=cx+size*.34f,py=h*.49f;
        if(pointer!=null)g.DrawImage(pointer,px-u(26),py-u(26),u(52),u(52));
        else{
            Dot(Color.FromArgb(23,25,39),px,py,u(9));
            Dot(c(0xfff9ef,0xfff2dc),px,py,u(8));
            Dot(Color.FromArgb(unchecked((int)0xff000000)|rgb),px,py,u(6));
        }
        g.Restore(state);
        using var title=Desk.Typeface(this,34,true);using var sub=Desk.Typeface(this,15);
        Desk.Text(g,name,title,new(u(32),h/2-u(45),w-u(355),u(52)),fg);
        Desk.Text(g,caption,sub,new(u(34),h/2+u(6),w-u(348),u(25)),fg);
    }
}
