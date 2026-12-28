using System.Text.Json;

internal sealed partial class CoatStudio
{
    readonly StudioButton layers,regions,stamps,photo,walk,tipStyle;
    int tip;
    static readonly string[] TipNames=["Round brush","Dotted line","Single dab"];
    void ChooseTip()=>MenuUnder(tipStyle,TipNames.Select((name,i)=>
        (name,(Action)(()=>SetTip(i)),i==tip)).ToArray());
    void SetTip(int index){
        tip=index;tipStyle.Text=TipNames[index];tipStyle.AccessibleName=tipStyle.Text+" • Choose a brush style";
        Mark(tipStyle,index!=0);
        if(tool==2)Tool(0);
    }
    static bool SpaceDabs(Spot last,Spot next){
        if(last.Part!=next.Part)return true;
        float dx=last.X-next.X,dy=last.Y-next.Y,dz=last.Z-next.Z;
        return dx*dx+dy*dy+dz*dz>=next.Radius*next.Radius*9;
    }
    // The desktop renderer consumes marks in order. Keep the split only in
    // the editor and recovery snapshot. No conversion on export or apply.
    sealed record Sheet(Pattern Coat,int Cut,bool Upper);
    int cut;
    bool upper;
    Sheet Snapshot()=>new(design,cut,upper);
    void Restore(Sheet state){
        (design,cut,upper)=(state.Coat,state.Cut,state.Upper);
        UpdateDesign();
    }
    Spot[] ActiveMarks()=>upper?design.Marks[cut..]:design.Marks[..cut];
    void ReplaceLayer(Spot[] marks){
        var old=design.Marks;
        if((upper?cut:old.Length-cut)+marks.Length>Pattern.Limit){NoRoom();return;}
        Spot[] combined=upper?[..old.AsSpan(0,cut),..marks]:[..marks,..old.AsSpan(cut)];
        if(combined.AsSpan().SequenceEqual(old))return;
        Remember();
        if(!upper)cut=marks.Length;
        design=design with{Marks=combined};UpdateDesign(true);
    }
    void AddSpots(List<Spot> spots){
        var old=design.Marks;
        Spot[] next=upper||cut==old.Length?[..old,..spots]:[..old.AsSpan(0,cut),..spots,..old.AsSpan(cut)];
        if(!upper)cut+=spots.Count;
        design=design with{Marks=next};UpdateDesign(true);
    }
    void NoRoom()=>status.Text="Undo or clear some marks to free space.";
    void ClearLayer()=>ReplaceLayer(ActiveMarks().Where(m=>!Allowed(m.Part)).ToArray());
    void SwitchLayer(bool top){upper=top;RefreshLayers();Guide();QueueRecovery();}
    void SwapLayers(){
        if(design.Marks.Length==0)return;
        Remember();
        design=design with{Marks=[..design.Marks.AsSpan(cut),..design.Marks.AsSpan(0,cut)]};
        cut=design.Marks.Length-cut;upper=!upper;UpdateDesign(true);
    }
    void MergeLayers(){
        if(cut==design.Marks.Length)return;
        Remember();cut=design.Marks.Length;upper=false;UpdateDesign(true);
    }
    void RefreshLayers(){
        layers.Text=upper?"Top layer":"Base layer";
        layers.AccessibleName=layers.Text+" • Choose layers";
        regions.Text=RegionNames[region];
        regions.AccessibleName="Paint region • "+regions.Text;
        clear.Enabled=region==0?(upper?design.Marks.Length-cut:cut)>0:
            Array.FindIndex(design.Marks,upper?cut:0,upper?design.Marks.Length-cut:cut,m=>Allowed(m.Part))>=0;
        clear.Text=region==0?"Clear layer":"Clear region";
        clear.AccessibleName=region==0?"Clear "+layers.Text:"Clear "+regions.Text+" on "+layers.Text;
        hints.SetToolTip(clear,clear.AccessibleName+"   ·   Ctrl+Z to undo");
        hints.SetToolTip(layers,$"Edit layers   L\nBase {cut} · Top {design.Marks.Length-cut} · {Pattern.Limit-design.Marks.Length} marks left\nSave and apply combines both layers.");
    }
    void ShowLayers(){
        var scope=region==0?"this layer":RegionNames[region].ToLowerInvariant()+" on this layer";
        MenuUnder(layers,
            ($"Paint on top   ·   {design.Marks.Length-cut}",()=>SwitchLayer(true),upper),
            ($"Paint on base   ·   {cut}",()=>SwitchLayer(false),!upper),
            ("Swap layers",SwapLayers,false),("Merge into base",MergeLayers,false),
            ("Recolor "+scope,()=>ReplaceLayer(ActiveMarks().Select(m=>Allowed(m.Part)&&m.Color>=0?m with{Color=paint}:m).ToArray()),false),
            ("Clear "+scope,ClearLayer,false),
            ("Clear both layers",()=>Edit(design with{Marks=[]}),false));
    }
    static readonly string[] RegionNames=["All parts","Body","Head","Ears","Tail","Front legs","Back legs","All legs","Head + ears"];
    static readonly int[][] Regions=[[0,1,2,3,4,5,6,7,8],[0],[6],[7,8],[5],[1,2],[3,4],[1,2,3,4],[6,7,8]];
    int region;
    bool Allowed(int part)=>region==0||Regions[region].Contains(part);
    void ChooseRegion()=>MenuUnder(regions,RegionNames.Select((label,index)=>
        (label,(Action)(()=>SelectRegion(index)),index==region)).ToArray());
    void SelectRegion(int index){
        region=index;RefreshLayers();Guide();
        Mark(regions,index!=0);
    }
    void ShowStamps()=>MenuUnder(stamps,
        ("Add four socks",()=>Stamp(0,paint),false),("Ring the tail",()=>Stamp(1,paint),false),
        ("Tip both ears",()=>Stamp(2,paint),false),("Add a forehead blaze",()=>Stamp(3,paint),false),
        ("Add side spots",()=>Stamp(4,paint),false));
    void Stamp(int style,int color){
        var marks=new List<Spot>();
        void Dab(int part,float y,float radius,float x=0,float z=0){
            if(Allowed(part))marks.Add(new Spot(part,x,y,z,radius,color));
        }
        switch(style){
            case 0:for(int i=1;i<=4;i++)Dab(i,26,8);break;
            case 1:for(int y=13;y<55;y+=12)Dab(5,y,3);break;
            case 2:Dab(7,24,6);Dab(8,24,6);break;
            case 3:for(int y=1;y<=16;y+=3)Dab(6,y,5,0,MathF.Sqrt(400-y*y));break;
            case 4:foreach(int x in new[]{-15,15}){Dab(0,4,8,x,-9);Dab(0,1,5,x,7);}break;
        }
        if(marks.Count==0){status.Text="Choose All parts or select the matching region.";return;}
        if(design.Marks.Length+marks.Count>Pattern.Limit){NoRoom();return;}
        Remember();AddSpots(marks);
        status.Text="Added a stamp. Press Ctrl + Z to undo.";
    }

    readonly System.Windows.Forms.Timer walkClock=new(){Interval=65};
    int walkFrame=9;
    void StopWalk(){
        walkClock.Stop();walk.Text="Play walk";walk.AccessibleName="Play walk   W";
    }
    void ToggleWalk(){
        if(walkClock.Enabled){StopWalk();return;}
        if(spatial||seated||pose!=1)AdvanceWalk(0);
        walkClock.Start();walk.Text="Pause";walk.AccessibleName="Pause walk   W";
    }
    void AdvanceWalk(int jump){
        if(stage.Capture||rail.Capture)return;
        if(spatial)SwitchView(false);
        seated=false;pose=1;
        for(int i=0;i<3;i++)Mark(poses[i],i==1);
        walkFrame=(walkFrame+jump+28)%28;
        RefreshCat();
        status.Text=$"Walk {walkFrame+1} / 28   ·   Press , or . to step.";
    }
    readonly System.Windows.Forms.Timer recoveryClock=new(){Interval=750};
    string? recoveryFile;
    bool preserveDraft;
    // A missing layer index or toggle must not silently become 0 / false.
    static readonly JsonSerializerOptions StudioJson=new(){RespectRequiredConstructorParameters=true};
    static Sheet? ReadRecovery(string file){
        try{
            using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(stream.Length is <=0 or >1048576)return null;
            var s=JsonSerializer.Deserialize<Sheet>(stream,StudioJson);
            return s?.Coat?.Valid==true&&(uint)s.Cut<=s.Coat.Marks.Length?s:null;
        }catch(Exception ex)when(ex is IOException or JsonException or UnauthorizedAccessException){return null;}
    }
    void OpenRecovery(){
        var file=Path.Combine(AppContext.BaseDirectory,"Studio draft.json");
        if(!File.Exists(file)){recoveryFile=file;return;}
        var sheet=ReadRecovery(file);
        if(sheet==null){
            // Keep an unreadable file in place until a new draft is ready.
            preserveDraft=true;recoveryFile=file;
            status.Text="Couldn’t read the draft. Your next edit will keep a copy in App.";
            return;
        }
        if(Same(sheet.Coat,saved)){recoveryFile=file;ClearRecovery();return;}
        var answer=MessageBox.Show(this,
            "Recover your unsaved coat?\n\nYes opens the draft. No discards it. Cancel closes Studio and keeps the draft for later.",
            "Coat Studio",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);
        if(answer==DialogResult.Cancel){Close();return;}
        recoveryFile=file;
        if(answer==DialogResult.Yes){
            Remember();Restore(sheet);status.Text="Recovered a draft. Save and apply to keep it.";
        }else ClearRecovery();
    }
    void QueueRecovery(){
        if(recoveryFile==null)return;
        if(!changed){ClearRecovery();return;}
        if(!recoveryClock.Enabled)recoveryClock.Start();
    }
    void FlushRecovery(){
        recoveryClock.Stop();
        if(recoveryFile==null||!changed)return;
        string temp=recoveryFile+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            try{
                File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(Snapshot()));
                if(preserveDraft&&File.Exists(recoveryFile)){
                    // Rename in place, even when the rejected file was too large.
                    File.Move(recoveryFile,BackupName(recoveryFile));
                    preserveDraft=false;
                }
                File.Move(temp,recoveryFile,true);
                preserveDraft=false;
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){
            status.Text="Couldn’t autosave the draft. Use Save and apply.";
        }
    }
    void ClearRecovery(){
        recoveryClock.Stop();
        if(recoveryFile==null||preserveDraft)return;
        try{File.Delete(recoveryFile);}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){
            status.Text="Couldn’t remove the local draft.";
        }
    }
}
