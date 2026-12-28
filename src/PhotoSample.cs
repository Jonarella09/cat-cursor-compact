using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using T=CatTheme;

// Owned only by the Studio process. The caller receives a pigment, never a
// filename or any photo metadata. A source can be reused for multiple swatches.
internal sealed partial class PhotoSample:Form
{
    static Bitmap? reference;
    static Bitmap LoadImage(string path){
        using var input=File.OpenRead(path);
        using var source=Image.FromStream(input,false,false);
        if((long)source.Width*source.Height>64000000)throw new InvalidDataException("Choose an image smaller than 64 megapixels.");
        if(source.PropertyIdList.Contains(274)&&source.GetPropertyItem(274)?.Value is { Length:>=2 } b){
            source.RotateFlip(BitConverter.ToUInt16(b,0) switch{
                2=>RotateFlipType.RotateNoneFlipX,3=>RotateFlipType.Rotate180FlipNone,
                4=>RotateFlipType.RotateNoneFlipY,5=>RotateFlipType.Rotate90FlipX,
                6=>RotateFlipType.Rotate90FlipNone,7=>RotateFlipType.Rotate270FlipX,
                8=>RotateFlipType.Rotate270FlipNone,_=>RotateFlipType.RotateNoneFlipNone});
        }
        var result=new Bitmap(source.Width,source.Height,PixelFormat.Format32bppArgb);
        try{using var g=Graphics.FromImage(result);g.CompositingMode=CompositingMode.SourceCopy;g.DrawImageUnscaled(source,0,0);return result;}
        catch{result.Dispose();throw;}
    }
    internal static void Forget(){reference?.Dispose();reference=null;}
    static bool OpenFile(Form parent){
        using var choose=new OpenFileDialog{Filter="Photos|*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff",Title="Choose a reference photo",RestoreDirectory=true,AddToRecent=false};
        if(choose.ShowDialog(parent)!=DialogResult.OK)return false;
        try{var next=LoadImage(choose.FileName);Forget();reference=next;return true;}
        catch(Exception e)when(e is ArgumentException or IOException or InvalidDataException or OutOfMemoryException or System.Runtime.InteropServices.ExternalException or UnauthorizedAccessException){
            MessageBox.Show(parent,"Try a smaller JPEG or PNG that opens in Photos.","Couldn’t open this picture",MessageBoxButtons.OK,MessageBoxIcon.Information);return false;
        }
    }
    internal static int? Pick(Form owner,Action<int> changed){
        if(reference==null&&!OpenFile(owner))return null;
        using var sampler=new PhotoSample(reference!,changed);
        sampler.StartPosition=FormStartPosition.Manual;sampler.Location=owner.Location;
        return sampler.ShowDialog(owner)==DialogResult.OK?sampler.selected:null;
    }
    readonly StudioSurface area=new();
    readonly StudioButton color,apply;
    readonly Label info;
    readonly Action<int> changed;
    readonly Font heading=new("Segoe UI",14,FontStyle.Bold),body=new("Segoe UI",10);
    Bitmap source;
    Bitmap? background;
    Point pixel;
    int? selected;
    Rectangle region;
    int D(int n)=>(int)Math.Round(n*DeviceDpi/96d);
    PhotoSample(Bitmap input,Action<int> watch,bool suggestions=false){
        suggest=suggestions;
        source=input;changed=watch;
        Text="Coat Studio   /   Photo";FormBorderStyle=FormBorderStyle.FixedDialog;
        BackColor=T.Paper;ForeColor=T.Ink;Font=body;KeyPreview=true;
        MinimizeBox=MaximizeBox=ShowInTaskbar=false;AutoScaleMode=AutoScaleMode.None;
        var screen=Screen.FromPoint(Cursor.Position).WorkingArea;
        ClientSize=new(Math.Min(D(648),screen.Width-D(20)),Math.Min(D(486),screen.Height-D(56)));
        HandleCreated+=(_,_)=>T.Frame(this);
        int w=ClientSize.Width,h=ClientSize.Height;
        StudioButton Btn(string text,int x,int y,int width,Action action){
            var b=new StudioButton{Text=text,Bounds=new(x,y,D(width),D(38))};
            Controls.Add(b);b.Click+=(_,_)=>action();return b;
        }
        Controls.Add(new Label{Text=suggest?"Find coat colors":"Sample a photo",Font=heading,TextAlign=ContentAlignment.MiddleLeft,Bounds=new(D(20),D(9),D(235),D(40))});
        Btn("Change photo",w-D(282),D(10),140,()=>{if(OpenFile(this)){source=reference!;ResetPicture();}});
        Btn("Remove",w-D(132),D(10),112,()=>{Forget();DialogResult=DialogResult.Cancel;}).Quiet=true;
        area.Bounds=new(D(20),D(58),w-D(40),Math.Max(1,h-D(161)));
        area.AccessibleName=suggest?"Reference photo. Move the box with arrow keys. Shift moves faster.":
            "Reference photo. Click or use arrow keys to sample. Shift moves ten pixels.";
        area.Cursor=Cursors.Cross;area.Paint+=Draw;
        area.MouseDown+=(_,e)=>{if(e.Button==MouseButtons.Left){area.Focus();area.Capture=true;SelectPoint(e.Location);}};
        area.MouseMove+=(_,e)=>{if(area.Capture&&e.Button==MouseButtons.Left)SelectPoint(e.Location);};
        area.MouseUp+=(_,_)=>area.Capture=false;
        Controls.Add(area);
        info=new Label{Bounds=new(D(20),h-D(98),w-D(30),D(30)),TextAlign=ContentAlignment.MiddleLeft,ForeColor=T.Muted};
        Controls.Add(info);
        color=Btn("",D(20),h-D(58),152,()=>{if(suggest&&ideas.Length>0)DialogResult=DialogResult.OK;});color.TabStop=false;
        CancelButton=Btn("Cancel",w-D(292),h-D(58),110,()=>DialogResult=DialogResult.Cancel);
        apply=Btn(suggest?"See ideas":"Use sample",w-D(170),h-D(58),150,()=>DialogResult=DialogResult.OK);
        apply.Primary=true;AcceptButton=apply;
        ResetPicture();
    }
    void ResetPicture(){
        background?.Dispose();background=null;
        double k=Math.Min((double)area.Width/source.Width,(double)area.Height/source.Height);
        int w=Math.Max(1,(int)Math.Round(source.Width*k)),h=Math.Max(1,(int)Math.Round(source.Height*k));
        region=new((area.Width-w)/2,(area.Height-h)/2,w,h);
        pixel=new(source.Width/2,source.Height/2);
        selected=null;apply.Enabled=false;color.Text="Pick a color";color.Swatch=null;
        color.AccessibleName=color.Text;ActiveControl=area;
        info.Text="Click or drag to sample. Use the arrow keys for single pixels.";
        if(suggest)FindColors();
        area.Invalidate();
    }
    void SelectPoint(Point point){
        if(!region.Contains(point))return;
        int x=(int)((point.X-region.X+.5)*source.Width/region.Width);
        int y=(int)((point.Y-region.Y+.5)*source.Height/region.Height);
        if(suggest){
            x=Math.Clamp(x,sampleBounds.Width/2,source.Width-sampleBounds.Width+sampleBounds.Width/2);
            y=Math.Clamp(y,sampleBounds.Height/2,source.Height-sampleBounds.Height+sampleBounds.Height/2);
            if(pixel==new Point(x,y))return;
        }
        Sample(x,y);
    }
    void Sample(int x,int y){
        pixel=new(Math.Clamp(x,0,source.Width-1),Math.Clamp(y,0,source.Height-1));
        if(suggest){FindColors();area.Invalidate();return;}
        var c=source.GetPixel(pixel.X,pixel.Y);
        selected=c.A==0?null:c.ToArgb()&0xffffff;
        apply.Enabled=selected.HasValue;
        color.Text=selected is int v?"#"+v.ToString("X6"):"Transparent";
        color.Swatch=selected.HasValue?Color.FromArgb(255,c):null;color.AccessibleName=color.Text;color.Invalidate();
        info.Text=selected.HasValue?$"R {c.R}    G {c.G}    B {c.B}       ·       Pixel {pixel.X+1}, {pixel.Y+1}":"Pick a pixel with color.";
        if(selected is int rgb)changed(rgb);
        area.Invalidate();
    }
    void Draw(object? sender,PaintEventArgs e){
        var g=e.Graphics;
        if(background==null){
            background=new Bitmap(area.Width,area.Height);
            using var frame=Graphics.FromImage(background);
            frame.Clear(T.Panel);frame.InterpolationMode=InterpolationMode.HighQualityBicubic;
            frame.PixelOffsetMode=PixelOffsetMode.Half;
            frame.DrawImage(source,region);
        }
        g.DrawImageUnscaled(background,Point.Empty);
        if(suggest){
            float sx=region.Width/(float)source.Width,sy=region.Height/(float)source.Height;
            var rect=new RectangleF(region.Left+sampleBounds.Left*sx,region.Top+sampleBounds.Top*sy,
                Math.Max(1,sampleBounds.Width*sx-1),Math.Max(1,sampleBounds.Height*sy-1));
            using var outside=new Pen(Color.FromArgb(180,Color.Black),D(4));
            using var inside=new Pen(Color.White,D(2)){DashStyle=DashStyle.Dash};
            g.DrawRectangle(outside,rect);g.DrawRectangle(inside,rect);return;
        }
        if(selected==null)return;
        int x=region.Left+(int)((pixel.X+.5)*region.Width/source.Width),y=region.Top+(int)((pixel.Y+.5)*region.Height/source.Height);
        using var white=new Pen(Color.White,D(3));
        using var black=new Pen(Color.Black,Math.Max(1,D(1)));
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.DrawEllipse(white,x-D(6),y-D(6),D(12),D(12));g.DrawEllipse(black,x-D(6),y-D(6),D(12),D(12));
        int step=D(10),size=11*step,left=x>area.Width/2?D(10):area.Width-D(10)-size,top=D(10);
        g.FillRectangle(Brushes.Black,left-D(3),top-D(3),size+D(6),size+D(6));
        g.SmoothingMode=SmoothingMode.None;g.InterpolationMode=InterpolationMode.NearestNeighbor;g.PixelOffsetMode=PixelOffsetMode.Half;
        g.DrawImage(source,new Rectangle(left,top,size,size),new Rectangle(pixel.X-5,pixel.Y-5,11,11),GraphicsUnit.Pixel);
        g.PixelOffsetMode=PixelOffsetMode.Default;
        g.DrawRectangle(white,left+5*step,top+5*step,step,step);g.DrawRectangle(black,left+5*step,top+5*step,step,step);
    }
    protected override bool ProcessCmdKey(ref Message m,Keys keys){
        if((keys&(Keys.Alt|Keys.Control))!=0)return base.ProcessCmdKey(ref m,keys);
        int d=(keys&Keys.Shift)!=0?10:1;
        if(suggest){
            bool horizontal=(keys&Keys.KeyCode) is Keys.Left or Keys.Right;
            int extent=horizontal?source.Width:source.Height;
            d=Math.Min(d*Math.Max(1,extent/100),Math.Max(1,extent/10));
        }
        switch(keys&Keys.KeyCode){
            case Keys.Left:Sample(pixel.X-d,pixel.Y);break;
            case Keys.Right:Sample(pixel.X+d,pixel.Y);break;
            case Keys.Up:Sample(pixel.X,pixel.Y-d);break;
            case Keys.Down:Sample(pixel.X,pixel.Y+d);break;
            default:return base.ProcessCmdKey(ref m,keys);
        }
        return true;
    }
    internal static void Check(string folder){
        using var test=new Bitmap(200,120);
        test.SetPixel(100,60,Color.FromArgb(72,145,201));
        string file=Path.Combine(folder,"Pigment.png");test.Save(file,ImageFormat.Png);
        using var loaded=LoadImage(file);int result=-1;
        using var form=new PhotoSample(loaded,c=>result=c);
        _=form.Handle;
        form.SelectPoint(new Point(form.area.Width/2,form.area.Height/2));
        if(result!=0x4891c9||!form.apply.Enabled)throw new InvalidOperationException("Photo pigment");
        form.Sample(-1,-1);if(form.apply.Enabled)throw new InvalidOperationException("Transparent boundary");
        form.Sample(100,60);
        using var sample=new Bitmap(form.area.Width,form.area.Height);
        form.area.DrawToBitmap(sample,form.area.ClientRectangle);
        using var ideasForm=new PhotoSample(loaded,_=>{},true);
        ideasForm.Sample(-1,-1);
        Message msg=default;
        ideasForm.ProcessCmdKey(ref msg,Keys.Right);
        var areaBox=ideasForm.sampleBounds;
        if(areaBox.Left!=2)throw new InvalidOperationException("Photo box arrow at edge");
        ideasForm.ProcessCmdKey(ref msg,Keys.Shift|Keys.Right);
        areaBox=ideasForm.sampleBounds;
        if(areaBox.Left!=22)throw new InvalidOperationException("Photo box quick move");
        Console.WriteLine("Photo loading, pixel selection, keyboard selection, alpha, bounds and magnifier passed.");
    }
    protected override void Dispose(bool disposing){
        if(disposing){background?.Dispose();body.Dispose();heading.Dispose();}
        base.Dispose(disposing);
    }
}
