using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using T=CatTheme;

// Studio owns this modal dialog. Only confirmed colors enter the session palette.
internal sealed class CatColors : Form
{
    static readonly List<int> recent=[];
    static readonly int[] starters=[0x25212c,0x855844,0xe79e63,0xffe7c5,0xe987a3,0x8873b6,0x4e9d96];
    static readonly string[] channels=["Hue","Saturation","Value"];
    static readonly int[] max=[359,100,100];
    readonly ToolTip hints=new(){InitialDelay=340,ReshowDelay=100};
    readonly Font heading=new("Segoe UI",16f,FontStyle.Bold),label=new("Segoe UI",10f,FontStyle.Bold),
        code=new("Consolas",12f),body=new("Segoe UI",10f);
    readonly StudioSurface wheel=new(),compare=new(){TabStop=false};
    readonly StudioSurface[] rails=[new(),new(),new()];
    readonly TextBox hex=new();
    readonly TextBox[] numbers=[new(),new(),new()];
    readonly StudioButton[] shades=new StudioButton[7];
    readonly StudioButton copy,apply;
    readonly Label note;
    readonly int initial;
    readonly Label[] channelLabels=new Label[3],unitLabels=new Label[3];
    readonly StudioButton hsvMode,rgbMode,tones,restore;
    static readonly string[] families=["Shades","Analogous","Complementary","Neutrals"];
    int family;
    static int lastFamily;
    bool components;
    Action<int>? preview;
    Bitmap? ring;
    int rgb,drag;
    double h,s,v; // Degrees, unit saturation, unit brightness. Avoid rounding while dragging.
    bool changing;
    int D(float value)=>(int)Math.Round(value*DeviceDpi/96f);
    static Color PaintOf(int value)=>Color.FromArgb(unchecked((int)0xff000000)|value);
    static string Code(int rgb)=>"#"+rgb.ToString("X6");
    string NameOf(int i)=>components?(i==0?"Red":i==1?"Green":"Blue"):channels[i];
    int Limit(int i)=>components?255:max[i];
    string FieldName(int i)=>NameOf(i)+(components?" from 0 to 255":i==0?" in degrees":" in percent");

    internal static int? Choose(IWin32Window owner,int rgb,string title,Action<int>? preview=null){
        using var picker=new CatColors(rgb,title);
        picker.preview=preview;
        if(owner is Form studio){
            var work=Screen.FromControl(studio).WorkingArea;
            var origin=studio.PointToScreen(new(studio.ClientSize.Width*3/5,title=="Dot color"?studio.ClientSize.Height*3/4:studio.ClientSize.Height/2));
            picker.StartPosition=FormStartPosition.Manual;
            picker.Location=new(Math.Clamp(origin.X,work.Left,Math.Max(work.Left,work.Right-picker.Width)),
                Math.Clamp(origin.Y-picker.Height/2,work.Top,Math.Max(work.Top,work.Bottom-picker.Height)));
        }
        if(picker.ShowDialog(owner)!=DialogResult.OK)return null;
        int chosen=picker.rgb;lastFamily=picker.family;
        recent.Remove(chosen);recent.Insert(0,chosen);
        if(recent.Count>7)recent.RemoveAt(7);
        return chosen;
    }

    CatColors(int previous,string title){
        initial=previous&0xffffff;
        Text=title=="Dot color"?"Cat Cursor":"Coat Studio";StartPosition=FormStartPosition.CenterParent;
        MaximizeBox=MinimizeBox=ShowInTaskbar=ShowIcon=false;
        FormBorderStyle=FormBorderStyle.FixedDialog;AutoScaleMode=AutoScaleMode.None;
        Font=body;BackColor=T.Paper;ForeColor=T.Ink;DoubleBuffered=true;
        KeyPreview=true;HandleCreated+=(_,_)=>T.Frame(this);
        SuspendLayout();
        var area=Screen.FromPoint(Cursor.Position).WorkingArea;
        ClientSize=new(Math.Min(D(648),area.Width-D(20)),Math.Min(D(486),area.Height-D(54)));
        AutoScroll=true;
        int tab=0;
        void At(Control c,int x,int y,int width,int height){
            c.Bounds=new(D(x),D(y),D(width),D(height));c.TabIndex=tab++;Controls.Add(c);
        }
        Label Caption(string text,int x,int y,int width,Font? face=null,int height=26){
            var l=new Label{Text=text,Font=face??body,UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft};
            At(l,x,y,width,height);return l;
        }
        StudioButton Button(string text,int x,int y,int w,int height){
            StudioButton b=new(){Text=text};At(b,x,y,w,height);return b;
        }
        void Field(TextBox field,int x,int y,int width,string name){
            field.AccessibleName=name;field.BorderStyle=BorderStyle.None;
            field.ForeColor=T.Ink;field.BackColor=T.Panel;
            field.TextAlign=HorizontalAlignment.Center;field.Font=code;
            var shell=new StudioSurface{TabStop=false};
            At(shell,x,y,width,36);
            field.Width=D(width-12);
            field.Location=new(D(6),(shell.Height-field.Height)/2);
            shell.Paint+=(_,e)=>{
                var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
                StudioArt.Box(g,new(D(1),D(1),shell.Width-D(2),shell.Height-D(2)),D(7),
                    T.Panel,field.Focused?T.Accent:T.Line,field.Focused?D(2):D(1));
            };
            shell.Controls.Add(field);
            shell.MouseDown+=(_,_)=>field.Focus();
            field.Enter+=(_,_)=>{field.SelectAll();shell.Invalidate();};
            field.Leave+=(_,_)=>shell.Invalidate();
        }
        StudioButton Chip(int x){
            var b=Button("",x,369,40,40);
            b.Click+=(_,_)=>{if(b.Swatch is Color c)SetRgb(c.ToArgb()&0xffffff);};
            return b;
        }
        var logo=new StudioSurface{TabStop=false};
        At(logo,24,19,28,28);
        logo.Paint+=(_,e)=>{
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            StudioArt.Icon(e.Graphics,StudioIcon.Paw,logo.Width/2f,logo.Height/2f,D(25),T.Coral);
        };
        Caption(title,62,12,150,heading,40);
        var photo=Button("Photo",211,14,104,36);photo.Symbol=StudioIcon.Pick;
        photo.AccessibleName="Sample a local photo";
        hints.SetToolTip(photo,"Sample a color from a reference photo   Ctrl+O");
        photo.Click+=(_,_)=>PickPhoto();
        hsvMode=Button("HSV",329,14,75,36);rgbMode=Button("RGB",407,14,75,36);
        hsvMode.AccessibleName="Hue, saturation and value controls";
        rgbMode.AccessibleName="Red, green and blue controls";
        hints.SetToolTip(hsvMode,hsvMode.AccessibleName);hints.SetToolTip(rgbMode,rgbMode.AccessibleName);
        hsvMode.Click+=(_,_)=>Mode(false);rgbMode.Click+=(_,_)=>Mode(true);
        restore=Button("Restore",507,13,119,38);restore.Quiet=true;restore.Symbol=StudioIcon.Undo;
        restore.Click+=(_,_)=>SetRgb(initial);
        hints.SetToolTip(restore,"Restore the original color");
        wheel.AccessibleName="Hue wheel and saturation square";
        wheel.AccessibleRole=AccessibleRole.Graphic;
        wheel.AccessibleDescription="Use the ring to pick a hue. Move left or right for saturation, up or down for brightness. Hold Control to change hue.";
        hints.SetToolTip(wheel,"Turn the outer ring to change hue. Drag inside the square to pick a shade.");
        wheel.Cursor=Cursors.Cross;
        At(wheel,20,55,290,290);
        wheel.Paint+=PaintWheel;
        wheel.MouseDown+=(_,e)=>{
            if(e.Button!=MouseButtons.Left)return;
            wheel.Focus();
            var (c,r,w,square)=WheelAreas();
            double dx=e.X-c,dy=e.Y-c,d=Math.Sqrt(dx*dx+dy*dy);
            drag=square.Contains(e.Location)?2:d<=r+D(5)&&d>=r-w-D(4)?1:0;
            if(drag!=0){wheel.Capture=true;WheelMove(e.Location);}
        };
        wheel.MouseMove+=(_,e)=>{if(wheel.Capture&&drag!=0)WheelMove(e.Location);};
        wheel.MouseUp+=(_,_)=>{wheel.Capture=false;drag=0;};
        wheel.MouseCaptureChanged+=(_,_)=>drag=0;
        wheel.PreviewKeyDown+=ArrowInput;
        wheel.KeyDown+=(_,e)=>{
            int sign=Arrow(e.KeyCode);if(sign==0)return;
            Adjust(e.Control?0:e.KeyCode is Keys.Left or Keys.Right?1:2,sign*(e.Shift?10:1));
            e.SuppressKeyPress=true;
        };
        compare.AccessibleName="Color comparison";
        compare.MouseMove+=(_,e)=>compare.Cursor=e.X<compare.Width/2?Cursors.Hand:Cursors.Default;
        compare.MouseDown+=(_,e)=>{if(e.Button==MouseButtons.Left&&e.X<compare.Width/2)SetRgb(initial);};
        hints.SetToolTip(compare,"Click the original color to restore it");
        compare.AccessibleRole=AccessibleRole.Graphic;
        At(compare,330,68,294,56);
        compare.Paint+=PaintCompare;
        Caption("Hex",332,142,50,label);
        Field(hex,396,137,136,"Hexadecimal color");
        hints.SetToolTip(hex,"Paste a hex color like #F82 or #FF8822   Ctrl+L");
        hex.CharacterCasing=CharacterCasing.Upper;hex.MaxLength=64;
        hex.TextChanged+=(_,_)=>{
            if(changing)return;
            if(TryCode(hex.Text,out int c))SetRgb(c,hex);
            else Invalid("Use three or six hex digits, like #E98550.");
        };
        copy=Button("Copy",541,137,85,36);
        copy.AccessibleName="Copy hex color";
        copy.Click+=(_,_)=>{
            try{Clipboard.SetText(Code(rgb));copy.Text="Copied";}
            catch(ExternalException){hex.Focus();hex.SelectAll();note!.Text="Press Ctrl+C to copy this color.";}
        };
        for(int i=0;i<3;i++){
            int index=i,y=189+i*51;
            string unit=i==0?"°":"%";
            channelLabels[i]=Caption(channels[i],332,y+4,81);
            var rail=rails[i];At(rail,410,y,132,36);
            rail.Cursor=Cursors.SizeWE;
            rail.AccessibleName=FieldName(i);rail.AccessibleRole=AccessibleRole.Slider;
            rail.Paint+=(_,e)=>PaintRail(e.Graphics,rail,index);
            rail.MouseWheel+=(_,e)=>Nudge(index,Math.Sign(e.Delta)*(ModifierKeys.HasFlag(Keys.Shift)?10:1));
            rail.PreviewKeyDown+=ArrowInput;rail.KeyDown+=(_,e)=>ChannelKey(index,e);
            void MoveTo(int x)=>SetUnit(index,Math.Clamp((x-D(9))/(double)(rail.Width-2*D(9)),0,1));
            rail.MouseDown+=(_,e)=>{
                if(e.Button!=MouseButtons.Left)return;
                rail.Focus();rail.Capture=true;MoveTo(e.X);
            };
            rail.MouseMove+=(_,e)=>{if(rail.Capture&&e.Button==MouseButtons.Left)MoveTo(e.X);};
            rail.MouseUp+=(_,_)=>rail.Capture=false;
            TextBox field=numbers[i];
            Field(field,549,y,53,FieldName(i));unitLabels[i]=Caption(unit,604,y+4,22);
            field.KeyDown+=(_,e)=>ChannelKey(index,e);
            hints.SetToolTip(field,"Use up and down to adjust. Hold Shift for steps of ten.");
            field.TextChanged+=(_,_)=>{
                if(changing)return;
                if(int.TryParse(field.Text.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out var n)&&n<=Limit(index))
                    SetUnit(index,n/(double)Limit(index),field);
                else Invalid($"Enter {NameOf(index).ToLowerInvariant()} from 0 to {Limit(index)}.");
            };
        }
        tones=Button("",18,338,140,31);tones.Font=label;tones.Quiet=true;
        tones.Click+=(_,_)=>ShowFamilies();
        hints.SetToolTip(tones,"Choose a color family");
        SetFamily(lastFamily);
        Caption(recent.Count==0?"Palette":recent.Count<7?"Recent and palette":"Recent colors",331,342,293,label);
        var last=(title=="Dot color"?recent.Prepend(OptionalDot.Default):recent).Concat(starters).Distinct().Take(7).ToArray();
        for(int i=0;i<7;i++)shades[i]=Chip(19+i*42);
        for(int i=0;i<7;i++){
            var b=Chip(328+i*43);b.Swatch=PaintOf(last[i]);b.AccessibleName="Choose "+Code(last[i]);
            hints.SetToolTip(b,Code(last[i]));
        }
        var rule=new Panel{BackColor=T.Line};At(rule,24,421,600,1);
        note=Caption("",23,434,342,body,40);
        var cancel=Button("Cancel",366,434,100,40);
        cancel.DialogResult=DialogResult.Cancel;CancelButton=cancel;
        apply=Button("Use color",476,434,150,40);apply.Primary=true;apply.Symbol=StudioIcon.Check;
        apply.DialogResult=DialogResult.OK;AcceptButton=apply;
        SetRgb(initial);Mode(false);
        ResumeLayout(true);
        ActiveControl=wheel;
    }


    void ShowFamilies(){
        var popup=new ContextMenuStrip{Font=body,ShowImageMargin=false,ShowCheckMargin=true};
        for(int i=0;i<families.Length;i++){
            int at=i;
            var choice=new ToolStripMenuItem(families[i]){Checked=i==family,Padding=new(4,5,10,5)};
            choice.Click+=(_,_)=>{SetFamily(at);RefreshDraft(rgb);};
            popup.Items.Add(choice);
        }
        T.Menu(popup);
        popup.Closed+=(_,_)=>{if(!IsDisposed&&IsHandleCreated)BeginInvoke(popup.Dispose);else popup.Dispose();};
        popup.Show(tones,new Point(0,tones.Height));
    }
    void SetFamily(int familyIndex){
        family=familyIndex;
        tones.Text=families[family]+"  ▾";tones.AccessibleName="Color family, "+families[family];
        tones.Width=Math.Max(D(84),TextRenderer.MeasureText(tones.Text,tones.Font).Width+D(15));
    }
    int Suggest(int i){
        double t=i/6d,baseSat=Math.Max(s,.4),baseValue=Math.Max(v,.55);
        return family switch{
            1=>Rgb((h+360+18*(i-3))%360,baseSat,baseValue),
            2=>Rgb((h+180)%360,baseSat*(1-.85*t*t),.26+.74*t),
            3=>Rgb(0,0,t),
            _=>Rgb(h,s*(1-t*t*.91),.22+.78*t)
        };
    }
    void PickPhoto(){
        int before=rgb;
        var value=PhotoSample.Pick(this,c=>SetRgb(c));
        SetRgb(value??before);
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys keys){
        switch(keys){
            case Keys.Control|Keys.O:PickPhoto();return true;
            case Keys.Control|Keys.L:hex.Focus();hex.SelectAll();return true;
            case Keys.Control|Keys.R:restore.PerformClick();return true;
            case Keys.Control|Keys.D1:Mode(false);return true;
            case Keys.Control|Keys.D2:Mode(true);return true;
        }
        if(!hex.Focused&&!numbers.Any(field=>field.Focused)){
            if(keys==(Keys.Control|Keys.C)){copy.PerformClick();return true;}
            if(keys==(Keys.Control|Keys.V)){
                try{
                    var text=Clipboard.GetText();
                    if(TryCode(text,out int value))SetRgb(value);
                    else note.Text="Copy a hex color like #E98550 first.";
                }catch(ExternalException){note.Text="Clipboard is busy. Try again.";}
                return true;
            }
        }
        return base.ProcessCmdKey(ref msg,keys);
    }
    static bool TryCode(string text,out int value){
        ReadOnlySpan<char> t=text.AsSpan().Trim();
        if(t.StartsWith("#"))t=t[1..];
        value=0;
        if(t.Length is not (3 or 6)||!int.TryParse(t,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out value))return false;
        if(t.Length==3)value=((value&0xf00)<<8|(value&0xf0)<<4|(value&15))*17;
        return true;
    }
    // Keep full precision internally so switching components never changes a color.
    static int Rgb(double hue,double sat,double val){
        int Channel(double step){
            double n=(step+hue/60)%6;
            return (int)Math.Round(val*(1-sat*Math.Clamp(Math.Min(n,4-n),0,1))*255);
        }
        return (Channel(5)<<16)|(Channel(3)<<8)|Channel(1);
    }
    void SetRgb(int color,TextBox? source=null){
        int r=(color>>16)&255,g=(color>>8)&255,b=color&255;
        int top=Math.Max(r,Math.Max(g,b)),low=Math.Min(r,Math.Min(g,b)),span=top-low;
        if(span>0){
            double sector=(top==r?(g-b)/(double)span:top==g?2+(b-r)/(double)span:4+(r-g)/(double)span);
            h=(sector*60+360)%360;
        }
        s=top==0?0:span/(double)top;v=top/255d;
        RefreshDraft(color,source);
    }
    void Mode(bool useRgb){
        components=useRgb;
        hsvMode.Chosen=!components;rgbMode.Chosen=components;
        hsvMode.Invalidate();rgbMode.Invalidate();
        for(int i=0;i<3;i++){
            channelLabels[i].Text=NameOf(i);
            unitLabels[i].Text=components?"":i==0?"°":"%";
            rails[i].AccessibleName=numbers[i].AccessibleName=FieldName(i);
        }
        RefreshDraft(rgb);
    }
    double Unit(int i)=>components?((rgb>>(16-i*8))&255)/255d:i==0?Math.Min(h/359,1):i==1?s:v;
    void SetUnit(int index,double n,TextBox? source=null){
        if(components){
            int shift=16-index*8;
            SetRgb((rgb&~(255<<shift))|((int)Math.Round(n*255)<<shift),source);
        }else{
            if(index==0)h=n*359;
            else if(index==1)s=n;
            else v=n;
            RefreshDraft(Rgb(h,s,v),source);
        }
    }
    void Invalid(string message){
        copy.Enabled=apply.Enabled=false;note.Text=message;
        note.ForeColor=T.Contrast?T.Ink:T.Dark?Color.LightSalmon:Color.Firebrick;
    }
    void RefreshDraft(int value,TextBox? source=null){
        bool changed=value!=rgb;
        rgb=value;changing=true;
        try{
            apply.Enabled=copy.Enabled=true;copy.Text="Copy";
            if(source!=hex)hex.Text=Code(rgb);
            for(int i=0;i<3;i++){
                int n=(int)Math.Round(Unit(i)*Limit(i));
                if(source!=numbers[i])numbers[i].Text=n.ToString();
                rails[i].AccessibleDescription=n+" of "+Limit(i);
                rails[i].Invalidate();
            }
            wheel.Invalidate();compare.Invalidate();
            compare.AccessibleDescription="Original "+Code(initial)+", new "+Code(rgb);
            for(int i=0;i<shades.Length;i++){
                int tone=Suggest(i);
                var chip=shades[i];
                if(chip.Swatch?.ToArgb()==PaintOf(tone).ToArgb())continue;
                chip.Swatch=PaintOf(tone);chip.AccessibleName="Choose shade "+Code(tone);chip.Invalidate();
                hints.SetToolTip(chip,Code(tone));
            }
            note.ForeColor=T.Muted;note.Text="Shift + arrow keys for larger steps";
        }finally{changing=false;}
        if(changed)preview?.Invoke(value);
    }
    static void ArrowInput(object? sender,PreviewKeyDownEventArgs e){
        if(Arrow(e.KeyCode)!=0||e.KeyCode is Keys.Home or Keys.End)e.IsInputKey=true;
    }
    static int Arrow(Keys k)=>k switch{Keys.Left or Keys.Down=>-1,Keys.Up or Keys.Right=>1,_=>0};
    void Nudge(int i,int step){
        int cap=Limit(i),n=(int)Math.Round(Unit(i)*cap)+step;
        SetUnit(i,Math.Clamp(n,0,cap)/(double)cap);
    }
    void ChannelKey(int i,KeyEventArgs e){
        int sign=Arrow(e.KeyCode);
        if(e.KeyCode is Keys.Left or Keys.Right&&numbers[i].Focused)return;
        if(sign!=0){
            Nudge(i,sign*(e.Shift?10:1));
        }else if(!numbers[i].Focused&&e.KeyCode is Keys.Home or Keys.End)
            SetUnit(i,e.KeyCode==Keys.Home?0:1);
        else return;
        e.SuppressKeyPress=true;
    }
    void Adjust(int index,int steps){
        if(index==0)h=(h+360+steps)%360;
        if(index==1)s=Math.Clamp(s+steps*.01,0,1);
        if(index==2)v=Math.Clamp(v+steps*.01,0,1);
        RefreshDraft(Rgb(h,s,v));
    }

    (float center,float radius,float width,RectangleF square) WheelAreas(){
        float center=wheel.Width/2f,radius=center-D(8),width=D(25);
        float side=(float)Math.Floor((radius-width-D(6))*Math.Sqrt(2));
        float start=center-side/2f;
        return(center,radius,width,new RectangleF(start,start,side,side));
    }
    void WheelMove(Point location){
        var (center,_,_,square)=WheelAreas();
        if(drag==1){
            double x=location.X-center,y=location.Y-center;
            if(x*x+y*y<1)return;
            h=(Math.Atan2(x,-y)*180/Math.PI+360)%360;
        }else{
            s=Math.Clamp((location.X-square.X)/square.Width,0,1);
            v=Math.Clamp(1-(location.Y-square.Y)/square.Height,0,1);
        }
        RefreshDraft(Rgb(h,s,v));
    }
    // Render the antialiased hue ring once per DPI. All drags reuse its pixels.
    unsafe Bitmap BuildRing(){
        var (center,radius,width,_)=WheelAreas();
        var bmp=new Bitmap(wheel.Width,wheel.Height,PixelFormat.Format32bppArgb);
        var bits=bmp.LockBits(wheel.ClientRectangle,ImageLockMode.WriteOnly,bmp.PixelFormat);
        try{
            for(int y=0;y<bmp.Height;y++){
                int* row=(int*)((byte*)bits.Scan0+y*bits.Stride);
                double dy=y+.5-center;
                for(int x=0;x<bmp.Width;x++){
                    double dx=x+.5-center,d=Math.Sqrt(dx*dx+dy*dy);
                    double coverage=Math.Clamp(.5+Math.Min(radius-d,d-radius+width),0,1);
                    if(coverage<=0){row[x]=0;continue;}
                    var angle=(Math.Atan2(dx,-dy)*180/Math.PI+360)%360;
                    row[x]=((int)(coverage*255)<<24)|Rgb(angle,1,1);
                }
            }
        }finally{bmp.UnlockBits(bits);}
        return bmp;
    }
    void Thumb(Graphics g,float x,float y,float r,int color){
        using var paint=new SolidBrush(PaintOf(color));
        using var dark=new Pen(Color.FromArgb(180,12,12,16),D(4));
        using var light=new Pen(Color.White,D(2));
        var box=new RectangleF(x-r,y-r,2*r,2*r);
        g.FillEllipse(paint,box);g.DrawEllipse(dark,box);g.DrawEllipse(light,box);
    }
    void PaintWheel(object? sender,PaintEventArgs e){
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        if(ring?.Size!=wheel.Size){ring?.Dispose();ring=BuildRing();}
        g.DrawImageUnscaled(ring,Point.Empty);
        var (center,radius,width,square)=WheelAreas();
        var hue=Rgb(h,1,1);
        double theta=h*Math.PI/180;
        Thumb(g,center+(float)Math.Sin(theta)*(radius-width/2),center-(float)Math.Cos(theta)*(radius-width/2),D(9),hue);
        using var saturation=new LinearGradientBrush(square,Color.White,PaintOf(hue),LinearGradientMode.Horizontal);
        using var value=new LinearGradientBrush(square,Color.FromArgb(0,0,0,0),Color.Black,LinearGradientMode.Vertical);
        g.FillRectangle(saturation,square);g.FillRectangle(value,square);
        Thumb(g,square.X+square.Width*(float)s,square.Y+square.Height*(float)(1-v),D(7),rgb);
    }
    void PaintRail(Graphics g,Control control,int index){
        g.SmoothingMode=SmoothingMode.AntiAlias;
        var box=new RectangleF(D(9),control.Height/2f-D(5),control.Width-2*D(9),D(10));
        int cap=Limit(index),shift=16-index*8;
        int At(double n)=>components?(rgb&~(255<<shift))|((int)(n*cap)<<shift):
            index==0?Rgb(360*n,1,1):index==1?Rgb(h,n,v):Rgb(h,s,n);
        using var ramp=new LinearGradientBrush(box,PaintOf(At(0)),PaintOf(At(1)),LinearGradientMode.Horizontal);
        if(!components&&index==0){
            ramp.InterpolationColors=new ColorBlend(7){
                Colors=[Color.Red,Color.Yellow,Color.Lime,Color.Cyan,Color.Blue,Color.Magenta,Color.Red],
                Positions=[0,1f/6,2f/6,3f/6,4f/6,5f/6,1]
            };
        }
        using var path=new GraphicsPath();
        path.AddArc(box.X,box.Y,box.Height,box.Height,90,180);
        path.AddArc(box.Right-box.Height,box.Y,box.Height,box.Height,-90,180);
        path.CloseFigure();
        g.FillPath(ramp,path);
        using var edge=new Pen(Color.FromArgb(64,T.Ink),D(1));
        g.DrawPath(edge,path);
        double t=Unit(index);
        Thumb(g,box.X+(float)t*box.Width,control.Height/2f,D(7),At(t));
    }
    void PaintCompare(object? sender,PaintEventArgs e){
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        var rect=new Rectangle(1,1,compare.Width-2,compare.Height-2);
        for(int i=0;i<2;i++){
            var box=new Rectangle(rect.X+rect.Width*i/2,rect.Y,rect.Width/2+rect.Width%2,rect.Height);
            var color=PaintOf(i==0?initial:rgb);
            var state=g.Save();g.SetClip(box);
            StudioArt.Box(g,rect,D(9),color,Color.FromArgb(55,T.Ink),D(1));
            g.Restore(state);
            static double Linear(double n)=>n<=.04045?n/12.92:Math.Pow((n+.055)/1.055,2.4);
            double l=.2126*Linear(color.R/255d)+.7152*Linear(color.G/255d)+.0722*Linear(color.B/255d);
            TextRenderer.DrawText(g,i==0?"Original":"New",label,box,l>.179?Color.Black:Color.White,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
        }
    }
    protected override void Dispose(bool disposing){
        if(disposing){
            ring?.Dispose();hints.Dispose();heading.Dispose();body.Dispose();code.Dispose();label.Dispose();
        }
        base.Dispose(disposing);
    }


    internal static void Check(string folder){
        static void CheckValue(bool ok,string stage){if(!ok)throw new InvalidOperationException(stage);}
        Directory.CreateDirectory(folder);
        PhotoSample.Check(folder);
        bool previous=T.Dark;
        try{
            foreach(bool dark in new[]{false,true}){
                T.Preview(dark);
                using var dlg=new CatColors(0xd46b3b,dark?"Dot color":"Brush color");
                _=dlg.Handle;dlg.PerformLayout();
                void Keyed(string code,int value){
                    dlg.hex.Text=code;
                    CheckValue(dlg.apply.Enabled&&dlg.rgb==value,"Hex "+code);
                }
                int callback=-1;dlg.preview=x=>callback=x;
                Keyed("#abc",0xaabbcc);Keyed(" #076ACE ",0x076ace);
                CheckValue(callback==0x076ace,"Live draft");
                dlg.hex.Text="7X";CheckValue(!dlg.apply.Enabled,"Invalid hex");
                dlg.numbers[0].Text="999";CheckValue(!dlg.apply.Enabled,"Invalid hue");
                Keyed("#FF0000",0xff0000);
                dlg.numbers[0].Text="120";CheckValue(dlg.rgb==0x00ff00,"Green");
                dlg.numbers[1].Text="0";CheckValue(dlg.rgb==0xffffff,"Desaturate");
                dlg.numbers[1].Text="100";CheckValue(dlg.rgb==0x00ff00,"Hue memory");
                dlg.drag=1;dlg.WheelMove(new Point(dlg.wheel.Width/2,10));
                CheckValue(dlg.rgb==0xff0000,"Ring selection");
                dlg.drag=2;dlg.WheelMove(new Point(-1,-1));
                CheckValue(dlg.rgb==0xffffff,"Square clamp");
                dlg.Mode(true);dlg.numbers[0].Text="0";CheckValue(dlg.rgb==0x00ffff,"Red channel");
                dlg.ChannelKey(0,new KeyEventArgs(Keys.Shift|Keys.Up));CheckValue(dlg.rgb==0x0affff,"Channel nudging");
                var random=new Random(813);
                for(int i=0;i<128;i++){
                    int candidate=random.Next(0x1000000);
                    dlg.SetRgb(candidate);
                    CheckValue(Rgb(dlg.h,dlg.s,dlg.v)==candidate,"Lossless RGB to HSV");
                }
                dlg.SetRgb(0x749ec7);
                Message message=default;
                dlg.ProcessCmdKey(ref message,Keys.Control|(dark?Keys.D2:Keys.D1));
                CheckValue(dlg.components==dark,"Shortcut mode");
                dlg.SetFamily(3);CheckValue(dlg.Suggest(0)==0&&dlg.Suggest(6)==0xffffff,"Neutral endpoints");
                dlg.SetFamily(dark?2:0);dlg.RefreshDraft(dlg.rgb);
                CheckValue(dlg.rgb==0x749ec7,"Mode switch");
                using var bmp=new Bitmap(dlg.ClientSize.Width,dlg.ClientSize.Height);
                using var g=Graphics.FromImage(bmp);g.Clear(dlg.BackColor);
                void Draw(Control root,Point origin){
                    foreach(Control c in root.Controls){
                        _=c.Handle;
                        using var img=new Bitmap(c.Width,c.Height);
                        c.DrawToBitmap(img,c.ClientRectangle);
                        var point=new Point(origin.X+c.Left,origin.Y+c.Top);
                        g.DrawImageUnscaled(img,point);
                        if(c.HasChildren)Draw(c,point);
                    }
                }
                Draw(dlg,Point.Empty);
                bmp.Save(Path.Combine(folder,dark?"ColorDark.png":"ColorLight.png"),ImageFormat.Png);
            }
        }finally{T.Preview(previous);}
        Console.WriteLine("Passed HSV, RGB, live draft, hex, hue memory, wheel, square, 256 round-trips, color families and keyboard checks.");
    }
}
