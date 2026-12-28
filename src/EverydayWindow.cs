using T=CatTheme;

// Construct this dialog only inside the separate settings process.
internal sealed class EverydayWindow:Form {
    readonly Func<int,int,int> call;
    readonly CanvasPanel body=new(){AutoScroll=true};
    readonly DeskButton[] styles=new DeskButton[7];
    readonly List<OptionRow> toggles=[];
    readonly TuningRail[] levels=new TuningRail[3];
    readonly Label tip;
    readonly System.Windows.Forms.Timer feedback=new(){Interval=140};
    readonly TextBox sample=new(){PlaceholderText="Type a few letters",MaxLength=96,BorderStyle=BorderStyle.None,
        AccessibleName="Test typing paws. Clears when you leave.",ShortcutsEnabled=false};
    void CheckEdits(Label status){
        int code=call(38,0)-1;
        status.ForeColor=code==7?T.Accent:T.Muted;
        status.Text=code switch{
            0=>"Ready. Keep the mouse still and type.",
            1=>"Resume the cat or check App rules.",
            2=>"Turn off Hide while typing first.",
            3=>"Turn off Reduce motion first.",
            4=>"Turn off Precision mode first.",
            5=>"Turn on Typing paws first.",
            6=>"Edit detected. Waiting for the cat.",
            7=>"Paws tapping!",
            _=>"Can’t reach the running cursor."
        };
    }
    readonly DeskButton destination;
    static readonly string[] routes=["Nearest lower corner","Top left corner","Top right corner","Bottom left corner",
        "Bottom right corner","Left edge","Right edge","Top edge","Above the taskbar","Bottom edge","Random route"];
    void ChooseRoute(int i){
        personality=personality with{Area=(RoamArea)i};
        ShowRoute();SendBehavior();
    }
    void ShowRoute(){
        destination.Text=routes[(int)personality.Area];
        destination.AccessibleName="Walking route, "+destination.Text;
        destination.Invalidate();
    }
    void PickRoute(){
        var menu=new ContextMenuStrip{Font=Font};
        for(int i=0;i<routes.Length;i++){
            int k=i;
            if(i is 5 or 10)menu.Items.Add(new ToolStripSeparator());
            var item=new ToolStripMenuItem(routes[i]){Checked=i==(int)personality.Area,Padding=new(6,4,12,4)};
            item.Click+=(_,_)=>ChooseRoute(k);menu.Items.Add(item);
        }
        T.Menu(menu);
        menu.Closed+=(_,_)=>{if(IsHandleCreated&&!IsDisposed)BeginInvoke(menu.Dispose);else menu.Dispose();};
        menu.Show(destination,new Point(0,destination.Height));
    }
    readonly OptionRow pauseWalks=new("Pause walks in full screen","Keep following the pointer instead.");
    readonly string[] notes=[
        "Keep the familiar walk and occasional reactions.",
        "Add energy to movement and wake up ready to play.",
        "Take things slowly and settle down sooner.",
        "Glance around and follow each change of direction.",
        "Move gently and react less often.",
        "Mix lively turns with unexpected little reactions.",
        "Drag a slider or enter a number from 0 to 100."];
    PersonalityOptions personality;
    int flags;
    bool loading;
    readonly Font heading=new("Segoe UI",15,FontStyle.Bold);
    internal EverydayWindow(Func<int,int,int> query){
        call=query;Text="Behavior and typing";FormBorderStyle=FormBorderStyle.FixedDialog;
        StartPosition=FormStartPosition.CenterParent;MinimizeBox=MaximizeBox=ShowInTaskbar=false;KeyPreview=true;
        Font=new Font("Segoe UI",10);BackColor=body.BackColor=T.Paper;ForeColor=T.Ink;
        AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
        ClientSize=new Size(716,Math.Min(789,Math.Max(375,Screen.FromPoint(Cursor.Position).WorkingArea.Height*96/DeviceDpi-104)));
        body.Dock=DockStyle.Fill;Controls.Add(body);
        T.Frame(this);
        personality=PersonalityOptions.Unpack(Math.Max(0,query(35,0)-1));
        flags=Math.Max(0,query(31,0)-1);
        Label Say(string text,int x,int y,int w,bool title=false){
            var label=new Label{Text=text,ForeColor=title?T.Ink:T.Muted,Font=title?heading:Font,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
            label.SetBounds(x,y,w,title?34:25);body.Controls.Add(label);return label;
        }
        Say("Choose a personality",22,12,425,true);
        var undo=new DeskButton("Restore defaults",ResetChoices){Quiet=true};undo.SetBounds(504,11,174,38);body.Controls.Add(undo);
        for(int i=0;i<styles.Length;i++){
            int index=i;
            var option=new DeskButton(PersonalityOptions.Names[i],()=>ChangeStyle(index)){Segment=true};
            option.SetBounds(21+i*94,56,93,40);styles[i]=option;body.Controls.Add(option);
        }
        tip=Say("",24,101,652);
        for(int i=0;i<3;i++){
            int k=i;
            string title=new[]{"Energy","Curiosity","Affection"}[i];
            Say(title,23+222*i,126,180);
            var n=levels[i]=new TuningRail(title,0,100);
            n.SetBounds(12+222*i,151,218,37);body.Controls.Add(n);
            n.ValueChanged+=(_,_)=>{
                if(loading)return;
                if(personality.Style!=6){
                    personality=personality with{Style=6,Energy=levels[0].Value,Curiosity=levels[1].Value,Affection=levels[2].Value};
                    SelectStyle();
                }
                int value=n.Value;
                personality=k switch{0=>personality with{Energy=value},1=>personality with{Curiosity=value},_=>personality with{Affection=value}};
                SendBehavior();
            };
        }
        void Add(string text,string detail,int x,int y,int w,int bit){
            var row=new OptionRow(text,detail);row.SetBounds(x,y,w,61);
            row.CheckedChanged+=(_,_)=>{
                if(loading)return;
                if(bit==-1){
                    personality=personality with{Companion=row.Checked};
                    RefreshAvailability();SendBehavior();return;
                }
                if(bit==-2){call(33,0);RefreshAvailability();return;}
                int next=bit==16?CatCenter.HotkeyFlags(flags,row.Checked):(row.Checked!=(bit==32))?flags|bit:flags&~bit;
                if(call(32,next)!=next+1){
                    loading=true;row.Checked=!row.Checked;loading=false;
                    MessageBox.Show(this,"Windows couldn’t apply this change. Another app may use the shortcut.","Try again");return;
                }
                flags=next;RefreshAvailability();
            };
            body.Controls.Add(row);toggles.Add(row);
        }
        Add("Explore when idle","Walk after seven quiet seconds. Move the pointer to call your cat back.",23,204,652,-1);
        toggles[0].Standalone=true;
        Say("Walking route",23,271,315);
        destination=new DeskButton("",PickRoute){EndGlyph="\ue70d"};
        destination.SetBounds(21,295,324,42);body.Controls.Add(destination);
        pauseWalks.Standalone=true;
        pauseWalks.SetBounds(355,274,320,61);body.Controls.Add(pauseWalks);
        pauseWalks.CheckedChanged+=(_,_)=>{
            if(loading)return;
            personality=personality with{PauseInFullscreen=pauseWalks.Checked};SendBehavior();
        };
        Say("Use App rules to hide your cat in full screen.",23,338,655);
        Say("While you work",22,373,440,true);
        Add("Reduce motion","Skip rolls, tricks and surprises.",23,530,320,1);
        Add("Hide while typing","Move the mouse to bring your cat back.",23,413,320,2);
        Add("Shrink over text and edges","Use the menu size for these pointers.",23,591,320,4);
        Add("Save power on battery","Limit movement to 60 Hz on battery.",355,591,320,8);
        Add("Precision mode","Keep your cat at 24% or smaller.",355,530,320,-2);
        Add("Keyboard shortcuts","Control the cat from any app.",23,661,320,16);
        Add("Typing paws","Tap along in supported text fields.",355,413,320,32);
        toggles[2].Standalone=toggles[7].Standalone=true;
        toggles[1].StartGroup=toggles[5].StartGroup=true;
        var test=new CanvasPanel{BackColor=T.Paper};
        Say("Try typing",34,488,91);
        test.SetBounds(123,482,220,40);
        test.Paint+=(_,e)=>{
            e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Desk.Box(e.Graphics,Rectangle.Inflate(test.ClientRectangle,-2,-2),T.Panel,test.U(9),sample.Focused?T.Accent:T.Line,sample.Focused?2:1);
        };
        sample.SetBounds(14,10,191,22);sample.BackColor=T.Panel;sample.ForeColor=T.Ink;
        test.Controls.Add(sample);body.Controls.Add(test);
        const string note="Text clears when you leave this field.";
        var status=Say(note,363,488,319);
        sample.Enter+=(_,_)=>{test.Invalidate();CheckEdits(status);feedback.Start();};
        feedback.Tick+=(_,_)=>CheckEdits(status);
        sample.Leave+=(_,_)=>{feedback.Stop();sample.Clear();status.Text=note;status.ForeColor=T.Muted;test.Invalidate();};
        toggles[3].EndGroup=toggles[4].EndGroup=true;
        toggles[6].Standalone=true;
        Say("Ctrl + Alt + F8     Toggle precision",363,666,313);
        Say("Ctrl + Alt + F9     Pause or resume",363,691,313);
        Say("Changes save automatically.",23,740,445);
        var done=new DeskButton("Done",Close){Primary=true};done.SetBounds(524,730,154,44);body.Controls.Add(done);
        AcceptButton=done;body.AutoScrollMinSize=new Size(0,786);
        int order=0;
        foreach(var c in body.Controls.Cast<Control>().OrderBy(c=>c.Top/8).ThenBy(c=>c.Left))c.TabIndex=order++;
        LoadState();
    }
    void ChangeStyle(int index){personality=personality with{Style=index};SendBehavior();LoadState();}
    void RefreshAvailability(){
        bool precision=toggles[5].Checked;
        string paused=(flags&2)!=0?"Turn off Hide while typing to use taps.":
                      (flags&1)!=0?"Reduce motion pauses taps.":
                      precision?"Precision mode pauses taps.":"";
        var paws=toggles[7];
        paws.Enabled=paused.Length==0;
        paws.Explain(paws.Enabled?"Tap along in supported text fields.":paused);
        toggles[0].Explain((flags&1)!=0?"Reduce motion pauses walks.":precision?"Precision mode pauses walks.":
            "Walk after seven quiet seconds. Move the pointer to call your cat back.");
        destination.Enabled=pauseWalks.Enabled=personality.Companion&&!precision&&(flags&1)==0;
    }
    void SelectStyle(){
        for(int i=0;i<styles.Length;i++){
            var style=styles[i];style.Selected=personality.Style==i;
            style.AccessibleDescription=(style.Selected?"Selected. ":"")+notes[i];style.Invalidate();
        }
        tip.Text=notes[personality.Style]+(personality.Style==6?"":" Adjust a slider to customize.");
    }
    void SendBehavior()=>call(36,personality.Pack);
    void ResetChoices(){
        flags=0;call(32,0);if(call(34,0)==2)call(33,0);
        personality=PersonalityOptions.Unpack(0);SendBehavior();LoadState();
    }
    void LoadState(){
        loading=true;
        SelectStyle();ShowRoute();pauseWalks.Checked=personality.PauseInFullscreen;
        var traits=personality.Traits;
        int[] values=[(int)Math.Round(100*traits.Energy),(int)Math.Round(100*traits.Curiosity),(int)Math.Round(100*traits.Affection)];
        for(int i=0;i<3;i++)levels[i].Value=values[i];
        int[] bits=[-1,1,2,4,8,-2,16,32];
        for(int i=0;i<bits.Length;i++)toggles[i].Checked=bits[i] switch{-1=>personality.Companion,-2=>call(34,0)==2,32=>(flags&32)==0,_=>(flags&bits[i])!=0};
        loading=false;RefreshAvailability();
    }
    protected override bool ProcessCmdKey(ref Message m,Keys key){
        if(key==Keys.Escape){Close();return true;}
        return base.ProcessCmdKey(ref m,key);
    }
    protected override void Dispose(bool disposing){if(disposing)feedback.Dispose();base.Dispose(disposing);if(disposing)heading.Dispose();}
    internal static int Check(string path){
        Directory.CreateDirectory(path);int opts=0,behavior=0,precision=1;
        int Query(int op,int arg)=>op switch{31=>opts+1,32=>(opts=arg)+1,33=>precision=3-precision,34=>precision,35=>behavior+1,36=>(behavior=arg)+1,_=>0};
        foreach(bool dark in new[]{false,true}){
            T.Preview(dark);using var dialog=new EverydayWindow(Query){Opacity=0};dialog.Show();
            if(dialog.destination.Enabled||dialog.pauseWalks.Enabled||routes.Length!=Enum.GetValues<RoamArea>().Length)
                throw new Exception("Walk options should be disabled initially");
            if(!dialog.toggles[7].Checked)throw new Exception("Missing typing preference");
            dialog.toggles[7].Checked=false;if(opts!=32)throw new Exception("Typing preference lost");
            dialog.toggles[7].Checked=true;
            dialog.ChangeStyle(6);dialog.levels[2].Value=80;dialog.toggles[0].Checked=true;dialog.toggles[2].Checked=true;
            if(opts!=2||!PersonalityOptions.Unpack(behavior).Companion||PersonalityOptions.Unpack(behavior).Affection!=80)throw new Exception("Behavior state");
            if(!dialog.destination.Enabled||!dialog.pauseWalks.Enabled)throw new Exception("Missing walk controls");
            if(dialog.toggles[7].Enabled||!dialog.toggles[7].Checked)throw new Exception("Hidden tap state");
            int oldOpts=opts;
            dialog.toggles[6].Checked=true;
            if(opts!=(oldOpts|16))throw new Exception("Keyboard option changed other flags");
            dialog.toggles[6].Checked=false;
            if(opts!=oldOpts)throw new Exception("Restore keyboard option");
            dialog.ChooseRoute((int)RoamArea.Random);
            dialog.pauseWalks.Checked=false;
            dialog.toggles[0].Checked=false;dialog.toggles[0].Checked=true;
            if(PersonalityOptions.Unpack(behavior) is not { Area:RoamArea.Random, PauseInFullscreen:false, Companion:true, Affection:80 })
                throw new Exception("Walk preferences did not survive a toggle");
            dialog.pauseWalks.Checked=true;
            using var bmp=new Bitmap(dialog.body.Width,dialog.body.Height);dialog.body.DrawToBitmap(bmp,dialog.body.ClientRectangle);
            bmp.Save(Path.Combine(path,dark?"Behavior-dark.png":"Behavior-light.png"));
            dialog.toggles[2].Checked=false;
            if(!dialog.toggles[7].Enabled||!dialog.toggles[7].Checked)throw new Exception("Typing state lost");
            dialog.toggles[1].Checked=true;
            if(dialog.toggles[7].Enabled||dialog.destination.Enabled)throw new Exception("Reduced motion");
            dialog.ChangeStyle(3);dialog.levels[0].Value=84;
            if(PersonalityOptions.Unpack(behavior) is not {Style:6,Energy:84,Curiosity:99})throw new Exception("Custom values");
            dialog.ResetChoices();if(opts!=0||precision!=1||behavior!=0||dialog.destination.Enabled||dialog.destination.Text!=routes[0])throw new Exception("Default settings");
        }
        return 0;
    }
}
