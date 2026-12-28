internal static class RotationTests {
    internal static int Run(string path){
        Directory.CreateDirectory(path);
        string Fixture(){
            var folder=Path.Combine(path,"rotation-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);return folder;
        }
        var app=Fixture();var migrated=Fixture();
        void Check(bool ok,string label){if(!ok)throw new Exception("Rotation failed: "+label);}
        Check(RotationPlan.Load(app)==null,"missing settings");
        CatLibrary.SeedRestoreTest(app);
        var plan=new RotationPlan(1,RotationMode.Random,[Coat.Black,Coat.Tora],["missing","AMBER"]);
        plan.Save(app);RotationPlan.Migrate(app,migrated);
        var restored=RotationPlan.Load(migrated)!;
        var pool=restored.Choices(app);var random=new Random(114);
        var today=new DateOnly(2026,12,31);
        Check(pool.Length==3&&pool[2].Name=="Amber"&&pool[2].Design?.Base==Coat.Calico,"mixed pool and latest saved version");
        Check(pool.All(plan.Includes)&&!plan.Includes(new(Coat.Snowdrop))&&!plan.Includes(new(Coat.Custom,"Not selected")),"selection changes while paused");
        var daily=plan with{Mode=RotationMode.Daily};
        var fixedTime=plan with{Mode=RotationMode.Every30Minutes};
        var first=daily.Choose(pool,Coat.Black,null,today,random)!;
        Check(daily.Choose(pool,first.Skin,first.Name,today,random)==first&&
            daily.Choose(pool,first.Skin,first.Name,today.AddDays(1),random)!=first,"local day");
        Check(fixedTime.DelayMinutes(random)==30&&fixedTime.Choose(pool,Coat.Custom,"Amber",today,random)==pool[0],"30 minute cycle");
        Check(RotationPlan.Off.Choose(pool,Coat.Black,null,today,random)==null&&plan.Choose([],Coat.Black,null,today,random)==null,"off and stale pool");
        var intervals=new HashSet<int>();var visited=new HashSet<Coat>();
        var current=pool[0];
        for(int i=0;i<200;i++){
            var next=plan.Choose(pool,current.Skin,current.Name,today,random)!;
            Check(next!=current,"immediate repeat");visited.Add(next.Skin);current=next;
            intervals.Add(plan.DelayMinutes(random));
        }
        Check(intervals.Count>1&&intervals.All(i=>i>=20&&i<=90)&&visited.Count==3,"random timing and membership");
        foreach(var invalid in new[]{plan with{BuiltIns=[Coat.Custom]},plan with{Saved=["../x"]},plan with{Saved=["Amber","AMBER"]},plan with{Mode=(RotationMode)9}}){
            try{invalid.Save(app);throw new Exception("Accepted invalid rotation");}catch(InvalidDataException){}
        }
        RotationPlan.Off.Save(app);
        int reloads=0;
        foreach(bool dark in new[]{false,true}){
            CatTheme.Preview(dark);
            using var dialog=new RotationWindow((op,arg)=>{Check(op==RotationPlan.Reload,"reload command");reloads++;return 1;},app){Opacity=0};
            dialog.Show();
            dialog.CheckSelection();
            using var bitmap=new Bitmap(dialog.Width,dialog.Height);
            dialog.DrawToBitmap(bitmap,new Rectangle(Point.Empty,dialog.Size));
            bitmap.Save(Path.Combine(path,dark?"Rotation-dark.png":"Rotation-light.png"));
        }
        var saved=RotationPlan.Load(app)!;
        Check(reloads==2&&saved.Mode==RotationMode.Daily&&saved.BuiltIns.SequenceEqual([Coat.Tora])&&saved.Saved.SequenceEqual(["Amber"]),"settings round trip");
        CatLibrary.AssertRestored(app);
        Check(!File.Exists(Path.Combine(app,"My cat.json")),"default preserved");
        Console.WriteLine("Rotation passed mixed selections, migration, validation, skipped names, daily stability, timing, repeat avoidance and saved settings.");
        return 0;
    }
}
