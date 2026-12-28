using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using T=CatTheme;

// This dialog owns a draft. Only the caller can apply it to the system pointer.
internal sealed class DotWindow:Form {
    static readonly string[] shapes=["Dot","Ring","Plus","Diamond","Square","Target","Paw","Heart","Star","Spark","Cat","Clover"];
    static readonly string[] outlines=["Contrast","None","Light","Dark","Custom"];
    readonly Font heading=new("Segoe UI",16,FontStyle.Bold),section=new("Segoe UI",11,FontStyle.Bold);
    readonly CanvasPanel preview=new(){AccessibleRole=AccessibleRole.Graphic,AccessibleName="Pointer preview"};
    readonly TuningRail size=new("Pointer size in pixels",4,20," px");
    readonly OptionRow pulse=new("Pulse on click","Show a ripple around the pointer."){Standalone=true};
    readonly DeskButton fill,edge;
    readonly OptionRow marker=new("Show marker","Replace the Windows arrow."){Standalone=true};
    internal bool ShowMarker=>marker.Checked;
    readonly Choice[] shapeButtons,outlineButtons;
    Bitmap? actual,zoom;
    OptionalDot.SampleCursor? sample;
    readonly System.Windows.Forms.Timer pulseClock=new(){Interval=16};
    long rippleAt;
    Point ripplePoint;
    void EnterSample(){
        if(sample!=null)return;
        try{
            sample=new OptionalDot.SampleCursor(Rgb,Look);
            preview.Cursor=sample.Pointer;
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or ArgumentException){
            LeaveSample();
        }
    }
    void LeaveSample(){
        preview.Cursor=null;sample?.Dispose();sample=null;
    }
    void Ripple(Point where){
        if(!pulse.Checked||!SystemInformation.IsMenuAnimationEnabled)return;
        ripplePoint=where;rippleAt=Environment.TickCount64;pulseClock.Start();
    }
    DotLook rendered;
    int renderedRgb;
    bool loading;
    internal int Rgb{get;private set;}
    internal DotLook Look{get;private set;}

    internal DotWindow(int rgb,DotLook look,bool showMarker=true){
        Text="Pointer style";ShowInTaskbar=ShowIcon=MinimizeBox=MaximizeBox=false;
        StartPosition=FormStartPosition.CenterParent;FormBorderStyle=FormBorderStyle.FixedDialog;
        Font=new("Segoe UI",10);AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new(96,96);
        BackColor=T.Paper;ForeColor=T.Ink;DoubleBuffered=AutoScroll=true;
        var work=Screen.FromPoint(Cursor.Position).WorkingArea;
        ClientSize=new(Math.Min(686,work.Width*96/DeviceDpi-36),Math.Min(638,work.Height*96/DeviceDpi-68));
        AutoScrollMinSize=new(686,638);
        void Place(Control c,int x,int y,int width,int h){
            c.SetBounds(x,y,width,h);c.TabIndex=Controls.Count;Controls.Add(c);
        }
        void Title(string text,int x,int y,int width,bool main=false){
            Place(new Label{Text=text,TextAlign=ContentAlignment.MiddleLeft,Font=main?heading:section},x,y,width,main?39:29);
        }
        Title(Text,22,10,176,true);
        marker.Checked=showMarker;Place(marker,203,4,279,48);
        Place(new DeskButton("Reset to default",()=>LoadStyle(OptionalDot.Default,default)){Quiet=true},502,12,161,37);
        preview.Paint+=DrawPreview;
        preview.MouseEnter+=(_,_)=>EnterSample();
        preview.MouseLeave+=(_,_)=>LeaveSample();
        preview.MouseDown+=(_,e)=>Ripple(e.Location);
        pulseClock.Tick+=(_,_)=>{
            if(Environment.TickCount64-rippleAt>=330)pulseClock.Stop();
            preview.Invalidate();
        };
        Place(preview,24,56,638,139);

        Choice[] Choices(string title,string[] options,int y,bool isShape){
            Title(title,23,y,230);
            var group=new CanvasPanel{AccessibleName=title,AccessibleRole=AccessibleRole.Grouping};
            int cols=isShape?6:options.Length;
            Place(group,22,y+30,642,68*(options.Length/cols));
            var buttons=new Choice[options.Length];
            for(int i=0;i<options.Length;i++){
                var button=buttons[i]=new Choice{Text=options[i],AccessibleName=title+", "+options[i],TabIndex=i};
                int col=i%cols,left=group.Width*col/cols;
                button.SetBounds(left,68*(i/cols),group.Width*(col+1)/cols-left,68);
                group.Controls.Add(button);
                int index=i;
                button.CheckedChanged+=(_,_)=>{
                    if(!loading&&button.Checked)UpdateStyle(isShape?index:Look.Shape,isShape?Look.Outline:index,Look.OutlineColor);
                };
            }
            return buttons;
        }
        shapeButtons=Choices("Shape",shapes,201,true);
        Place(new Label{Text="Move over the preview to try your pointer.",TextAlign=ContentAlignment.MiddleRight,ForeColor=T.Muted},242,201,418,29);
        outlineButtons=Choices("Outline",outlines,371,false);

        Title("Pointer color",23,479,200);Title("Custom outline color",243,479,212);Title("Size in pixels",463,479,180);
        fill=new DeskButton("",()=>ChooseColor(false));
        edge=new DeskButton("",()=>ChooseColor(true)){AccessibleDescription="Choose a color and switch the outline to Custom."};
        Place(fill,22,509,203,44);Place(edge,242,509,203,44);
        Place(size,452,510,210,42);
        size.ValueChanged+=(_,_)=>RefreshStyle();
        Place(pulse,24,566,320,56);pulse.CheckedChanged+=(_,_)=>RefreshStyle();
        var cancel=new DeskButton("Cancel",()=>DialogResult=DialogResult.Cancel);
        var apply=new DeskButton("Apply style",()=>{RefreshStyle();DialogResult=DialogResult.OK;}){Primary=true};
        Place(cancel,370,572,123,46);Place(apply,501,572,163,46);
        AcceptButton=apply;CancelButton=cancel;
        LoadStyle(rgb,look);
        Shown+=(_,_)=>T.Frame(this);
    }

    void LoadStyle(int rgb,DotLook look){
        loading=true;
        Rgb=rgb;Look=look;
        size.Value=look.Diameter;pulse.Checked=look.Pulse;
        shapeButtons[look.Shape].Checked=outlineButtons[look.Outline].Checked=true;
        loading=false;
        RefreshStyle();
    }
    void ChooseColor(bool outline){
        int previous=outline?Look.OutlineColor:Rgb;
        if(CatColors.Choose(this,previous,outline?"Outline color":"Pointer color") is not int chosen)return;
        if(outline)LoadStyle(Rgb,DotLook.Create(Look.Shape,4,Look.Diameter,chosen,Look.Pulse));
        else LoadStyle(chosen,Look);
    }
    void RefreshStyle(){
        if(!loading)UpdateStyle(Look.Shape,Look.Outline,Look.OutlineColor);
    }
    void UpdateStyle(int shape,int outline,int color){
        bool resample=sample!=null;
        if(resample)LeaveSample();
        Look=DotLook.Create(shape,outline,(int)size.Value,color,pulse.Checked);
        void Chip(DeskButton button,int value,string label){
            button.ColorChip=value;button.Text=$"#{value:X6}";
            button.AccessibleName=label+" "+button.Text;button.Invalidate();
        }
        Chip(fill,Rgb,"Choose pointer color");Chip(edge,color,"Choose outline color");
        for(int i=0;i<shapeButtons.Length;i++)
            shapeButtons[i].Sample(DotLook.Create(i,outline,18,color),Rgb);
        for(int i=0;i<outlineButtons.Length;i++)
            outlineButtons[i].Sample(DotLook.Create(shape,i,18,color),Rgb);
        preview.AccessibleDescription=$"{shapes[shape]}, {Look.Diameter} pixels, {outlines[outline]} outline. Compare on light and dark backgrounds.";
        if(resample)EnterSample();
        preview.Invalidate();
    }

    void DrawPreview(object? sender,PaintEventArgs e){
        int U(double n)=>preview.U(n);
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        var r=preview.ClientRectangle;
        int mid=r.Width/2,y=U(53);
        var light=Color.FromArgb(255,254,250);var dark=Color.FromArgb(36,35,47);
        var bounds=Rectangle.Inflate(r,-1,-1);
        Desk.Box(g,bounds,light,U(13),T.Line);
        var state=g.Save();
        g.SetClip(new Rectangle(mid,0,r.Width-mid,r.Height));
        Desk.Box(g,bounds,dark,U(13),T.Line);
        g.Restore(state);
        int half=U(16);
        if(actual==null||zoom==null||rendered!=Look||renderedRgb!=Rgb||actual.Width!=half*2){
            actual?.Dispose();zoom?.Dispose();
            actual=Look.Image(Rgb,2*half);zoom=Look.Image(Rgb,Math.Min(512,U(128)));
            rendered=Look;renderedRgb=Rgb;
        }
        for(int i=0;i<2;i++){
            int x=i==0?r.Width/5:r.Width-r.Width/5;
            var area=new Rectangle(x-U(93),y-U(21),U(186),U(42));
            var fg=i==0?dark:light;
            Desk.Box(g,area,i==0?Color.FromArgb(244,241,237):Color.FromArgb(55,54,69),U(9),
                i==0?Color.FromArgb(216,211,208):Color.FromArgb(90,88,109));
            Desk.Text(g,i==0?"New folder":"Open menu",Font,new(area.Left+U(10),area.Top,U(100),area.Height),fg);
            using var pen=new Pen(fg,Math.Max(1,U(1.5))){LineJoin=LineJoin.Round};
            g.DrawLines(pen,new Point[]{new(x+U(66),y-U(2)),new(x+U(71),y+U(3)),new(x+U(76),y-U(2))});
            g.DrawImageUnscaled(actual,x+U(34)-half,y-half);
            Desk.Text(g,i==0?"Light surface  ·  1×":"Dark surface  ·  1×",Font,new(x-U(96),U(99),U(192),U(30)),i==0?dark:light,TextFormatFlags.HorizontalCenter);
        }
        g.DrawImage(zoom,new Rectangle(mid-U(64),y-U(64),U(128),U(128)));
        var tag=new Rectangle(mid-U(48),U(105),U(96),U(26));
        Desk.Box(g,tag,T.Panel,U(13),T.Line);
        Desk.Text(g,Look.Diameter+" px  ·  4×",Font,tag,T.Ink,TextFormatFlags.HorizontalCenter);
        if(pulseClock.Enabled){
            float t=Math.Min(1,(Environment.TickCount64-rippleAt)/330f);
            int radius=U(8+25*t);
            using var ring=new Pen(Color.FromArgb((int)(215*(1-t)),Color.FromArgb(Rgb|unchecked((int)0xff000000))),U(2));
            g.DrawEllipse(ring,ripplePoint.X-radius,ripplePoint.Y-radius,2*radius,2*radius);
        }
    }

    sealed class Choice:RadioButton {
        Bitmap? image;
        DotLook style;
        int rgb;
        bool hover;
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
        internal Choice(){AutoSize=false;DoubleBuffered=true;Cursor=Cursors.Hand;}
        internal void Sample(DotLook next,int color){
            if(image!=null&&style==next&&rgb==color)return;
            image?.Dispose();image=next.Image(color,64);style=next;rgb=color;Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e){
            int U(double n)=>this.U(n);
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(T.Paper);
            var fg=Checked?(T.Contrast?T.AccentInk:T.Accent):T.Ink;
            Desk.Box(g,Rectangle.Inflate(ClientRectangle,-U(3),-U(3)),Checked?T.Soft:T.Panel,U(10),
                Focused?T.Ink:Checked||hover?T.Accent:T.Line,Focused||Checked?U(2):1);
            // Keep the miniatures legible without cutting through the middle of each shape.
            var card=Checked?T.Soft:T.Panel;
            var fill=Color.FromArgb(rgb|unchecked((int)0xff000000));
            if(Math.Abs(fill.GetBrightness()-card.GetBrightness())<.27f&&!T.Contrast){
                Desk.Box(g,new(Width/2-U(20),U(7),U(40),U(29)),fill.GetBrightness()<.5?Color.FromArgb(246,244,237):Color.FromArgb(44,42,54),U(10));
            }
            if(image!=null){
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.Half;
                g.DrawImage(image,new Rectangle(Width/2-U(19),U(3),U(38),U(38)));
            }
            if(Checked){
                using var pen=new Pen(fg,U(2)){LineJoin=LineJoin.Round};
                g.DrawLines(pen,new Point[]{new(U(12),U(17)),new(U(16),U(21)),new(U(23),U(13))});
            }
            using var text=Desk.Typeface(this,14,Checked);
            Desk.Text(g,Text,text,new(0,U(34),Width,U(25)),fg,TextFormatFlags.HorizontalCenter);
        }
        protected override void Dispose(bool disposing){if(disposing)image?.Dispose();base.Dispose(disposing);}
    }

    protected override void Dispose(bool disposing){
        if(disposing){pulseClock.Dispose();if(sample!=null)LeaveSample();}
        base.Dispose(disposing);
        if(disposing){actual?.Dispose();zoom?.Dispose();heading.Dispose();section.Dispose();}
    }
    internal static int Check(string folder){
        Directory.CreateDirectory(folder);
        foreach(bool dark in new[]{false,true}){
            T.Preview(dark);
            using var dialog=new DotWindow(OptionalDot.Default,default){Opacity=0};
            dialog.Show();
            dialog.LoadStyle(0x0cbaad,DotLook.Create(5,4,14,0x6344b3,true));
            dialog.EnterSample();
            if(dialog.sample==null||dialog.preview.Cursor.Handle==IntPtr.Zero)throw new Exception("Draft pointer missing");
            dialog.outlineButtons[1].Checked=true;
            dialog.LeaveSample();
            if(dialog.Look.Outline!=1||dialog.Look.OutlineColor!=0x6344b3)throw new Exception("Outline color retention");
            dialog.outlineButtons[4].Checked=true;
            dialog.marker.Checked=false;
            if(dialog.ShowMarker)throw new Exception("Marker toggle");
            dialog.marker.Checked=true;
            dialog.shapeButtons[3].Checked=true;
            dialog.pulse.Checked=false;
            if(dialog.Look.Pulse)throw new Exception("Disable pointer pulse");
            dialog.pulse.Checked=true;
            dialog.size.Value=20;
            if(dialog.Look!=DotLook.Create(3,4,20,0x6344b3,true)||dialog.Rgb!=0x0cbaad)throw new Exception("Pointer style editing");
            if(!dark)dialog.LoadStyle(OptionalDot.Default,default);
            using var bitmap=new Bitmap(dialog.Width,dialog.Height);
            dialog.DrawToBitmap(bitmap,new Rectangle(Point.Empty,dialog.Size));
            bitmap.Save(Path.Combine(folder,dark?"Dot-dark.png":"Dot-light.png"),ImageFormat.Png);
            dialog.LoadStyle(OptionalDot.Default,DotLook.Create(6,1,17));
            dialog.DrawToBitmap(bitmap,new Rectangle(Point.Empty,dialog.Size));
            bitmap.Save(Path.Combine(folder,dark?"Paw-dark.png":"Paw-light.png"),ImageFormat.Png);
            for(int i=0;i<DotLook.ShapeCount;i++){
                dialog.shapeButtons[i].Checked=true;
                if(dialog.Look.Shape!=i||dialog.shapeButtons.Count(b=>b.Checked)!=1)throw new Exception("Choose pointer shape");
            }
            dialog.AcceptButton!.PerformClick();
            if(dialog.DialogResult!=DialogResult.OK)throw new Exception("Accept pointer style");
        }
        Console.WriteLine("Checked pointer style, custom outline retention, preview and confirmation without applying a system cursor.");
        return 0;
    }
}
