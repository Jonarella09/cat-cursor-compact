internal sealed partial class PhotoSample
{
    readonly bool suggest;
    Rectangle sampleBounds;
    int[] ideas=[];
    internal static int[]? Suggest(Form owner){
        if(reference==null&&!OpenFile(owner))return null;
        using var sampler=new PhotoSample(reference!,_=>{},true){StartPosition=FormStartPosition.CenterParent};
        return sampler.ShowDialog(owner)==DialogResult.OK?sampler.ideas:null;
    }
    void FindColors(){
        int w=Math.Max(1,source.Width/2),h=Math.Max(1,source.Height/2);
        sampleBounds=new(Math.Clamp(pixel.X-w/2,0,source.Width-w),Math.Clamp(pixel.Y-h/2,0,source.Height-h),w,h);
        // Clamp the center as well as the box. After a drag to the edge,
        // one arrow press should move the selection back into the photo.
        pixel=new(sampleBounds.Left+w/2,sampleBounds.Top+h/2);
        ideas=Extract(source,sampleBounds);
        apply.Enabled=ideas.Length>0;
        color.Preview=ideas.Select(v=>Color.FromArgb(unchecked((int)0xff000000)|v)).ToArray();
        color.Text=apply.Enabled?"Ideas":"No colors";
        color.AccessibleName=apply.Enabled?"See ideas for "+string.Join(", ",ideas.Select(v=>"#"+v.ToString("X6"))):"No visible colors";
        color.TabStop=true;color.Enabled=apply.Enabled;color.Invalidate();
        info.Text=apply.Enabled?"Drag the box or use arrows. Shift moves faster. Colors stay on this device.":"Move the box onto visible fur.";
    }
    // Sample a bounded grid even for large photos. Use actual pigments from
    // the chosen rectangle, excluding transparent backgrounds.
    internal static int[] Extract(Bitmap image,Rectangle box){
        box=Rectangle.Intersect(box,new Rectangle(Point.Empty,image.Size));
        if(box.Width<=0||box.Height<=0)return [];
        var bins=new Dictionary<int,(int count,int r,int g,int b)>();
        int nx=Math.Min(box.Width,36),ny=Math.Min(box.Height,36);
        for(int j=0;j<ny;j++)for(int i=0;i<nx;i++){
            var c=image.GetPixel(box.Left+(int)((i+.5)*box.Width/nx),box.Top+(int)((j+.5)*box.Height/ny));
            if(c.A<128)continue;
            int key=(c.R>>5)*64+(c.G>>5)*8+(c.B>>5);
            bins.TryGetValue(key,out var b);
            bins[key]=(b.count+1,b.r+c.R,b.g+c.G,b.b+c.B);
        }
        if(bins.Count==0)return [];
        var choices=bins.Values.OrderByDescending(b=>b.count).Take(20)
            .Select(b=>Color.FromArgb(b.r/b.count,b.g/b.count,b.b/b.count)).ToArray();
        static int Light(Color c)=>299*c.R+587*c.G+114*c.B;
        static int Rgb(Color c)=>c.ToArgb()&0xffffff;
        Color main=choices[0],dark=choices.MinBy(Light),light=choices.MaxBy(Light);
        if(Light(main)-Light(dark)<Light(light)-Light(main))(light,dark)=(dark,light);
        Color accent=choices.Skip(1).FirstOrDefault(c=>c!=dark&&c!=main,light);
        return [Rgb(main),Rgb(dark),Rgb(accent)];
    }
}

internal sealed partial class CoatStudio
{
    void FromPhoto(){
        StopWalk();
        if(PhotoSample.Suggest(this) is not {Length:3} colors)return;
        int Light(int v)=>299*(v>>16)+587*((v>>8)&255)+114*(v&255);
        int dark=colors.MinBy(Light),light=colors.MaxBy(Light);
        var menu=NewChoices();
        Pattern Palette(Coat style,int a,int b,int c)=>new(style,[a,b,c,design.Ink[3],design.Ink[4]],design.Marks);
        AddChoice(menu,"Use photo colors",Palette(design.Base,colors[0],Plain(design)?colors[0]:colors[1],colors[2]),false);
        AddChoice(menu,"Try a pale bib",Palette(Coat.Tuxedo,dark,light,colors[2]),false);
        AddChoice(menu,"Try dark points",Palette(Coat.SealPoint,light,dark,colors[0]),false);
        AddChoice(menu,"Try patches",Palette(Coat.Calico,light,dark,colors[2]),false);
        void StampIdea(string label,int style,int rgb){
            var item=new InkMenuItem(label,design with{Ink=[rgb,rgb,rgb,rgb,rgb]},false,DeviceDpi);
            item.AccessibleDescription="Stamp #"+rgb.ToString("X6")+" on the current layer";
            item.Click+=(_,_)=>Stamp(style,rgb);menu.Items.Add(item);
        }
        StampIdea("Add light socks",0,light);
        StampIdea("Add dark tail rings",1,dark);
        ShowMenu(photo,FinishChoices(menu));
    }
}
