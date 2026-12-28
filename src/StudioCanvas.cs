using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

internal sealed partial class CoatStudio
{
    void ConfigureStage(){
        stage.AccessibleName="3D coat canvas";
        stage.AccessibleDescription="Drag to paint. Right-drag to orbit. Press G for camera angles, End for the underside. Press V for cursor view. Ctrl and scroll to zoom.";
        stage.AccessibleRole=AccessibleRole.Graphic;
        stage.Paint+=DrawCat;
        stage.Resize+=(_,_)=>Place();
        stage.MouseWheel+=(_,e)=>{
            if(drawing||turning||panning)return;
            if(ModifierKeys.HasFlag(Keys.Control))Zoom(Math.Sign(e.Delta)*25,e.Location);
            else Turn(Math.Sign(e.Delta)*2);
        };
        stage.MouseDown+=(_,e)=>{
            if(drawing||turning||panning)return;
            StopWalk();stage.Focus();
            grab=e.Location;
            cursor=e.Location;
            if(e.Button==MouseButtons.Right){
                turnFrom=heading;initialYaw=yaw;initialPitch=pitch;turning=true;stage.Cursor=spatial?Cursors.SizeAll:Cursors.SizeWE;
            }else if(e.Button==MouseButtons.Middle){
                panning=true;panFrom=pan;stage.Cursor=Cursors.SizeAll;
            }else if(e.Button==MouseButtons.Left){
                if(tool==2){Sample(e.Location);return;}
                drawing=true;previous=e.Location;stroking=false;Stroke(e.Location);
            }
            stage.Capture=drawing||turning||panning;
        };
        stage.MouseMove+=(_,e)=>{
            var lastPoint=cursor;
            cursor=e.Location;
            if(turning){
                int diff=(int)Math.Round((e.X-grab.X)*64d/Math.Max(1,stage.Width));
                if(spatial)Orbit(initialYaw+360d*(e.X-grab.X)/Math.Max(1,stage.Width),initialPitch+210d*(e.Y-grab.Y)/Math.Max(1,stage.Height));
                else Turn(turnFrom+diff-heading);
            }else if(panning){
                pan=new(panFrom.X+e.X-grab.X,panFrom.Y+e.Y-grab.Y);Place();
            }else if(drawing)Stroke(e.Location);
            else{Retouch(lastPoint);Retouch(cursor);}
        };
        stage.MouseLeave+=(_,_)=>{Retouch(cursor);cursor=null;};
        stage.MouseUp+=(_,_)=>stage.Capture=false;
        stage.MouseCaptureChanged+=(_,_)=>{
            if(stage.Capture)return;
            if(turning)Place();
            drawing=turning=stroking=panning=false;stage.Cursor=Cursors.Cross;stage.Invalidate();
        };
        rail.AccessibleRole=AccessibleRole.Slider;
        rail.Cursor=Cursors.SizeWE;hints.SetToolTip(rail,"Drag to turn the cat. Home faces forward.");
        rail.Paint+=DrawRail;
        void Scrub(int x){
            int n=(int)Math.Round((x-D(10))*64d/Math.Max(1,rail.Width-D(20)))-32;
            Turn(Math.Clamp(n,-32,31)-heading);
        }
        rail.MouseDown+=(_,e)=>{rail.Focus();rail.Capture=true;Scrub(e.X);};
        rail.MouseMove+=(_,e)=>{if(rail.Capture)Scrub(e.X);};
        rail.MouseUp+=(_,_)=>rail.Capture=false;
        rail.MouseWheel+=(_,e)=>Turn(Math.Sign(e.Delta)*2);
    }
    float BrushRadius()=>tool==2?D(6):spatial?Math.Max(2f,model.Scale*Radius*picture.Width/RasterSize().Width):Radius*1.16f*picture.Width/180;
    void Retouch(Point? point){
        if(point is not Point at)return;
        int r=(int)Math.Ceiling(BrushRadius())+D(4);
        stage.Invalidate(new Rectangle(at.X-r,at.Y-r,2*r+1,2*r+1));
    }
    void DrawRail(object? _,PaintEventArgs e){
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        float span=rail.Width-D(20),mid=rail.Height*.5f;
        float X(int n)=>D(10)+n/64f*span;
        using var p=new Pen(StudioArt.Mix(CatTheme.Paper,CatTheme.Muted,65),DeviceDpi/96f);
        for(int i=0;i<=64;i+=2){
            var tick=D(i%16==0?8:i%8==0?6:3);
            g.DrawLine(p,X(i),mid-tick,X(i),mid+tick);
        }
        float x=X((heading+32)&63);
        using var brush=new SolidBrush(CatTheme.Accent);
        g.FillEllipse(brush,x-D(9),mid-D(9),D(18),D(18));
        using var mark=new Pen(CatTheme.AccentInk,D(2));
        g.DrawLine(mark,x,mid-D(4),x,mid+D(4));
    }
    void ViewMenu()=>MenuUnder(view,("3D model",()=>SwitchView(true),spatial),("Exact cursor",()=>SwitchView(false),!spatial));
    void SyncAtlas(){
        if(bank==null||!bank.Supports(Current)){
            var next=new Atlas(Coat.Custom,Current);bank?.Dispose();bank=next;
        }else bank.Fur!.Set(Current);
    }
    void SwitchView(bool useModel){
        StopWalk();if(spatial==useModel)return;
        if(useModel&&seated){seated=false;Mark(poses[pose],true);}
        spatial=useModel;pan=default;
        if(!spatial)SyncAtlas();
        stage.AccessibleName=spatial?"3D coat canvas":"Cursor canvas";
        PerformLayout();Zoom(100-zoom);RefreshCat();Guide();
    }
    internal void Turn(int n)=>Orbit(((heading+n)&63)*5.625,pitch);
    void Orbit(double nextYaw,double nextPitch){
        yaw=(nextYaw%360+360)%360;pitch=Math.Clamp(nextPitch,-90,90);
        heading=((int)Math.Round(yaw/5.625))&63;
        RefreshCat();
    }
    void Zoom(int delta,Point? anchor=null){
        int old=zoom;zoom=Math.Clamp(zoom+delta,100,300);
        if(anchor is Point a){
            float ratio=(float)zoom/old;
            pan=new((int)Math.Round((a.X-stage.Width/2f)*(1-ratio)+pan.X*ratio),
                (int)Math.Round((a.Y-stage.Height/2f)*(1-ratio)+pan.Y*ratio));
        }
        if(zoom==100)pan=default;
        fit.Text=zoom+"%";fit.AccessibleName=zoom+" percent, fit in view";
        zoomOut.Enabled=zoom>100;zoomIn.Enabled=zoom<300;
        Place();Guide();
    }
    void Place(){
        if(spatial){
            int w=Math.Max(1,stage.Width*zoom/100),h=Math.Max(1,stage.Height*zoom/100);
            int xmax=Math.Max(0,(w-stage.Width)/2),ymax=Math.Max(0,(h-stage.Height)/2);
            pan=new(Math.Clamp(pan.X,-xmax,xmax),Math.Clamp(pan.Y,-ymax,ymax));
            picture=new(-xmax+pan.X,-ymax+pan.Y,w,h);
            stage.Invalidate();return;
        }
        if(bank==null)return;
        var box=bank.Bounds;
        if(box.Width<=0||stage.Width<=1||stage.Height<=1)return;
        float scale=Math.Min(stage.Width*.87f/box.Width,stage.Height*.86f/box.Height)*zoom/100f;
        int span=Math.Max(1,(int)Math.Round(180*scale));
        int rangeX=Math.Max(0,(int)((box.Width*scale-stage.Width*.87f)*.5f));
        int rangeY=Math.Max(0,(int)((box.Height*scale-stage.Height*.86f)*.5f));
        pan=new(Math.Clamp(pan.X,-rangeX,rangeX),Math.Clamp(pan.Y,-rangeY,rangeY));
        picture=new(pan.X+(stage.Width-(int)((2*box.Left+box.Width)*span/180f))/2,
            pan.Y+(stage.Height-(int)((2*box.Top+box.Height)*span/180f))/2,span,span);
        stage.Invalidate();
    }
    unsafe void RefreshCat(){
        if(!spatial){
        int key=pose==1?64+heading*28+walkFrame:ModelView.IdentityKey(pose,heading);
        var bits=image.LockBits(new(0,0,180,180),ImageLockMode.WriteOnly,image.PixelFormat);
        try{
            var pixels=new Span<uint>((void*)bits.Scan0,180*180);
            if(seated)bank!.Seated(heading,pixels);else bank!.Expand(key,pixels,out _,out _);
        }
        finally{image.UnlockBits(bits);}
        }
        angle.Text=(Math.Round(spatial?yaw:(seated?(heading+1)&62:heading)*5.625)%360)+"°";
        rail.AccessibleName="Rotate cat, "+angle.Text;
        rail.Invalidate();Place();
    }
    Size RasterSize(){
        // Pan a zoomed view without reallocating the backing store on each move.
        double cap=1540;
        double factor=Math.Min(1,cap/Math.Max(1,Math.Max(picture.Width,picture.Height)));
        return new(Math.Max(1,(int)Math.Round(picture.Width*factor)),Math.Max(1,(int)Math.Round(picture.Height*factor)));
    }
    Bitmap RenderModel(){
        var sz=RasterSize();
        return model.Render(sz.Width,sz.Height,yaw,pitch,pose,Current);
    }
    Point ModelPoint(Point p){
        var sz=RasterSize();
        return new((int)Math.Floor((p.X-picture.Left)*(double)sz.Width/picture.Width),(int)Math.Floor((p.Y-picture.Top)*(double)sz.Height/picture.Height));
    }
    void DrawCat(object? sender,PaintEventArgs e){
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(CatTheme.Paper);
        using var clip=new GraphicsPath();
        clip.AddRoundedRectangle(new Rectangle(0,0,stage.Width,stage.Height),new Size(D(14),D(14)));
        g.SetClip(clip,CombineMode.Intersect);
        using var fill=new SolidBrush(stage.BackColor);g.FillPath(fill,clip);
        if(!CatTheme.Contrast){
            int stride=D(23);
            using var dots=new SolidBrush(Color.FromArgb(CatTheme.Dark?26:29,CatTheme.Muted));
            Rectangle dirty=e.ClipRectangle;
            int size=D(2),x0=stage.Width/2%stride,y0=stage.Height/2%stride;
            x0+=Math.Max(0,(dirty.Left-x0-size-1)/stride)*stride;
            y0+=Math.Max(0,(dirty.Top-y0-size-1)/stride)*stride;
            for(int y=y0;y<dirty.Bottom+1;y+=stride)
                for(int x=x0;x<dirty.Right+1;x+=stride)g.FillEllipse(dots,x,y,size,size);
        }
        g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
        if(picture.Width>0&&picture.Height>0){
            if(spatial){
                var frame=RenderModel();
                if(frame.Size==picture.Size)g.DrawImageUnscaled(frame,picture.Location);
                else g.DrawImage(frame,picture);
            }else g.DrawImage(image,picture);
        }
        if(cursor is Point point&&!turning&&!panning){
            float r=BrushRadius();
            using var light=new Pen(Color.FromArgb(220,Color.White),D(3));
            using var dark=new Pen(Color.FromArgb(224,Color.Black),D(1));
            g.DrawEllipse(light,point.X-r,point.Y-r,2*r,2*r);g.DrawEllipse(dark,point.X-r,point.Y-r,2*r,2*r);
        }
        g.ResetClip();
    }
    Point Source(Point p)=>new((int)Math.Floor((p.X-picture.Left)*180d/picture.Width),(int)Math.Floor((p.Y-picture.Top)*180d/picture.Height));
    void Sample(Point p){
        if(!picture.Contains(p))return;
        if(spatial){
            RenderModel();var hit=ModelPoint(p);int rgb=model.Sample(hit.X,hit.Y);
            if(rgb>=0)SetPaint(rgb);else status.Text="Pick a color on the cat.";
            return;
        }
        var q=Source(p);
        var c=image.GetPixel(q.X,q.Y);
        if(c.A==255)SetPaint(c.ToArgb()&0xffffff);
        else status.Text="Pick a color on the cat, inside its outline.";
    }
    // Only head and body use local X. The legs and ears use paired chains.
    static Spot Opposite(Spot s)=>s with{X=-s.X,Part=s.Part switch{1=>2,2=>1,3=>4,4=>3,7=>8,8=>7,_=>s.Part}};
    Size pickSize;
    Spot lastDab;
    void Stroke(Point p){
        if(picture.Width==0||tip==2&&stroking)return;
        // The camera is fixed while painting. Pigment edits don't change the hit map.
        if(spatial&&(!drawing||!stroking||pickSize!=RasterSize())){RenderModel();pickSize=RasterSize();}
        var spots=new List<Spot>();
        int count=1+Math.Max(Math.Abs(p.X-previous.X),Math.Abs(p.Y-previous.Y))/3;
        for(int i=1;i<=count;i++){
            var pos=new Point(previous.X+(p.X-previous.X)*i/count,previous.Y+(p.Y-previous.Y)*i/count);
            if(!stage.ClientRectangle.Contains(pos))continue;
            var q=spatial?ModelPoint(pos):Source(pos);
            int ink=tool==1?-1:paint;
            Spot spot;
            bool hit=spatial?model.Pick(q.X,q.Y,Radius,ink,out spot):bank!.Fur!.Pick(q.X,q.Y,Radius,ink,out spot);
            if(!hit||!spot.Valid||!Allowed(spot.Part))continue;
            if(tip==1&&(stroking||spots.Count>0)&&!SpaceDabs(lastDab,spot))continue;
            var mate=mirror.Checked?Opposite(spot):spot;
            bool paired=mate!=spot;
            int length=design.Marks.Length+spots.Count;
            if(length+(paired?2:1)>Pattern.Limit){
                NoRoom();break;
            }
            int countBefore=upper?design.Marks.Length-cut:cut;
            length=countBefore+spots.Count;
            Spot At(int n)=>n<countBefore?design.Marks[n+(upper?cut:0)]:spots[n-countBefore];
            if(length>0&&At(length-1)==spot||paired&&length>=2&&At(length-2)==spot&&At(length-1)==mate)continue;

            lastDab=spot;spots.Add(spot);if(paired)spots.Add(mate);
            if(tip==2)break;
        }
        previous=p;
        if(spots.Count==0)return;
        if(spots[^1].Part is >=1 and <=5 or >=7)status.Text="Socks, ears and tail marks wrap around each section.";
        else Guide();
        if(!stroking){Remember();stroking=true;}
        AddSpots(spots);
    }
    internal void TestStroke(){
        previous=new Point(stage.Width/2,stage.Height/2);
        Stroke(previous);stroking=false;
    }
}
