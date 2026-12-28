using System.Drawing.Drawing2D;
using T=CatTheme;

internal readonly record struct CursorSizes(int Normal,int Menu){
    internal const int Min=15,Max=115,Read=22,Set=23,Preview=25,MenuPreview=26;
    internal static readonly CursorSizes Default=new(100,58);
    internal bool Large=>Normal>100||Menu>100;
    internal int Packed=>Normal|(Menu<<8);
    internal static int Limit(int value)=>Math.Clamp(value,Min,Max);
    internal static bool TryDecode(int code,out CursorSizes s){
        s=new(code&255,code>>8);
        return s.Normal==Limit(s.Normal)&&s.Menu==Limit(s.Menu);
    }
}

// One logical step per percentage point. Capture survives dragging past either end.
internal sealed class SizeRail:Control {
    readonly Action<int> change;
    readonly Action finish;
    readonly int low,high;
    readonly string suffix;
    int Limit(int v)=>Math.Clamp(v,low,high);
    bool hover;
    int value;
    int U(double x)=>Desk.U(this,x);
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int Value{
        get=>value;
        set{int v=Limit(value);if(this.value==v)return;
            this.value=v;Invalidate();if(IsHandleCreated)AccessibilityNotifyClients(AccessibleEvents.ValueChange,-1);}
    }
    sealed class AccessibleSlider(SizeRail bar):ControlAccessibleObject(bar){
        public override string? Value{get=>bar.Value+bar.suffix;set{if(int.TryParse(value?.Replace(bar.suffix.Length>0?bar.suffix:"%",string.Empty),out int n))bar.change(bar.Limit(n));}}
    }
    protected override AccessibleObject CreateAccessibilityInstance()=>new AccessibleSlider(this);
    internal SizeRail(string title,Action<int> change,Action finish,int low=CursorSizes.Min,int high=CursorSizes.Max,string suffix="%"){
        this.low=low;this.high=high;this.suffix=suffix;value=low;
        this.change=change;this.finish=finish;
        AccessibleRole=AccessibleRole.Slider;AccessibleName=title;
        AccessibleDescription="Arrow keys adjust one step. Page Up and Page Down adjust five. Home and End set the limits.";
        Cursor=Cursors.Hand;TabStop=true;ResizeRedraw=true;DoubleBuffered=true;
    }
    protected override bool IsInputKey(Keys key)=>key is Keys.Home or Keys.End or Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.PageDown or Keys.PageUp||base.IsInputKey(key);
    protected override void OnKeyDown(KeyEventArgs e){
        int? next=e.KeyCode switch{Keys.Left or Keys.Down=>Value-1,Keys.Right or Keys.Up=>Value+1,
            Keys.PageDown=>Value-5,Keys.PageUp=>Value+5,Keys.Home=>low,Keys.End=>high,_=>(int?)null};
        if(next is int n){change(Limit(n));e.SuppressKeyPress=true;}else base.OnKeyDown(e);
    }
    int Span=>Math.Max(1,Width-2*U(17));
    internal int At(int x)=>Limit(low+(int)Math.Round((x-U(17))*(double)(high-low)/Span));
    protected override void OnMouseDown(MouseEventArgs e){
        base.OnMouseDown(e);if(e.Button!=MouseButtons.Left)return;
        Focus();Capture=true;change(At(e.X));Invalidate();
    }
    protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(Capture&&e.Button==MouseButtons.Left)change(At(e.X));}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);if(e.Button==MouseButtons.Left)Capture=false;}
    protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);if(!Capture)finish();Invalidate();}
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
    protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
    protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        int l=U(17),y=Height/2,x=l+(int)Math.Round(Span*(Value-low)/(double)(high-low));
        Desk.Box(g,new(l,y-U(4),Span,U(8)),T.Line,U(4));
        Desk.Box(g,new(l,y-U(4),x-l,U(8)),T.Accent,U(4));
        void Circle(int a,int b,int r,Color color){using var ink=new SolidBrush(color);g.FillEllipse(ink,a-r,b-r,2*r,2*r);}
        for(int p=Span>U(225)?10:25;p<100;p+=Span>U(225)?10:25){
            int tick=l+(int)Math.Round(Span*p*.01);
            Circle(tick,y,U(1.3),tick<x?T.AccentInk:T.Muted);
        }
        int radius=U(Capture?13:hover?12:11);
        if(Focused){using var pen=new Pen(T.Accent,U(1.5));g.DrawEllipse(pen,x-U(15),y-U(15),U(30),U(30));}
        Circle(x,y+U(2),radius+1,Color.FromArgb(38,T.Ink));
        Circle(x,y,radius,T.Accent);Circle(x,y,radius-U(3),T.AccentInk);
        Circle(x,y,U(3),T.Accent);
    }
}

internal sealed class SizePage:CanvasPanel {
    readonly SizeRail[] bars=new SizeRail[2];
    readonly TextBox[] fields=new TextBox[2];
    readonly DeskButton[] less=new DeskButton[2],more=new DeskButton[2];
    readonly DeskButton reset;
    readonly System.Windows.Forms.Timer commit=new(){Interval=280};
    readonly Func<int,int,int> write;
    readonly string[] names=["Everyday","In menus"];
    CursorSizes current=CursorSizes.Default;
    Bitmap? art;
    bool updating,dirty,failed;
    int U(double x)=>Desk.U(this,x);
    internal SizePage(Func<int,int,int> write){
        this.write=write;AutoScroll=true;
        for(int i=0;i<2;i++){
            int k=i;
            var bar=bars[i]=new(names[i]+" size",v=>Change(k,v),Flush){TabIndex=i*4};
            var input=fields[i]=new(){BorderStyle=BorderStyle.None,TextAlign=HorizontalAlignment.Right,MaxLength=3,
                AccessibleName=names[i]+" size in percent",TabIndex=i*4+2};
            input.Font=Desk.Typeface(this,17,true);
            input.Enter+=(_,_)=>{input.SelectAll();Invalidate();};
            input.KeyPress+=(_,e)=>{if(!char.IsControl(e.KeyChar)&&!char.IsAsciiDigit(e.KeyChar))e.Handled=true;};
            input.TextChanged+=(_,_)=>{
                if(!updating&&int.TryParse(input.Text,out int v)&&CursorSizes.Limit(v)==v)Change(k,v,true);
            };
            void Accept(){
                if(int.TryParse(input.Text,out var n))Change(k,CursorSizes.Limit(n));
                SetText(input,bar.Value);Flush();Invalidate();
            }
            input.Leave+=(_,_)=>Accept();
            input.KeyDown+=(_,e)=>{
                if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Accept();input.SelectAll();}
                if(e.KeyCode is Keys.Up or Keys.Down){e.SuppressKeyPress=true;Change(k,CursorSizes.Limit(bar.Value+(e.KeyCode==Keys.Up?1:-1)));input.SelectAll();}
            };
            DeskButton Step(int n)=>new(n<0?"−":"+",()=>Change(k,CursorSizes.Limit(bar.Value+n))){
                AccessibleName=(n<0?"Reduce ":"Increase ")+names[k]+" size",TabIndex=k*4+(n<0?1:3)};
            Controls.AddRange([bar,input,less[i]=Step(-1),more[i]=Step(1)]);
        }
        reset=new DeskButton("Restore defaults",()=>{Set(CursorSizes.Default);dirty=true;Flush();}){TabIndex=8};
        Controls.Add(reset);commit.Tick+=(_,_)=>Flush();Resize+=(_,_)=>LayoutSizes();
        Palette();Set(current);
    }
    internal void Palette(){
        BackColor=T.Paper;
        foreach(var f in fields){f.BackColor=T.Panel;f.ForeColor=T.Ink;}
        foreach(var b in bars)b.BackColor=T.Paper;
        Invalidate(true);
    }
    internal void ShowSizes(int code,Coat coat){
        if(!dirty&&CursorSizes.TryDecode(code,out var sizes))Set(sizes);
        var next=Desk.Cat(coat);art?.Dispose();art=next;Invalidate();
    }
    void SetText(TextBox input,int v){
        updating=true;input.Text=v.ToString();updating=false;
    }
    void Change(int k,int value,bool typing=false){
        if(value==bars[k].Value)return;
        Set(k==0?current with{Normal=value}:current with{Menu=value},typing?k:-1);
        dirty=true;
        failed=write(k==0?CursorSizes.Preview:CursorSizes.MenuPreview,current.Packed)!=current.Packed;
        commit.Stop();if(!bars[k].Capture)commit.Start();
    }
    void Set(CursorSizes sizes,int typing=-1){
        current=sizes;
        for(int i=0;i<2;i++){
            int v=i==0?sizes.Normal:sizes.Menu;
            bars[i].Value=v;
            if(typing!=i)SetText(fields[i],v);
            less[i].Enabled=v>CursorSizes.Min;more[i].Enabled=v<CursorSizes.Max;
        }
        Invalidate();
    }
    internal void CheckControls(){
        Change(0,15);
        if(!dirty||failed||bars[0].At(-100)!=15||bars[0].At(bars[0].Width+100)!=115)throw new Exception("Live slider");
        fields[1].Text="115";
        if(!dirty||failed||current!=new CursorSizes(15,115))throw new Exception("Independent controls");
        Flush();reset.PerformClick();
        if(failed||current!=CursorSizes.Default)throw new Exception("Restore failed");
    }
    internal void Flush(){
        commit.Stop();
        if(!dirty)return;
        dirty=false;failed=write(CursorSizes.Set,current.Packed)!=current.Packed;Invalidate();
    }
    void LayoutSizes(){
        AutoScrollMinSize=new(0,U(602));int y=AutoScrollPosition.Y,w=ClientSize.Width;
        for(int i=0;i<2;i++){
            int top=y+U(310+124*i);
            bars[i].SetBounds(U(17),top+U(29),w-U(251),U(42));
            less[i].SetBounds(w-U(209),top+U(28),U(44),U(44));
            more[i].SetBounds(w-U(73),top+U(28),U(44),U(44));
            var f=fields[i];
            f.SetBounds(w-U(156),top+U(50)-f.PreferredHeight/2,U(42),f.PreferredHeight);
        }
        reset.SetBounds(w-U(189),y+U(22),U(158),U(43));
    }
    void Scene(Graphics g,Rectangle r,int i,int pc){
        int x=r.Left,y=r.Top,w=r.Width,h=r.Height,cx=x+w/2;
        Color C(int day,int night)=>Color.FromArgb(unchecked((int)0xff000000)|(T.Dark?night:day));
        Color sky=i==0?C(0xffe4bc,0x423956):C(0xd2e8e3,0x24463f);
        if(T.Contrast)sky=T.Panel;
        Desk.Box(g,r,sky,U(15),T.Contrast?T.Line:null);
        var state=g.Save();g.SetClip(new Rectangle(r.Left+1,r.Top+1,w-2,h-U(39)));
        if(!T.Contrast&&i==0){
            using var sun=new SolidBrush(C(0xffba68,0xffdcac));
            g.FillEllipse(sun,x+w-U(79),y+U(20),U(40),U(40));
            if(T.Dark){using var night=new SolidBrush(sky);g.FillEllipse(night,x+w-U(86),y+U(13),U(37),U(37));}
            using var path=new GraphicsPath();
            path.AddBezier(x,y+U(112),cx-U(29),y+U(146),cx+U(56),y+U(66),x+w,y+U(81));
            path.AddLine(x+w,y+h-U(16),x,y+h-U(16));path.CloseFigure();
            using var hill=new SolidBrush(C(0xf0b48c,0x67567f));g.FillPath(hill,path);
            using var field=new SolidBrush(C(0x90c4a4,0x357661));
            g.FillEllipse(field,x-w/3,y+U(119),w*2,U(135));
        }else if(i==1){
            int mx=cx-U(92),my=y+U(21);
            Desk.Box(g,new(mx+U(2),my+U(4),U(166),U(108)),Color.FromArgb(26,T.Ink),U(10));
            Desk.Box(g,new(mx,my,U(166),U(108)),T.Panel,U(10),T.Line);
            Desk.Box(g,new(mx+U(6),my+U(39),U(154),U(30)),T.Soft,U(6));
            for(int k=0;k<3;k++){
                int line=my+U(19+31*k);
                Desk.Glyph(g,new[]{"\ue8c8","\ue8c6","\ue74d"}[k],new(mx+U(16),line-U(10),U(16),U(26)),k==1?T.Accent:T.Muted);
                Desk.Box(g,new(mx+U(42),line,U(59-10*k),U(6)),k==1?T.Accent:T.Line,U(3));
            }
            cx+=U(32);
        }
        int edge=U(180*pc/100.0),cy=y+U(78);
        g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.Half;
        if(art!=null)g.DrawImage(art,cx-edge/2,cy-edge/2,edge,edge);
        g.Restore(state);
        var band=new Rectangle(x,y+h-U(44),w,U(44));
        Desk.Box(g,band,T.Panel,U(13));
        using(var panel=new SolidBrush(T.Panel))g.FillRectangle(panel,x,band.Y,w,U(20));
        using var f=Desk.Typeface(this,15,true);
        Desk.Text(g,names[i],f,new(x+U(17),band.Top,w-U(110),band.Height),T.Ink);
        Desk.Text(g,pc+"%",f,new(r.Right-U(89),band.Top,U(72),band.Height),T.Accent,TextFormatFlags.Right);
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);var g=e.Graphics;int w=ClientSize.Width,y=AutoScrollPosition.Y,l=U(31);
        using var title=Desk.Typeface(this,30,true);using var f=Desk.Typeface(this,15);
        using var b=Desk.Typeface(this,17,true);using var small=Desk.Typeface(this,13);
        Desk.Text(g,"Cat size",title,new(l,y+U(23),w-U(240),U(45)),T.Ink);
        Desk.Text(g,"Drag to preview each size on your pointer. The dot stays put.",f,new(l,y+U(70),w-2*l,U(26)),T.Muted);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        int card=(w-2*l-U(16))/2;
        for(int i=0;i<2;i++){
            Scene(g,new(l+i*(card+U(16)),y+U(110),card,U(188)),i,bars[i].Value);
            int top=y+U(310+124*i);
            Desk.Text(g,i==0?"Everyday size":"Menu size",b,new(l,top,w-2*l,U(27)),T.Ink);
            Desk.Box(g,new(w-U(160),top+U(30),U(82),U(39)),T.Panel,U(8),fields[i].Focused?T.Accent:T.Line,fields[i].Focused?U(2):1);
            Desk.Text(g,"%",f,new(w-U(110),top+U(30),U(26),U(39)),T.Muted);
            int end=w-U(250);
            Desk.Text(g,"15%",small,new(l,top+U(72),U(50),U(20)),T.Muted);
            Desk.Text(g,"115%",small,new(end-U(50),top+U(72),U(50),U(20)),T.Muted,TextFormatFlags.Right);
        }
        using var pen=new Pen(T.Line);g.DrawLine(pen,l,y+U(418),w-l,y+U(418));
        Desk.Text(g,failed?"Couldn’t reach the cursor. Reopen settings and try again.":"Use the arrow keys for 1% steps. Match both sizes to keep the cat steady.",
            f,new(l,y+U(552),w-2*l,U(30)),failed?T.Ink:T.Muted);
    }
    protected override void Dispose(bool disposing){
        if(disposing){commit.Dispose();art?.Dispose();}base.Dispose(disposing);
    }
}
