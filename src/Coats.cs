using System.Drawing.Drawing2D;
using System.Numerics;

// Appearance.json stores names, but My cat.json stores the numeric template ID.
internal enum Coat { Black, OrangeTabby, SilverTabby, Snowdrop, Mocha, Midnight, Sakura, Matcha, Lavender, BrownTabby=16, Tuxedo=9, Calico, SealPoint, Cow, Marmalade, Tortie, Custom, Tora=17 }

// A native palette can be painted without converting the underlying cat
// into the patch templates. The source follows the animation bank.
internal readonly record struct CoatSource(Coat Id, Pattern? Draft=null, bool TrackFur=false)
{
    public static implicit operator CoatSource(Coat id)=>new(id);
}
internal static class Coats
{
    static readonly Coat[] Ordered=Enum.GetValues<Coat>().OrderBy(c=>c==Coat.Custom?2:Patterned(c)?1:0).ToArray();
    internal static readonly Coat[] All=Ordered[..^1];
    internal static bool Patterned(Coat id)=>id is >=Coat.Tuxedo and <=Coat.Custom or Coat.Tora;
    internal static bool Tabby(Coat id)=>id is not (Coat.Black or Coat.Midnight);
    internal static Coat Resolve(string? key,bool orange)
    {
        if(key==nameof(Coat.Custom)&&File.Exists(Pattern.Location))return Coat.Custom;
        foreach(var id in All)
            if(string.Equals(key,id.ToString(),StringComparison.OrdinalIgnoreCase))return id;
        return orange?Coat.OrangeTabby:Coat.Black;
    }

    internal readonly record struct Paint(string Name,int Fur,int Stripe,int Seam,int Edge,int Eye,int Pupil);
    internal static Paint For(Coat id)=>id switch {
        Coat.Black       =>new("Black",        0x050505,0x050505,0x414141,0xf6f6f3,0xeab73c,0x050505),
        Coat.OrangeTabby =>new("Orange tabby", 0xee8e35,0xc55f14,0xb4520f,0xf6f6f3,0xfff3d6,0x1d0d04),
        Coat.SilverTabby =>new("Silver tabby", 0x98a6b9,0x49566e,0x49566e,0xf7fbff,0xafffe1,0x101b2a),
        Coat.Snowdrop    =>new("Snowdrop",     0xfffcf4,0xd6e3f3,0xafbeda,0x53617f,0x3995df,0x15233e),
        Coat.Mocha       =>new("Mocha",        0x693e34,0xe3aa75,0xc59062,0xffead2,0xffdb77,0x1c1012),
        Coat.Midnight    =>new("Midnight",     0x202052,0x202052,0x5559a5,0xd8e5ff,0x5bf8ff,0x202052),
        Coat.Sakura      =>new("Sakura",       0xffb2ba,0xd9597a,0xb34768,0x843956,0xfff4cc,0x501832),
        Coat.Matcha      =>new("Matcha",       0x98d6ae,0x368370,0x276457,0x225c52,0xfff5b6,0x12302e),
        Coat.Lavender    =>new("Lavender",     0xa585e6,0x6644a5,0x54328e,0xfff5ff,0xffea86,0x241439),
        Coat.BrownTabby  =>new("Brown tabby",  0xb68c6b,0x493126,0x39251e,0xfff5e6,0xd4f58e,0x1b1711),
        >=Coat.Tuxedo and <=Coat.Custom or Coat.Tora=>PatternPaint(id),
        _=>throw new ArgumentOutOfRangeException(nameof(id))
    };
    static Paint PatternPaint(Coat id){
        var p=id==Coat.Custom?Pattern.Load():Pattern.Default(id);
        var colors=p.Ink;
        var name=id switch{Coat.SealPoint=>"Seal point",Coat.Cow=>"Cow cat",Coat.Marmalade=>"Ginger & white",
            Coat.Tortie=>"Tortoiseshell",Coat.Custom=>"My cat",_=>id.ToString()};
        return new(name,colors[0],colors[1],colors[2],colors[4],colors[3],p.BuiltIn?(Tabby(p.Base)?For(p.Base).Pupil:colors[0]):0x18131c);
    }

    // Anti-aliased pixels in CAT2 and the patch files are blends of adjacent
    // materials. Transfer that coverage along the same pair of colors. This
    // runs once when opening a table, never during expansion or presentation.
    readonly struct Blend(int a,int b,int c,int d)
    {
        readonly Vector3 start=Rgb(a),delta=Rgb(b)-Rgb(a);
        readonly Vector3 axis=(Rgb(b)-Rgb(a))/(Rgb(b)-Rgb(a)).LengthSquared();
        readonly Vector3 target=Rgb(c),change=Rgb(d)-Rgb(c);
        public void Match(Vector3 pixel,ref float best,ref Vector3 result)
        {
            var offset=pixel-start;
            float t=Math.Clamp(Vector3.Dot(offset,axis),0,1);
            float error=(offset-delta*t).LengthSquared();
            if(error<best){best=error;result=target+change*t;}
        }
    }

    static Vector3 Rgb(int rgb)=>new((rgb>>16)&255,(rgb>>8)&255,rgb&255);
    static uint Byte(float value,uint alpha)=>(uint)Math.Clamp((int)(value+.5f),0,(int)alpha);
    internal static void Recolor(Span<uint> palette,CoatSource source)
    {
        if(source.TrackFur){
            // Classify the original palette, before two different materials
            // can collapse to a single user-selected RGB value.
            var raw=palette.ToArray();
            Recolor(palette,source with{TrackFur=false});
            FurSurface.TagNative(raw,palette,Tabby(source.Id));
            return;
        }
        var id=source.Id;
        var custom=source.Draft;
        if((id is Coat.Black or Coat.OrangeTabby)&&custom==null)return;
        if(Patterned(id)){FurSurface.Materials(palette);return;}
        var p=For(id);
        if(custom!=null){
            var a=custom.Ink;
            p=p with {Fur=a[0],Stripe=a[1],Seam=a[2],Eye=a[3],Edge=a[4],Pupil=Tabby(id)?p.Pupil:a[0]};
        }
        bool stripes=Tabby(id);
        var src=For(stripes?Coat.OrangeTabby:Coat.Black);
        Span<Blend> links=stackalloc Blend[12];
        links[0]=new(src.Fur,src.Edge,p.Fur,p.Edge);
        links[1]=new(src.Fur,src.Eye,p.Fur,p.Eye);
        links[2]=new(src.Edge,src.Eye,p.Edge,p.Eye);
        int count=3;
        if(stripes){
            links[count++]=new(src.Fur,src.Stripe,p.Fur,p.Stripe);
            links[count++]=new(src.Fur,src.Seam,p.Fur,p.Seam);
            links[count++]=new(src.Stripe,src.Edge,p.Stripe,p.Edge);
            links[count++]=new(src.Stripe,src.Eye,p.Stripe,p.Eye);
            links[count++]=new(src.Fur,src.Pupil,p.Fur,p.Pupil);
            links[count++]=new(src.Pupil,src.Eye,p.Pupil,p.Eye);
            links[count++]=new(src.Fur,0x4a1f06,p.Fur,p.Pupil);
            links[count++]=new(src.Fur,0x6b1420,p.Fur,0x81253d);
            links[count++]=new(0x050505,src.Edge,0x050505,p.Edge);
        }
        var edge=Rgb(p.Edge);
        foreach(ref uint pixel in palette){
            uint alpha=pixel>>24;
            if(alpha==0||(pixel&0xffffff)==0)continue; // transparent pixels and cast shadows
            Vector3 color=Rgb((int)pixel);
            if(alpha<255&&Math.Abs(color.X-color.Z)<=4){
                // The sticker edge may already be composited over a black shadow.
                color=edge*(color.X/246f);
            }else{
                float scale=alpha/255f;
                Vector3 raw=color/scale,mapped=raw;
                float best=1024;
                for(int j=0;j<count;j++)links[j].Match(raw,ref best,ref mapped);
                // Preserve independent artwork (hearts, sparks, tongue, etc.).
                if(best>=1024)continue;
                if(best>100)mapped=Vector3.Lerp(mapped,raw,(best-100)/924f);
                color=mapped*scale;
            }
            pixel=alpha<<24|Byte(color.X,alpha)<<16|Byte(color.Y,alpha)<<8|Byte(color.Z,alpha);
        }
    }

    internal static ToolStripMenuItem Menu(Coat selected,Func<Coat,bool> choose)
    {
        static string Title(Coat coat)=>"Coat  ·  "+For(coat).Name.Replace("&","&&");
        var menu=new ToolStripMenuItem(Title(selected));
        if(menu.DropDown is ToolStripDropDownMenu list){list.ShowCheckMargin=true;list.ShowImageMargin=true;}
        foreach(var coat in Ordered){
            var name=For(coat).Name;
            var icon=Head(coat);
            var item=new ToolStripMenuItem(name.Replace("&","&&"),icon){Checked=coat==selected,AccessibleName=name,Tag=coat,Available=coat!=Coat.Custom||File.Exists(Pattern.Location)};
            item.Disposed+=(_,_)=>item.Image?.Dispose();
            item.Click+=(_,_)=>{
                if(item.Checked||!choose(coat))return;
                Mark(menu,coat);
            };
            menu.DropDownItems.Add(item);
        }
        return menu;
    }

    internal static void Mark(ToolStripMenuItem menu,Coat coat){
        menu.Text="Coat  ·  "+For(coat).Name.Replace("&","&&");
        foreach(ToolStripMenuItem item in menu.DropDownItems){
            item.Checked=item.Tag is Coat c&&c==coat;
            if(item.Checked&&coat==Coat.Custom){var old=item.Image;item.Image=Head(coat);old?.Dispose();item.Available=true;}
        }
    }
    // Small ears and high contrast eyes stay legible in the Windows tray submenu.
    internal static Bitmap Head(Coat coat)
    {
        static Color C(int rgb)=>Color.FromArgb(unchecked((int)0xff000000)|rgb);
        var p=For(coat);
        if(coat==Coat.Custom)coat=Pattern.Load().Base;
        var bmp=new Bitmap(32,32);
        using var g=Graphics.FromImage(bmp);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using var shape=new GraphicsPath();
        shape.AddBezier(2,18,2,14,3,4,5,3);
        shape.AddLine(5,3,12,9);shape.AddLine(12,9,20,9);shape.AddLine(20,9,27,3);
        shape.AddBezier(27,3,29,4,30,14,30,18);
        shape.AddBezier(30,18,30,32,2,32,2,18);
        shape.CloseFigure();
        using var fur=new SolidBrush(C(p.Fur));
        using var ink=new Pen(C(p.Edge),2){LineJoin=LineJoin.Round};
        using var mark=new SolidBrush(C(p.Stripe));
        using var eyes=new SolidBrush(C(p.Eye));
        using var pupils=new SolidBrush(C(p.Pupil));
        g.FillPath(fur,shape);
        if(coat==Coat.Tora){
            using var stripe=new SolidBrush(C(p.Seam));
            g.SetClip(shape);
            g.FillEllipse(mark,-3,18,38,18);
            using var blaze=new GraphicsPath();
            blaze.AddBezier(14,7,16,12,12,15,12,18);
            blaze.AddBezier(12,18,15,18,17,15,20,17);
            blaze.AddBezier(20,17,18,14,17,11,17,7);
            g.FillPath(mark,blaze);
            g.FillEllipse(fur,13,16,6,8);
            g.FillEllipse(stripe,14,21,4,3);
            g.FillPolygon(stripe,new Point[]{new(5,5),new(5,13),new(10,10)});
            g.FillPolygon(stripe,new Point[]{new(27,5),new(27,13),new(22,10)});
            g.ResetClip();
        }else if(Patterned(coat)){
            using var detail=new SolidBrush(C(p.Seam));
            g.SetClip(shape);g.FillEllipse(mark,-2,0,17,22);g.FillEllipse(coat==Coat.Calico?detail:mark,17,0,17,21);
            if(coat==Coat.Tuxedo||coat==Coat.Marmalade){g.FillPath(fur,shape);g.FillEllipse(mark,9,21,14,10);}
            g.ResetClip();
        }else if(Tabby(coat))foreach(int x in new[]{11,16,21})g.FillEllipse(mark,x-1.5f,8,3,x==16?8:6);
        g.DrawPath(ink,shape);
        foreach(int x in new[]{10,22}){
            g.FillEllipse(eyes,x-4,15,8,9);g.FillEllipse(pupils,x-2,17,4,5);
        }
        return bmp;
    }
}
