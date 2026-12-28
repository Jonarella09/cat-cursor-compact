// Temporary coats never replace My cat.json. Load favorites only on request.
internal static partial class CatLibrary {
    internal static (string Name,Pattern Cat)[] Favorites(){
        var saved=new Library(AppContext.BaseDirectory).Load();
        return saved.Items.Where(e=>e.Favorite).Select(e=>(e.Name,e.Versions[0].Cat)).ToArray();
    }
    internal static void ValidateBackup(string app)=>new Library(app).Load();
    internal static void SeedRestoreTest(string app){
        var l=new Library(app).Load();
        var item=l.Add("Amber",Pattern.Default(Coat.Tora));
        l.Replace(item,item.Update(Pattern.Default(Coat.Calico)) with{Favorite=true});
    }
    internal static void AssertRestored(string app){
        var item=new Library(app).Load().Items.Single();
        if(item.Name!="Amber"||!item.Favorite||item.Versions.Length!=2)throw new Exception("Favorite or version history missing");
    }
}
internal sealed class Wardrobe(Overlay window,Action<string> warn):IDisposable {
    internal Coat Default {get;private set;}
    internal PersonalityOptions Personality {get;private set;}=new();
    internal bool Rotate=>plan.Mode!=RotationMode.Off;
    readonly System.Windows.Forms.Timer timer=new();
    internal readonly ToolStripMenuItem Menu=new("Rotate cats");
    RotationPlan plan=RotationPlan.Off;
    RotationChoice? temporary;
    Pattern? displayed;
    Func<bool> enabled=()=>false;
    Action save=()=>{};
    bool active,legacy,notified,waiting;
    int revision;
    DateOnly? lastDay;
    internal void Start(bool rotate,PersonalityOptions settings,Action persist,Func<bool> running,Action configure,bool live){
        Default=window.Cat.Skin;Personality=settings;save=persist;enabled=running;active=live;
        timer.Tick+=async (_,_)=>await Switch();
        if(active){
            try{
                var saved=RotationPlan.Load(AppContext.BaseDirectory);
                legacy=saved==null&&rotate;
                plan=saved??(legacy?RotationPlan.Off with{Mode=RotationMode.Every30Minutes}:RotationPlan.Off);
                if(Rotate)Schedule(!legacy);
            }catch(Exception){warn("Rotation is off. Check Rotation.json in the App folder.");}
        }
        Menu.DropDownItems.Add("Choose rotation…");
        Menu.DropDownOpening+=(_,_)=>{
            while(Menu.DropDownItems.Count>0){var old=Menu.DropDownItems[0];Menu.DropDownItems.RemoveAt(0);old.Dispose();}
            Menu.DropDownItems.Add("Choose rotation…",null,(_,_)=>configure());
            Menu.DropDownItems.Add("Return to my coat",null,(_,_)=>Manual(null)).Enabled=temporary!=null;
            Menu.DropDownItems.Add(new ToolStripSeparator());
            try{
                var choices=CatLibrary.Favorites();
                if(choices.Length==0)Menu.DropDownItems.Add("Star a design in My cats").Enabled=false;
                foreach(var item in choices){
                    var select=new ToolStripMenuItem(item.Name.Replace("&","&&")){Checked=item.Name==temporary?.Name};
                    select.Click+=(_,_)=>Manual(new(Coat.Custom,item.Name,item.Cat));Menu.DropDownItems.Add(select);
                }
            }catch(Exception){Menu.DropDownItems.Add("Check your library in My cats").Enabled=false;}
            CatTheme.Menu(Menu.DropDown);
        };
    }
    internal int Reload(){
        if(!active)return 0;
        try{
            var next=RotationPlan.Load(AppContext.BaseDirectory);
            if(next==null)return 0;
            revision++;timer.Stop();plan=next;legacy=notified=false;lastDay=null;
            waiting=false;
            if(Rotate){
                // Never reapply a removed cat when leaving an app override.
                if(temporary!=null&&!plan.Includes(temporary))Show(null);
                Schedule(true);
            }else Show(null);
            save();return 1;
        }catch(Exception){warn("Couldn’t reload Rotation.json. Check the rotation settings.");return 0;}
    }
    // The timer is dormant when off. Daily checks compare local dates, including after sleep or a timezone change.
    void Schedule(bool immediate=false,bool retry=false){
        timer.Stop();
        if(!active||!Rotate)return;
        timer.Interval=immediate?1:retry||plan.Mode==RotationMode.Daily?60000:60000*plan.DelayMinutes(Random.Shared);
        timer.Start();
    }
    bool Available()=>enabled()&&!window.IsLocked&&window.Profile.Skin==null;
    internal void ResumePending(){
        if(active&&Rotate&&waiting&&Available()){
            waiting=false;Schedule(true);
        }
    }
    async Task Switch(){
        timer.Stop();
        if(!active||!Rotate)return;
        var today=DateOnly.FromDateTime(DateTime.Now);
        if(plan.Mode==RotationMode.Daily&&lastDay==today){Schedule();return;}
        if(!Available()){waiting=true;return;}
        int request=revision;
        var snapshot=plan;bool starred=legacy;
        bool retry=false;
        try{
            var pool=await Task.Run(()=>snapshot.Choices(AppContext.BaseDirectory,starred));
            if(!active||request!=revision)return;
            if(!Available()){waiting=true;return;}
            var choice=plan.Choose(pool,temporary?.Skin??Default,temporary?.Name,today,Random.Shared);
            if(Show(choice)&&choice!=null)lastDay=today;
            else retry=true;
            if(choice==null&&!legacy&&!notified)warn("Choose cats to rotate. The selected designs are no longer in My cats.");
            notified=choice==null;
        }catch(Exception){
            if(active&&request==revision&&!notified){notified=true;warn("Check your saved designs in My cats. Rotation will try again later.");}
        }finally{if(active&&request==revision&&!waiting)Schedule(retry:retry);}
    }
    bool Show(RotationChoice? choice,bool force=false){
        var previous=temporary;temporary=choice;
        if(Apply(force))return true;
        temporary=previous;return false;
    }
    void Manual(RotationChoice? choice){
        if(Show(choice))ResetTimer();
    }
    void ResetTimer(){
        revision++;waiting=false;lastDay=DateOnly.FromDateTime(DateTime.Now);Schedule();
    }
    internal void SetPersonality(PersonalityOptions next){Personality=next;Apply();}
    internal bool Select(Coat value){
        var previous=Default;Default=value;
        if(Show(null,true)){ResetTimer();return true;}
        Default=previous;return false;
    }
    internal bool Apply(bool force=false){
        var p=window.Profile;
        window.Behavior=p.Style is int i?Personality with{Style=i}:Personality;
        Pattern? design=p.Skin==null?temporary?.Design:null;
        var coat=p.Skin??temporary?.Skin??Default;
        if(!force&&window.Cat.Skin==coat&&ReferenceEquals(displayed,design))return true;
        try{
            window.Cat.SetCoat(coat,design);displayed=design;
            window.RefreshAppearance();return true;
        }catch(Exception e){warn("Couldn’t apply this coat. "+e.Message);return false;}
    }
    public void Dispose(){active=false;revision++;timer.Dispose();}
}
