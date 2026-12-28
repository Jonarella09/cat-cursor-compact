using System.Diagnostics;
using System.Drawing.Imaging;
using System.Text.Json;

internal static class StudioTest
{
    static void Assert(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
    internal static int Run(string folder){
        Application.EnableVisualStyles();
        Directory.CreateDirectory(folder);
        using(var studio=new CoatStudio(0,true)){
            _=studio.Handle;studio.PerformLayout();
            void Capture(string name){
                studio.PerformLayout();
                using var bmp=new Bitmap(studio.ClientSize.Width,studio.ClientSize.Height);
                using var g=Graphics.FromImage(bmp);
                g.Clear(studio.BackColor);
                void Draw(Control container,Point origin){
                    foreach(Control control in container.Controls){
                        if(!studio.DrawForTest(control))continue;
                        _=control.Handle;
                        Assert(control.Width>0&&control.Height>0&&control.Left>=0&&control.Top>=0&&
                            control.Right<=container.ClientSize.Width+1&&control.Bottom<=container.ClientSize.Height+1,
                            "Studio layout "+control.Text+" "+control.Bounds+" in "+container.ClientSize);
                        using var img=new Bitmap(control.Width,control.Height);
                        control.DrawToBitmap(img,control.ClientRectangle);
                        var pt=new Point(origin.X+control.Left,origin.Y+control.Top);
                        g.DrawImageUnscaled(img,pt);
                        if(control.HasChildren)Draw(control,pt);
                    }
                }
                Draw(studio,Point.Empty);
                bmp.Save(Path.Combine(folder,name+".png"),ImageFormat.Png);
            }
            studio.CheckChoiceMenus(folder);
            var normal=studio.ClientSize;
            CatTheme.Preview(false);
            studio.ShowSample(Coat.Snowdrop,true);Capture("Snowdrop");
            studio.CheckFilled(()=>Capture("Filled"),()=>Capture("Underside"));
            studio.ShowSample(Coat.Snowdrop,false);Capture("Exact");
            studio.ShowSample(Coat.Calico,true);Capture("Studio");
            CatTheme.Preview(true);Capture("StudioDark");
            studio.Size=studio.MinimumSize;
            Capture("StudioCompact");
            studio.ClientSize=normal;CatTheme.Refresh();
            studio.CheckStudioTools(folder,()=>Capture("StudioLayers"));
            studio.TestEditor();
            studio.TestStroke();
            Assert(studio.Design.Marks.Length>0,"Stroke missed");
            studio.Turn(19);studio.History(false);
            Assert(studio.Design.Marks.Length==0,"Undo");
            studio.History(true);studio.Turn(-19);
            string saved=Path.Combine(folder,"studio-sample.json");
            studio.Design.Save(saved);
            var copy=Pattern.Load(saved);
            Assert(copy.Marks.SequenceEqual(studio.Design.Marks)&&copy.Ink.SequenceEqual(studio.Design.Ink),"Saved colors");
            Console.WriteLine("Studio preview, rotation, brush, undo, redo and local save/reopen passed.");
        }
        uint[] pixels=new uint[180*180],before=new uint[180*180];
        using var origin=new Atlas(true);
        using var surface=new Atlas(Coat.Calico);
        origin.Expand(0,before,out _,out _);
        surface.Expand(0,pixels,out _,out _);
        var fur=surface.Fur!;
        Assert(fur.Pick(90,86,6,0x14b5fc,out var spot),"No surface");
        var p=Pattern.Default(Coat.Calico);
        fur.Set(p with{Marks=[spot]});surface.Expand(0,pixels,out _,out _);
        Assert(pixels.Any(x=>x==0xff14b5fc),"Paint not visible");
        int count=0;
        for(int k=0;k<Atlas.Total;k+=67){
            origin.Expand(k,before,out var x,out var y);surface.Expand(k,pixels,out var u,out var v);
            Assert(x==u&&y==v&&origin.Bounds==surface.Bounds,"Pose or bounds changed");
            for(int i=0;i<before.Length;i++)if((before[i]>>24)!=(pixels[i]>>24))
                throw new InvalidOperationException("Alpha difference "+k+" "+i);
            count++;
        }
        Console.WriteLine($"{count} distributed pose checks with a brush stroke passed.");
        foreach(var style in new[]{Coat.OrangeTabby,Coat.Calico,Coat.Tuxedo,Coat.Marmalade,Coat.Tora,Coat.Custom}){
            using var cat=new Renderer{UseReach=true};
            cat.SetCoat(style);
            if(style==Coat.Custom)cat.Bank.Fur!.Set(p with{Marks=Enumerable.Range(0,100).Select(i=>
                new Spot(6,(i%10-5)*3,(i/10-5)*3,16,4,0x14b5fc)).ToArray()});
            using var layer=new Surface(1);
            Point anchor=new(500,400);
            for(int i=0;i<432;i++)CompositionTest.Frame(cat,layer,i,anchor,144);
            var elapsed=new double[1296];
            long bytes=GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<elapsed.Length;i++){
                long start=Stopwatch.GetTimestamp();
                CompositionTest.Frame(cat,layer,i,anchor,144);
                elapsed[i]=Stopwatch.GetElapsedTime(start).TotalMicroseconds;
            }
            bytes=GC.GetAllocatedBytesForCurrentThread()-bytes;
            Array.Sort(elapsed);
            Console.WriteLine($"{style} 144 Hz synthetic tick, median {elapsed[648]:F1} us, p95 {elapsed[1231]:F1} us, mean {elapsed.Average():F1} us, {bytes} B managed allocation. No compositor.");
        }
        return 0;
    }
}



internal sealed partial class CoatStudio
{
    internal void CheckChoiceMenus(string folder){
        void Check(bool ok,string msg){if(!ok)throw new InvalidOperationException(msg);}
        var original=design;
        var custom=Pattern.Default(Coat.Tora) with{Ink=[0x003311,0xceacdd,0x7e5670,0xffdc0a,0x2d1000]};
        void Inspect(ContextMenuStrip menu,string name,Pattern[]? choices=null){
            using(menu){
                var before=design;
                int depth=undo.Count;
                CatTheme.Menu(menu);
                menu.Size=menu.GetPreferredSize(Size.Empty);
                menu.PerformLayout();
                using var bmp=new Bitmap(menu.Width,menu.Height);
                menu.DrawToBitmap(bmp,new Rectangle(Point.Empty,bmp.Size));
                bmp.Save(Path.Combine(folder,name+".png"),ImageFormat.Png);
                Check(Same(before,design)&&depth==undo.Count,"Opening a palette changed the coat");
                Check(menu.Items.Count==(choices?.Length??5),"Preset count changed");
                for(int n=0;n<menu.Items.Count;n++){
                    var item=(InkMenuItem)menu.Items[n];
                    Check(item.AccessibleName!=null&&item.AccessibleDescription!=null,"Missing palette description");
                    var first=item.Chip(0);
                    Check(first.Top>=1&&first.Left>=TextRenderer.MeasureText(item.AccessibleName,menu.Font).Width+D(InkMenuItem.LabelLeft),
                        $"Clipped preset {item.AccessibleName} {item.Bounds} {first}");
                    item.PerformClick();
                    if(choices!=null)Check(Same(design,choices[n]),"Template mismatch "+item.Text);
                    Check(ReferenceEquals(design.Marks,before.Marks)||item.Text=="My cat"||Same(before,design),"Strokes changed");
                    for(int i=0;i<5;i++){
                        var r=item.Chip(i);
                        var x=item.Bounds.X+(int)(r.X+r.Width/2);
                        var y=item.Bounds.Y+(int)(r.Y+r.Height/2);
                        Check(x>=0&&x<bmp.Width,"Swatch outside menu");
                        if(y>=0&&y<bmp.Height&&item.Placement==ToolStripItemPlacement.Main)
                            Check(chips[i].Swatch is Color expected&&bmp.GetPixel(x,y).ToArgb()==expected.ToArgb(),
                                $"{item.Text} chip {i} at {x},{y} differs from editor");
                        Check(item.AccessibleDescription!.Contains("#"+design.Ink[i].ToString("X6")),"Missing RGB");
                    }
                    if(undo.Count>depth)History(false);
                    Check(Same(before,design)&&depth==undo.Count,"Preset undo failed");
                }
            }
        }
        foreach(bool dark in new[]{false,true}){
            CatTheme.Preview(dark);
            string mode=dark?"Dark":"Light";
            Inspect(TemplateChoices(custom),"CoatPatterns"+mode,
                [custom,..Coats.All.Select(Pattern.Default),new(Coat.Tuxedo,[0x85604b,0x85604b,0x453029,0xffcf6c,0xfff9f2],[])]);
            Inspect(PaletteChoices(),"Palettes"+mode);
        }
        Blank();
        Inspect(PaletteChoices(),"PlainPalettes");
        History(false);
        Check(Same(original,design)&&!changed,"Preview left an edit behind");
        redo.Clear();UpdateDesign();CatTheme.Refresh();
        Console.WriteLine("Pattern and palette menu swatches match the editor, including custom and plain coats.");
    }
    internal void CheckFilled(Action fill,Action under){
        void Check(bool ok,string note){if(!ok)throw new InvalidOperationException(note);}
        var a=design;
        SetPaint(CoverageTest.Blue);FillParts("Head and ears",6,7,8);fill();
        Check(changed&&design.Marks.Length==3,"Grouped fill");
        Message msg=default;ProcessCmdKey(ref msg,Keys.End);
        Check(spatial&&pitch==-90,"Bottom");
        under();var frame=RenderModel();
        int belly=0;
        for(int y=0;y<frame.Height;y+=4)for(int x=0;x<frame.Width;x+=4)
            if(model.Pick(x,y,Radius,paint,out Spot point)&&point.Part==0&&point.Y< -3)belly++;
        Console.WriteLine("Underside belly picks "+belly);
        Check(belly>5,"Belly hidden");
        History(false);Check(Same(a,design),"Undo grouped fill");
        History(true);Check(design.Marks.Length==3,"Redo grouped fill");
        History(false);Check(!changed,"Fill left dirty");
        redo.Clear();UpdateDesign();Look(33.75,22);SetPaint(0xd46b3b);
    }
    internal void CheckStudioTools(string folder,Action capture){
        static void Check(bool ok,string label){if(!ok)throw new InvalidOperationException("Studio • "+label);}
        void Key(Keys keys){Message msg=default;Check(ProcessCmdKey(ref msg,keys),"Key "+keys);}
        using(var test=new Bitmap(36,36)){
            Check(PhotoSample.Extract(test,new(0,0,36,36)).Length==0,"transparent palette");
            using(var g=Graphics.FromImage(test)){
                g.FillRectangle(Brushes.White,0,0,18,36);
                g.FillRectangle(Brushes.Black,18,0,12,36);
                g.FillRectangle(Brushes.Orange,30,0,6,36);
            }
            var colors=PhotoSample.Extract(test,new(0,0,36,36));
            Check(colors.SequenceEqual(new[]{0xffffff,0,0xffa500}),"photo colors");
            Check(PhotoSample.Extract(test,new(-1,-2,38,40)).SequenceEqual(colors),"clipped photo box");
            Check(PhotoSample.Extract(test,new(38,0,1,1)).Length==0,"offscreen photo box");
        }
        var start=Snapshot();
        string file=Path.Combine(folder,"studio-draft-"+Guid.NewGuid().ToString("N")+".json");
        recoveryFile=file;
        try{
            var dab=new Spot(0,0,0,0,2,0xabcdef);
            Check(!SpaceDabs(dab,dab with{X=5})&&SpaceDabs(dab,dab with{X=6}),"dotted spacing");
            SetTip(2);TestStroke();Check(design.Marks.Length==1,"single dab");History(false);SetTip(0);
            SelectRegion(5);Stamp(0,0xabcdef);
            Check(cut==2&&design.Marks.All(m=>m.Part is 1 or 2),"region stamps");
            SelectRegion(0);SwitchLayer(true);Stamp(1,0x123456);
            int total=design.Marks.Length;
            Check(cut==2&&total==6&&ActiveMarks().All(s=>s.Part==5),"tail rings");
            SelectRegion(4);FillParts("Head",6);
            Check(design.Marks.Length==total,"locked out fill");
            capture();
            SelectRegion(3);Check(!clear.Enabled,"empty region can be cleared");
            SelectRegion(4);Check(clear.Enabled&&clear.Text=="Clear region","scoped clear button");
            FlushRecovery();
            var read=ReadRecovery(file);
            Check(read!=null&&read.Upper&&read.Cut==2&&Same(design,read.Coat),"recovery roundtrip");
            ClearLayer();Check(cut==2&&design.Marks.Length==2,"clear layer");
            History(false);Check(upper&&design.Marks.Length==total,"undo layer");
            SelectRegion(0);SwitchLayer(false);Stamp(2,0x558833);
            Check(cut==4&&design.Marks[2].Part==7&&design.Marks[4].Part==5,"insert below top");
            SwapLayers();Check(upper&&design.Marks[0].Part==5,"swap layers");
            MergeLayers();Check(!upper&&cut==8,"merge");
            History(false);Check(upper&&cut==4,"undo merge");
            History(true);Check(!upper&&cut==8,"redo merge");
            Stamp(3,0x445566);Stamp(4,0x778899);Check(design.Valid,"invalid stamp");
            File.WriteAllText(file,"");Check(ReadRecovery(file)==null,"empty draft");
            File.WriteAllBytes(file,JsonSerializer.SerializeToUtf8Bytes(new{Coat=design,Cut=cut}));
            Check(ReadRecovery(file)==null,"missing layer metadata");
            File.WriteAllText(file,"{");Check(ReadRecovery(file)==null,"partial draft");
            preserveDraft=true;ClearRecovery();
            Check(File.ReadAllText(file)=="{","unreadable draft cleared");
            FlushRecovery();
            string CopyOf(string original)=>Directory.GetFiles(folder,Path.GetFileNameWithoutExtension(original)+" *.json").Single();
            Check(File.ReadAllText(CopyOf(file))=="{"&&ReadRecovery(file)?.Cut==cut,"preserve damaged draft");
            string drawing=Path.Combine(folder,"studio-coat-"+Guid.NewGuid().ToString("N")+".json");
            var other=Pattern.Default(Coat.Tora);
            other.Save(drawing);
            Check(!SaveDesign(drawing,()=>false)&&Same(other,ReadCustom(drawing)!),"decline replacement");
            Check(SaveDesign(drawing,()=>true)&&Same(design,ReadCustom(drawing)!)&&Same(other,ReadCustom(CopyOf(drawing))!),"protect prior coat");
            Check(SaveDesign(drawing,()=>false),"unchanged design prompted");
            File.WriteAllText(drawing,"{");
            Check(!SaveDesign(drawing,()=>false)&&File.ReadAllText(drawing)=="{","damaged coat overwritten");
            File.WriteAllBytes(file,JsonSerializer.SerializeToUtf8Bytes(new Sheet(design,-1,true)));
            Check(ReadRecovery(file)==null,"bad layer index");
            File.WriteAllBytes(file,new byte[1048577]);Check(ReadRecovery(file)==null,"size limit");
            ClearRecovery();Check(!File.Exists(file),"draft removal");
            Key(Keys.W);Check(walkClock.Enabled&&!spatial&&pose==1,"start walk");
            Key(Keys.OemPeriod);Check(walkFrame==10&&!walkClock.Enabled,"pause and step");
            for(int i=0;i<27;i++)AdvanceWalk(1);
            Check(walkFrame==9,"loop frames");
            Key(Keys.Oemcomma);Check(walkFrame==8,"step backward");
            Key(Keys.W);Key(Keys.Control|Keys.Right);
            Check(!walkClock.Enabled&&cursor.HasValue,"keyboard painting pauses walk");cursor=null;
        }finally{
            preserveDraft=false;ClearRecovery();recoveryFile=null;
            undo.Clear();redo.Clear();SelectRegion(0);Pose(0);SwitchView(true);Restore(start);
        }
        Console.WriteLine("Studio layers, regions, stamps, offline palette, walk frames, recovery and invalid drafts passed.");
    }
    internal void TestEditor(){
        void Check(bool ok,string msg){if(!ok)throw new InvalidOperationException(msg);}
        void Key(Keys key){Message m=default;Check(ProcessCmdKey(ref m,key),"Unrecognized studio shortcut "+key);}
        Key(Keys.Home);Check(heading==0,"Front");
        Key(Keys.Left);Check(heading==60,"Turn left");
        Key(Keys.Right);Check(heading==0,"Turn right");
        Key(Keys.Shift|Keys.Right);Check(heading==1,"Fine rotation");
        Key(Keys.D3);Check(pose==2,"Nap");
        Key(Keys.D2);Check(pose==1,"Step");
        Key(Keys.D1);Turn(7);
        Key(Keys.Add);Check(zoom==125,"Zoom in");
        Key(Keys.D0);Check(zoom==100,"Fit");
        Key(Keys.OemCloseBrackets);Check(Radius==10,"Wide");
        Key(Keys.OemOpenBrackets);Check(Radius==5,"Mid");
        Key(Keys.M);TestStroke();
        Check(design.Marks.Length>=1&&design.Marks.All(m=>design.Marks.Contains(Opposite(m))),"Mirror painting");
        Key(Keys.M);Key(Keys.Control|Keys.Z);Check(!changed,"Undo mirror");
        Key(Keys.E);TestStroke();Check(design.Marks[0].Color==-1,"Eraser");
        Key(Keys.Control|Keys.Z);Key(Keys.I);
        var sample=ModelPoint(previous);Sample(previous);
        Check(tool==0&&paint==model.Sample(sample.X,sample.Y),"Sample");
        Key(Keys.Up);Check(pitch>22,"Orbit up");
        Key(Keys.Down);Key(Keys.V);Check(!spatial,"Exact cursor");
        Key(Keys.D4);Check(seated&&!spatial&&heading==32,"Seated back");
        Turn(2);Check(seated&&heading==34,"Turn seated");Key(Keys.D1);Check(!seated,"Stand");
        TestStroke();Check(design.Marks.Length>0,"Cursor painting");Key(Keys.Control|Keys.Z);
        Key(Keys.V);Check(spatial&&!changed,"3D view");
        Blank();Check(Plain(design)&&changed&&Text=="* "+BuildInfo.StudioTitle,"Blank");
        Key(Keys.Control|Keys.Z);Check(!changed&&Text==BuildInfo.StudioTitle,"Undo blank");
        var start=design;
        ChangeUsing(2,(o,r,s,preview)=>{
            preview!(0x2256ab);Check(Current.Ink[2]==0x2256ab&&design==start,"Live color");
            return null;
        });
        Check(Current==start&&!changed,"Cancel color");
        ChangeUsing(2,(o,r,s,preview)=>{preview!(0x2256ab);return 0x2256ab;});
        Check(Current.Ink[2]==0x2256ab&&changed,"Commit color");
        Key(Keys.Control|Keys.Z);Check(Current==start&&!changed,"Undo color");
        SetPaint(0xd46b3b);
        Console.WriteLine("Editor shortcuts, mirror, eraser, picker, blank coat and dirty state passed.");
    }
}
