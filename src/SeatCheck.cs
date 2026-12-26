using System.Drawing.Imaging;
using System.Drawing.Drawing2D;

internal static class SeatCheck
{
    internal static unsafe int Run(string folder){
        using var page=new Bitmap(4*256,((Coats.All.Length+3)/4)*255);
        using var g=Graphics.FromImage(page);
        g.Clear(Color.FromArgb(149,172,182));
        g.InterpolationMode=InterpolationMode.NearestNeighbor;g.PixelOffsetMode=PixelOffsetMode.Half;
        var pixels=new uint[180*180];
        using(var probe=new Atlas(Coat.Custom,Pattern.Default(Coat.Marmalade))){
          probe.Seated(32,pixels);
          int x=probe.Bounds.Left+probe.Bounds.Width/2,y=79;
          if(!probe.Fur!.Pick(x,y,5,0x2266cc,out var mark)||mark.Part!=0||mark.Y<10||mark.Z<13)
              throw new Exception("Missed the nape");
          if((pixels[y*180+x]&255)>150)throw new Exception("Bib covered the nape");
          var custom=Pattern.Default(Coat.Marmalade) with {Marks=[mark]};
          probe.Fur.Set(custom);probe.Seated(32,pixels);
          if((pixels[y*180+x]&255)<165)throw new Exception("Nape stroke not applied");
          custom.Save(Path.Combine(folder,"Nape.json"));
          using var loaded=new Atlas(Coat.Custom,Pattern.Load(Path.Combine(folder,"Nape.json")));
          var saved=new uint[pixels.Length];loaded.Seated(32,saved);
          if(!pixels.AsSpan().SequenceEqual(saved))throw new Exception("Stroke failed to round trip");
        }
        int r=0;
        foreach(var coat in Coats.All){
            using var bank=new Atlas(coat);
            using var studio=new Atlas(Coat.Custom,Pattern.Default(coat));
            var exact=new uint[pixels.Length];
            foreach(int phase in new[]{0,46,241,575})for(int h=0;h<64;h+=2){
                bank.Seated(h,pixels,phase);studio.Seated(h,exact,phase);
                if(!pixels.AsSpan().SequenceEqual(exact))throw new Exception($"Studio mismatch {coat} {h} {phase}");
            }
            bank.Seated(32,pixels);
            var box=bank.Bounds;
            float s=Math.Min(240f/box.Width,225f/box.Height);
            int l=(r%4)*256,t=(r/4)*255;
            fixed(uint* data=pixels){
                using var frame=new Bitmap(180,180,720,PixelFormat.Format32bppPArgb,(nint)data);
                g.DrawImage(frame,l+128-(box.Left+.5f*box.Width)*s,t+115-(box.Top+.5f*box.Height)*s,180*s,180*s);
            }
            g.DrawString(coat.ToString(),SystemFonts.DefaultFont,Brushes.Black,l+84,t+230);r++;
        }
        page.Save(Path.Combine(folder,"Back.png"),ImageFormat.Png);
        Console.WriteLine($"Seated rear audit {r} coats, {128*r} frame comparisons, nape pick, stroke and save");
        return 0;
    }
}
