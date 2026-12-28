using System.Text.Json;

internal static partial class CatLibrary
{
    internal static int Check(string scratch){
        static void Assert(bool ok,string what){if(!ok)throw new Exception("My Cats failed: "+what);}
        static void Reject(Action action){
            try{action();}catch(Exception e)when(Recoverable(e)){return;}
            throw new Exception("My Cats accepted invalid input");
        }
        string root=Directory.CreateDirectory(Path.Combine(scratch,"library-"+Guid.NewGuid().ToString("N"))).FullName;
        string app=Path.Combine(root,"Old","App"),next=Path.Combine(root,"New","App");
        var library=new Library(app).Load();
        Migrate(app,next);
        Assert(!Directory.Exists(next),"empty migration");
        var paint=Pattern.Default(Coat.Tora) with{Marks=[Spot.Whole(5,0xf0f5ee),new(0,2,12,1,3.8f,0x237957)]};
        var live=Path.Combine(root,"My cat.json");
        paint.Save(live);
        CheckSource(Coat.Custom,paint,Coat.Custom,live);
        Reject(()=>CheckSource(Coat.Tora,paint,Coat.Black,live));
        (paint with{Marks=[]}).Save(live);
        Reject(()=>CheckSource(Coat.Custom,paint,Coat.Custom,live));

        var rotations=Path.Combine(root,"Rotation");
        var rotating=new Library(rotations).Load();
        var amber=rotating.Add("Amber",paint);
        var ash=rotating.Add("Ash",paint);
        new RotationPlan(1,RotationMode.Daily,[],["AMBER","Ash"]).Save(rotations);
        var maple=amber with{Name="Maple"};
        rotating.Replace(amber,maple);
        Assert(rotating.ReloadRotation&&RotationPlan.Load(rotations)!.Saved.SequenceEqual(["Maple","Ash"]),"rename keeps rotation order");
        rotating.Replace(maple,null);
        Assert(rotating.ReloadRotation&&RotationPlan.Load(rotations)!.Saved.SequenceEqual(["Ash"]),"remove rotation pick");
        rotating.Add("Maple",paint);
        Assert(!rotating.ReloadRotation&&RotationPlan.Load(rotations)!.Saved.SequenceEqual(["Ash"]),"no inherited rotation slot");
        rotating.Replace(ash,null);
        Assert(rotating.ReloadRotation&&RotationPlan.Load(rotations) is {Mode:RotationMode.Off,Saved.Length:0},"last pick turns rotation off");
        new RotationPlan(1,RotationMode.Random,[Coat.Black],["Missing"]).Save(rotations);
        rotating.Add("Missing",paint);
        Assert(RotationPlan.Load(rotations) is {Mode:RotationMode.Random,Saved.Length:0},"stale pick and built-in rotation");

        var a=library.Add("Clementine",paint);
        var stale=new Library(app).Load();
        library.Add("Pepper",Pattern.Default(Coat.Tuxedo));
        Reject(()=>stale.Add("Stale",paint));
        Reject(()=>library.Add("clementine",paint));
        var b=a.Update(Pattern.Default(Coat.Cow)) with{Name="Poppy",Favorite=true};
        library.Replace(a,b);
        var c=b.Update(b.Versions[1].Cat);
        library.Replace(b,c);
        Assert(c.Versions.Length==3&&c.Versions[0].Number==3&&c.Versions[1].Cat.Base==Coat.Cow,"restore");
        var many=c;
        for(int i=0;i<History;i++)many=many.Update(paint);
        Assert(many.Versions.Length==History&&many.Versions[^1].Number==4,"bounded history");
        var clone=library.Add(library.Suggest("Poppy"),c.Versions[0].Cat);
        Assert(clone.Name=="Poppy (2)"&&!clone.Favorite&&clone.Versions.Length==1,"duplicate");
        library.Replace(clone,null);
        library.Add("Biscuit",Pattern.Default(Coat.Marmalade));
        library.Add("Maïa",Pattern.Default(Coat.Lavender));
        var path=Path.Combine(root,"Poppy.cat");
        Export(path,c.Name,c.Versions[0].Cat);
        string json=File.ReadAllText(path);
        var share=Import(path);
        Assert(share.Name=="Poppy"&&share.Cat.Marks.SequenceEqual(paint.Marks)&&!json.Contains("Favorite")&&!json.Contains("Versions"),"sharing");
        foreach(var bad in new[]{"", "{}",json.Replace("Poppy","../oops"),json.Replace("Poppy","bad\\u0000"),
            json.Replace("\"Format\":1","\"Format\":2"),json.Replace("\"Format\":1","\"Format\":1,\"Format\":1"),
            json.Replace("\"Format\":1","\"Format\":1,\"Command\":\"no\""),json.Replace("\"Part\":5","\"Part\":99"),
            json.Replace("\"Part\":5,",""),
            json.Replace("\"Part\":5","\"Part\":5,\"Command\":\"no\""),new string(' ',MaxShare+1)}){
            File.WriteAllText(path,bad);Reject(()=>Import(path));
        }
        Reject(()=>Export(path+".exe","Poppy",paint));
        File.WriteAllText(Path.Combine(library.Folder,"Unrelated.txt"),"omit");
        Migrate(app,next);
        var copy=new Library(next).Load();
        var top=copy.Items.Single(i=>i.Favorite);
        Assert(top.Name=="Poppy"&&top.Versions.Length==3&&top.Versions[0].Cat.Marks.SequenceEqual(paint.Marks)
            &&Directory.GetFiles(copy.Folder).Length==1,"migration");
        Reject(()=>Migrate(app,next));
        File.WriteAllText(library.FileName,"null");
        Reject(()=>Migrate(app,Path.Combine(root,"Invalid")));
        Assert(new Library(next).Load().Items.Length==4,"independent copy");
        if(File.Exists(Path.Combine(AppContext.BaseDirectory,"Draw","supports.bin"))){
            using var form=new Browser(copy,paint,"My cat",()=>{},()=>true);
            form.CheckPreview(Path.Combine(scratch,"My Cats.png"));
        }
        Console.WriteLine("My Cats passed naming, favorites, duplication, restoration, file validation, concurrent edits and update transfer.");
        return 0;
    }
}
