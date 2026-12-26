using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text.Json;

// No changes to the user's preferences, cursor scheme or pointer position.
internal static class CoatTests
{
    const int N=Renderer.Size;
    static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    internal static unsafe int Run(string folder)
    {
        Application.EnableVisualStyles();
        Directory.CreateDirectory(folder);
        BuildInfo.Verify();
        Check(new Preferences().ActiveCoat==Coat.Black&&
            JsonSerializer.Deserialize<Preferences>("{\"Orange\":true}")!.ActiveCoat==Coat.OrangeTabby&&
            new Preferences(Skin:"unknown").ActiveCoat==Coat.Black,"Missing or legacy setting");
        using var cat=new Renderer{UseReach=true};
        using var control=new Renderer{UseReach=true};
        using var a=new Surface(1);
        using var b=new Surface(1);
        var pixels=new ReadOnlySpan<uint>((void*)a.Pixels,N*N);
        var baseline=new ReadOnlySpan<uint>((void*)b.Pixels,N*N);
        var menuTime=Stopwatch.StartNew();
        using var menu=Coats.Menu(cat.Skin,id=>{cat.SetCoat(id);return true;});
        using var fail=Coats.Menu(Coat.Black,_=>false);
        fail.DropDownItems[1].PerformClick();
        Check(((ToolStripMenuItem)fail.DropDownItems[0]).Checked,"Failed switch mutated menu");
        var drop=menu.DropDown;
        drop.Size=drop.GetPreferredSize(Size.Empty);
        using(var view=new Bitmap(drop.Width,drop.Height)){
            drop.DrawToBitmap(view,new Rectangle(0,0,view.Width,view.Height));
            view.Save(Path.Combine(folder,"Menu.png"),ImageFormat.Png);
        }
        var names=new HashSet<string>();
        var furs=new HashSet<int>();
        int pairs=0;
        foreach(var id in Coats.All){
            var p=Coats.For(id);
            Check(names.Add(p.Name)&&furs.Add(p.Fur),"Duplicate coat");
            var item=menu.DropDownItems.Cast<ToolStripMenuItem>().Single(x=>x.Tag is Coat key&&key==id);
            menuTime.Restart();item.PerformClick();menuTime.Stop();
            Check(cat.Skin==id&&item.Checked&&item.Image!=null&&menu.Text!.Replace("&&","&").Contains(p.Name)&&
                menu.DropDownItems.Cast<ToolStripMenuItem>().Count(x=>x.Checked)==1,"Menu selection "+id);
            var saved=new Preferences(Orange:cat.Orange,Skin:id.ToString(),ExtendedStride:true);
            Check(JsonSerializer.Deserialize<Preferences>(JsonSerializer.Serialize(saved))==saved&&saved.ActiveCoat==id,"Preferences "+id);
            control.SetOrange(cat.Orange);
            cat.Reset();control.Reset();
            int reach=0,gaze=0,carry=0;
            for(int i=0;i<432;i++){
                CompositionTest.Frame(cat,a,i,new Point(525,380),144);
                CompositionTest.Frame(control,b,i,new Point(525,380),144);
                Check(cat.FrameKey==control.FrameKey&&cat.Variant==control.Variant&&cat.OffsetX==control.OffsetX&&
                    cat.OffsetY==control.OffsetY&&cat.Opacity==control.Opacity&&cat.Bank.Bounds==control.Bank.Bounds,"Motion mismatch");
                if((cat.Variant&15)!=0)gaze++;
                if(cat.Variant>=16)reach++;
                if(cat.FrameKey>=Atlas.Total)carry++;
                if(i%17==0)Compare(pixels,baseline,p);
                pairs++;
            }
            // A straight sprint exercises both reach levels. Then let each coat
            // wind down through the automatic reading, doze and sleep sequence.
            int doze=0,napFrames=0;
            cat.Reset();control.Reset();cat.AutoRest=control.AutoRest=true;
            for(int i=0;i<240;i++){
                double idle=i<160?0:i<210?4.9: i<225?12.8:16.4;
                cat.IdleSeconds=control.IdleSeconds=idle;
                int x=64+Math.Min(i,120)*8;
                cat.Render(a.Pixels,1d/144,x,400,1,false,false,false,0);
                control.Render(b.Pixels,1d/144,x,400,1,false,false,false,0);
                Check(cat.FrameKey==control.FrameKey&&cat.Variant==control.Variant,"Sprint mismatch");
                if(cat.Variant>=16)reach++;
                if(cat.FrameKey>=Atlas.Total+64*28)doze++;
                if(cat.State==7)napFrames++;
                if(i%11==0||i==218)Compare(pixels,baseline,p);
                pairs++;
            }
            Check(reach>0&&doze>0&&carry>0&&napFrames>0&&gaze>0,$"{id} reach {reach}, doze {doze}, carry {carry}, asleep {napFrames}, gaze {gaze}");
            cat.AutoRest=control.AutoRest=false;
            uint[] frame=new uint[N*N],reference=new uint[N*N];
            foreach(int key in new[]{0,64,1856,3552,Atlas.Extra+54,Atlas.Brake+36,Atlas.Shift+581,Atlas.Idle+32,
                Atlas.Idle+266,Atlas.Action+28,Atlas.Purr+30,Atlas.Purr+688,Atlas.Spin+31,Atlas.Book+77,Atlas.Book+272}){
                cat.Bank.Expand(key,frame,out int x,out int y);
                control.Bank.Expand(key,reference,out int u,out int v);
                Check(x==u&&y==v,"Pose offset");Compare(frame,reference,p);pairs++;
            }
            using(var nap=new PoseFile(cat.Orange?"OrangeDoze":"Doze",32*24,3,id))
            using(var original=new PoseFile(cat.Orange?"OrangeDoze":"Doze",32*24,3,control.Skin)){
                nap.Expand(125,frame,out int nx,out int ny);
                if(cat.Bank.Fur is {} fur){frame.CopyTo(fur.Source,0);fur.Paint(Atlas.Total+64*28+125,0,nx,ny,nap.Bounds,frame);}original.Expand(125,reference,out _,out _);
                Compare(frame,reference,p);pairs++;
            }
            Console.WriteLine($"{p.Name}  {menuTime.Elapsed.TotalMilliseconds:F1} ms switch. 144 Hz trace with {gaze} gaze / {reach} reach / {carry} carry / {doze} doze / {napFrames} sleep samples.");
        }
        cat.Bank.Face.Enabled=false;
        menu.DropDownItems[0].PerformClick();
        Check(cat.Skin==Coat.Black&&!cat.Bank.Face.Enabled,"Restore Black or reactive preference");
        Console.WriteLine($"{names.Count} coats, {pairs} pose pairs. Menu, preference round trips, failed switch, offsets, motion, colors and alpha checks passed.");
        Preview(Path.Combine(folder,"Coats.png"),Coats.All);
        Preview(Path.Combine(folder,"Tabbies.png"),[Coat.OrangeTabby,Coat.BrownTabby,Coat.SilverTabby]);
        return 0;
    }

    static void Compare(ReadOnlySpan<uint> image,ReadOnlySpan<uint> reference,Coats.Paint paint)
    {
        int fur=0,secondary=0;
        bool patterned=Pattern.Templates.Any(c=>Coats.For(c).Name==paint.Name);
        for(int i=0;i<image.Length;i++){
            uint c=image[i],a=c>>24;
            if(c==(0xff000000u|(uint)paint.Fur))fur++;
            else if(c==(0xff000000u|(uint)paint.Stripe)||c==(0xff000000u|(uint)paint.Seam))secondary++;
            if(a!=(reference[i]>>24)||(c&255)>a||((c>>8)&255)>a||((c>>16)&255)>a)
                throw new InvalidOperationException("Coverage or premultiplication "+paint.Name);
        }
        Check(fur>50||patterned&&fur+secondary>100,"Missing fur "+paint.Name);
    }

    static unsafe void Draw(Graphics g,Atlas bank,int pose,int cx,int cy)
    {
        using var art=new Bitmap(N,N,PixelFormat.Format32bppPArgb);
        var area=art.LockBits(new Rectangle(0,0,N,N),ImageLockMode.WriteOnly,art.PixelFormat);
        try{bank.Expand(pose,new Span<uint>((void*)area.Scan0,N*N),out _,out _);}
        finally{art.UnlockBits(area);}
        var box=bank.Bounds;
        g.DrawImageUnscaled(art,cx-box.Left-box.Width/2,cy-box.Top-box.Height/2);
    }

    static void Preview(string path,Coat[] selection)
    {
        using var sheet=new Bitmap(selection.Length>3?1520:1152,121+241*((selection.Length+(selection.Length>3?3:2))/(selection.Length>3?4:3)));
        using var g=Graphics.FromImage(sheet);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.FromArgb(247,245,241));
        using var headline=new Font("Segoe UI",34,FontStyle.Bold,GraphicsUnit.Pixel);
        using var caption=new Font("Segoe UI",23,FontStyle.Bold,GraphicsUnit.Pixel);
        using var small=new Font("Segoe UI",17,FontStyle.Regular,GraphicsUnit.Pixel);
        using var ink=new SolidBrush(Color.FromArgb(35,34,44));
        using var secondary=new SolidBrush(Color.FromArgb(86,85,95));
        g.DrawString("Cat Cursor",headline,ink,30,26);
        using var right=new StringFormat{Alignment=StringAlignment.Far};
        g.DrawString(BuildInfo.Edition+(selection.Length==3?"    /    Tabby collection":"    /    Coat collection"),small,secondary,sheet.Width-30,41,right);
        for(int i=0;i<selection.Length;i++){
            Coat coat=selection[i];
            using var bank=new Atlas(coat);
            int cols=selection.Length>3?4:3;
            int x=32+i%cols*368,y=98+i/cols*241;
            var paint=Coats.For(coat);
            using var tile=new GraphicsPath();
            tile.AddRoundedRectangle(new Rectangle(x,y,352,224),new Size(18,18));
            using var background=new SolidBrush(Color.FromArgb(255,252,247));
            g.FillPath(background,tile);
            var tint=Color.FromArgb(unchecked((int)0xff000000)|paint.Fur);
            using var card=new SolidBrush(Color.FromArgb(46,tint));
            g.FillPath(card,tile);
            g.DrawString(paint.Name,caption,ink,x+18,y+13);
            int pos=x+264;
            foreach(int rgb in new[]{paint.Fur,paint.Stripe==paint.Fur?paint.Seam:paint.Stripe,Coats.Patterned(coat)?paint.Seam:paint.Eye}){
                using var color=new SolidBrush(Color.FromArgb(unchecked((int)0xff000000)|rgb));
                g.FillEllipse(color,pos,y+23,18,18);
                g.DrawEllipse(Pens.White,pos,y+23,18,18);pos+=25;
            }
            Draw(g,bank,0,x+57,y+131);
            Draw(g,bank,64+12*28+9,x+161,y+131);
            Draw(g,bank,Atlas.Idle+4*312+274,x+275,y+149);
        }
        sheet.Save(path,ImageFormat.Png);
    }
}
