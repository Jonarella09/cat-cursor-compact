using System.Drawing.Imaging;
using System.Drawing.Drawing2D;

internal static class IdentityTest{
    internal static int Key(int pose,int n)=>pose==0?n:pose==1?64+n*28+9:Atlas.Idle+((n+1)/2%32)*312+274;
    public static unsafe int Run(string folder){
        Directory.CreateDirectory(folder);
        using var studio=new ModelView();
        using var sheet=new Bitmap(5*248,4*254);
        using var g=Graphics.FromImage(sheet);
        g.Clear(Color.FromArgb(225,239,233));g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode=PixelOffsetMode.HighQuality;
        using var f=new Font("Segoe UI",12,FontStyle.Bold);
        int row=0;
        foreach(var style in new[]{Coat.Snowdrop,Coat.Calico}){
            using var atlas=new Atlas(style);
            Pattern p=Pattern.Default(style);
            var pixels=new uint[180*180];int column=0;
            foreach(var (pose,n) in new[]{(0,0),(0,6),(0,16),(1,50),(2,8)}){
                int x=248*column,y=508*row;
                atlas.Expand(Key(pose,n),pixels,out int offX,out int offY);
                var r=atlas.Bounds;
                float sc=Math.Min(215f/r.Width,202f/r.Height);
                fixed(uint* src=pixels){
                    using var cat=new Bitmap(180,180,720,PixelFormat.Format32bppPArgb,(nint)src);
                    g.DrawImage(cat,x+124-sc*(r.Left+r.Width*.5f),y+128-sc*(r.Top+r.Height*.5f),180*sc,180*sc);
                }
                var model=studio.Render(496,454,n*5.625,22,pose,p);
                g.DrawImage(model,new Rectangle(x,y+271,248,227));
                if(column==0){
                    g.DrawString(style+"    Cursor",f,Brushes.Black,14,y+2);
                    g.DrawString("Studio    "+BuildInfo.Edition,f,Brushes.Black,14,y+250);
                }
                column++;
            }
            row++;
        }
        sheet.Save(Path.Combine(folder,"Comparison.png"),ImageFormat.Png);
        return 0;
    }
}
