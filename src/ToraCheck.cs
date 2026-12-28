using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

internal static class ToraCheck
{
    internal static unsafe int Run(string folder){
        var design=Pattern.Default(Coat.Tora);
        if(design.BuiltIn||!design.Valid||(int)Coat.Custom!=15||(int)Coat.BrownTabby!=16||Coats.All.Distinct().Count()!=17)
            throw new Exception("Coat IDs or palette changed");
        using var bank=new Atlas(Coat.Tora);
        foreach(bool fine in new[]{false,true}){
            var check=new uint[180*180];
            if(fine){
                var s=bank.Fur!;
                bank.Fine.Draw(FineBank.Start,-1,s.Source,out int x,out int y,out var box);
                s.Paint(FineBank.Start,0,x,y,box,check);
            }else bank.Expand(0,check,out _,out _);
            if(!check.Contains(0xff000000u|(uint)design.Ink[0])||!check.Contains(0xff000000u|(uint)design.Ink[1]))
                throw new Exception($"Incorrect projected pigments, fine={fine}");
        }
        using var page=new Bitmap(1040,520);
        using var g=Graphics.FromImage(page);g.Clear(Color.FromArgb(243,238,228));
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.Half;
        var pixels=new uint[180*180];
        int[] poses=[0,6,16,-2,64+14*28+9,49*64+9*26+11,-32,Atlas.Idle+312*3+274];
        for(int i=0;i<poses.Length;i++){
            int x=i%4*260,y=i/4*260;
            using var bg=new SolidBrush(Color.FromArgb(new[]{0xf3d8ad,0xb3dace,0xc2cbdf,0xdccada,0x9ababa,0xe6c1aa,0xc4d4af,0x59536a}[i]|unchecked((int)0xff000000)));
            using var area=new GraphicsPath();area.AddRoundedRectangle(new Rectangle(x+6,y+6,248,248),new Size(20,20));g.FillPath(bg,area);
            if(poses[i]>=0)bank.Expand(poses[i],pixels,out _,out _);else bank.Seated(-poses[i],pixels);
            var b=bank.Bounds;
            float scale=Math.Min(218f/b.Width,218f/b.Height);
            if(pixels.Count(p=>p==(0xff000000u|design.Ink[0]))<64||pixels.Count(p=>p==(0xff000000u|design.Ink[1]))<64)
                throw new Exception($"Missing markings for pose {i}");
            fixed(uint* data=pixels){
                using var frame=new Bitmap(180,180,720,PixelFormat.Format32bppPArgb,(nint)data);
                g.DrawImage(frame,x+130-(b.Left+b.Width*.5f)*scale,y+130-(b.Top+b.Height*.5f)*scale,180*scale,180*scale);
            }
        }
        page.Save(Path.Combine(folder,"Tora.png"),ImageFormat.Png);
        using var model=new ModelView();
        using var views=new Bitmap(1350,460);using var draw=Graphics.FromImage(views);
        draw.Clear(Color.FromArgb(177,201,199));
        foreach(int i in new[]{0,1,2})draw.DrawImageUnscaled(model.Render(450,460,i*44,12,0,design),450*i,0);
        views.Save(Path.Combine(folder,"ToraStudio.png"),ImageFormat.Png);
        Console.WriteLine("Tora, eight cursor poses and three Studio angles passed.");
        return 0;
    }
}
