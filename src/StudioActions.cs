using K=System.Windows.Forms.Keys;

internal sealed partial class CoatStudio
{
    static bool Same(Pattern a,Pattern b)=>a==b||a.Base==b.Base&&a.Ink.AsSpan().SequenceEqual(b.Ink)&&a.Marks.AsSpan().SequenceEqual(b.Marks);
    static bool Plain(Pattern p)=>p.Base==Coat.Tuxedo&&p.Ink[0]==p.Ink[1];
    static void Mark(StudioButton b,bool active){
        b.Chosen=active;b.AccessibleDescription=active?"Selected":"";
        b.Invalidate();
    }
    void Tool(int n){
        tool=n;
        for(int i=0;i<3;i++)Mark(tools[i],n==i);
        swatch.Text="#"+paint.ToString("X6");
        swatch.Swatch=Hex(paint);swatch.AccessibleName="Brush color "+swatch.Text;
        swatch.Invalidate();
        for(int i=0;i<8;i++)Mark(tones[i],Colors[i]==paint);
        stage.Cursor=Cursors.Cross;stage.Invalidate();
        Guide();
    }
    void Guide(){
        status.Text=tool==2?"Click a color on the cat to load the brush.":
            zoom>100?"Middle-drag to pan. Press 0 to fit. Scroll to rotate.":
            "Drag to "+(tool==1?"erase":"paint")+(spatial?". Right-drag to orbit. Ctrl + scroll to zoom.":". Scroll to turn. Press V for the 3D model.");

    }
    void SetPaint(int rgb){paint=rgb;Tool(0);}
    void SetSize(int n){
        size=Math.Clamp(n,0,2);
        for(int i=0;i<3;i++)Mark(sizes[i],size==i);
        stage.Invalidate();
    }
    void Pose(int n){
        seated=false;pose=n;pan=default;
        for(int i=0;i<3;i++)Mark(poses[i],n==i);
        RefreshCat();
    }
    void MenuUnder(Control control,params (string name,Action run,bool selected)[] rows){
        var menu=new ContextMenuStrip{Font=Font,ShowImageMargin=false,ShowCheckMargin=true};
        foreach(var row in rows){
            var item=new ToolStripMenuItem(row.name.Replace("&","&&")){Checked=row.selected,Padding=new Padding(4,5,10,5)};
            item.Click+=(_,_)=>row.run();menu.Items.Add(item);
        }
        ShowMenu(control,menu);
    }
    void ShowMenu(Control control,ContextMenuStrip menu){
        CatTheme.Menu(menu);
        menu.Closed+=(_,_)=>{if(!IsDisposed&&IsHandleCreated)BeginInvoke(menu.Dispose);};
        menu.Show(control,0,control.Height);
    }

    // One immutable choice supplies both the swatches and the edit. Opening a
    // menu never swaps the preview, loads an atlas or changes undo history.
    void AddChoice(ContextMenuStrip menu,string name,Pattern choice,bool selected){
        var item=new InkMenuItem(name,choice,selected,DeviceDpi);
        item.Click+=(_,_)=>Edit(choice);
        menu.Items.Add(item);
    }
    ContextMenuStrip FinishChoices(ContextMenuStrip menu){
        int label=menu.Items.Cast<ToolStripItem>().Max(item=>TextRenderer.MeasureText(item.AccessibleName,Font).Width);
        int width=Math.Max(D(280),label+D(InkMenuItem.LabelLeft+InkMenuItem.ColumnWidth));
        int height=Math.Max(D(34),Font.Height+D(14));
        // WinForms measures menu items by their label and checkmark alone.
        // Reserve the column on both the dropdown and each clickable row.
        menu.SuspendLayout();
        menu.MinimumSize=new Size(width+D(2),0);
        foreach(ToolStripItem item in menu.Items){
            item.AutoSize=false;
            item.Size=new Size(width,height);
        }
        menu.ResumeLayout();
        return menu;
    }
    ContextMenuStrip NewChoices()=>new(){Font=Font,ShowImageMargin=false,ShowCheckMargin=true};
    void ChooseTemplate()=>ShowMenu(select,TemplateChoices(File.Exists(Pattern.Location)?Pattern.Load():null));
    ContextMenuStrip TemplateChoices(Pattern? custom){
        var menu=NewChoices();
        bool mine=custom!=null&&Same(design,custom);
        if(custom!=null)AddChoice(menu,"My cat",custom,mine);
        foreach(var id in Coats.All){
            var choice=Pattern.Default(id) with{Marks=design.Marks};
            AddChoice(menu,Coats.For(id).Name,choice,!mine&&!Plain(design)&&id==design.Base);
        }
        AddChoice(menu,"Plain coat",new(Coat.Tuxedo,[0x85604b,0x85604b,0x453029,0xffcf6c,0xfff9f2],design.Marks),!mine&&Plain(design));
        return FinishChoices(menu);
    }
    void Blank()=>Edit(new(Coat.Tuxedo,[0xfff2d9,0xfff2d9,0x453029,0x5fbeac,0x554656],[]));
    void Palettes()=>ShowMenu(palette,PaletteChoices());
    ContextMenuStrip PaletteChoices(){
        var menu=NewChoices();
        void Add(string name,params int[] ink){
            if(Plain(design))ink[1]=ink[0];
            AddChoice(menu,name,design with{Ink=ink},ink.AsSpan().SequenceEqual(design.Ink));
        }
        Add("Peaches & cream",0xffd2a5,0xfff3d7,0xf28360,0xa6efde,0x593735);
        Add("Blueberry milk",0x9598db,0xfaf2e7,0x524683,0xffcf74,0x312745);
        Add("Mint chocolate",0x98dab1,0x4f3638,0xefe6af,0xffcd7e,0x302433);
        Add("Rose tea",0xf2a8b7,0xffedd9,0x954251,0x97ecbe,0x58253b);
        Add("Night sky",0x363353,0xc2c1e7,0x8081cf,0x7ceac4,0xffe3c6);
        return FinishChoices(menu);
    }
    void Change(int index)=>ChangeUsing(index,CatColors.Choose);
    void ChangeUsing(int index,Func<IWin32Window,int,string,Action<int>?,int?> pick){
        Pattern Swapped(int c){
            var inks=(int[])design.Ink.Clone();inks[index]=c;
            if(index==0&&Plain(design))inks[1]=c;
            return design with{Ink=inks};
        }
        void Preview(int c){
            if(index<0){swatch.Swatch=Hex(c);swatch.Text="#"+c.ToString("X6");swatch.Invalidate();return;}
            draft=Swapped(c);RefreshInk();
        }
        int? chosen;
        try{chosen=pick(this,index<0?paint:design.Ink[index],index<0?"Brush color":Parts[index]+" color",Preview);}
        finally{
            if(draft!=null){draft=null;RefreshInk();}
            if(index<0)Tool(tool);
        }
        if(chosen is not int rgb)return;
        if(index<0)SetPaint(rgb);else Edit(Swapped(rgb));
    }
    void Remember(){
        if(undo.Count>=64){
            var recent=undo.Take(63).Reverse().ToArray();undo.Clear();
            foreach(var state in recent)undo.Push(state);
        }
        undo.Push(design);redo.Clear();
    }
    void Edit(Pattern p){
        if(Same(p,design))return;
        Remember();design=p;UpdateDesign();
    }
    internal void History(bool forward){
        var from=forward?redo:undo;if(from.Count==0)return;
        (forward?undo:redo).Push(design);design=from.Pop();UpdateDesign();
        Guide();
    }
    void UpdateDesign(bool strokesOnly=false){
        changed=!Same(saved,design);dirty.Text=ClientSize.Width>=D(900)?(changed?"Unsaved":""):"";
        Text=(changed?"* ":"")+BuildInfo.StudioTitle;
        if(!strokesOnly){
            select.Text=Plain(design)?"Plain coat":Coats.For(design.Base).Name;
            select.Preview=design.Ink.Take(Coats.Tabby(design.Base)?3:1).Select(Hex).ToArray();select.Invalidate();
            select.AccessibleName="Pattern, "+select.Text;
            for(int i=0;i<5;i++){
                bool available=i is not (1 or 2)||Coats.Tabby(design.Base);
                chips[i].Enabled=available;
                names[i].Text=available?Parts[i]:"—";
                chips[i].Swatch=Hex(design.Ink[i]);chips[i].Invalidate();
                chips[i].AccessibleName=Parts[i]+" color #"+design.Ink[i].ToString("X6");
                hints.SetToolTip(chips[i],chips[i].AccessibleName);
            }
        }
        undoBtn.Enabled=undo.Count>0;redoBtn.Enabled=redo.Count>0;
        clear.Enabled=design.Marks.Length>0;reset.Enabled=!Same(initial,design);
        RefreshInk();
    }
    void RefreshInk(){
        if(!spatial)SyncAtlas();
        RefreshCat();playground?.Change(Current);
    }
    void Commit(){
        try{
            design.Save();
            saved=design;changed=false;dirty.Text="Saved";
            if(design.Marks.Length!=0&&!design.MapOnly)PaintPlan.Start(parent,parentId);
            if(parent!=0&&ForegroundWatch.GetWindowThreadProcessId(parent,out var pid)!=0&&pid==parentId&&
                Native.PostMessageW(parent,Overlay.StudioSaved,0,0)){committed=true;Close();}
            else {Text=BuildInfo.StudioTitle;status.Text="Saved. Choose My cat from the Cat Cursor tray menu.";}
        }catch(Exception e){MessageBox.Show(this,e.Message,"Could not save My cat",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
    }

    protected override bool ProcessCmdKey(ref Message msg,K keyData){
        if(!ready||stage.Capture||rail.Capture)return base.ProcessCmdKey(ref msg,keyData);
        switch(keyData){
            case K.Control|K.Z:History(false);break;
            case K.Control|K.Shift|K.Z:case K.Control|K.Y:History(true);break;
            case K.Control|K.S:Commit();break;
            case K.F:ShowParts();break;
            case K.G:ShowViews();break;
            case K.End:Look(0,-90);break;
            case K.B:Tool(0);break;
            case K.E:Tool(1);break;
            case K.I:Tool(2);break;
            case K.C:Change(-1);break;
            case K.M:mirror.Checked=!mirror.Checked;break;
            case K.P:preview.Checked=!preview.Checked;break;
            case K.OemOpenBrackets:SetSize(size-1);break;
            case K.OemCloseBrackets:SetSize(size+1);break;
            case K.D4:SeatBack();break;
            case K.D1:case K.D2:case K.D3:Pose((int)keyData-(int)K.D1);break;
            case K.Left:case K.A:Turn(-4);break;
            case K.Right:case K.D:Turn(4);break;
            case K.Shift|K.Left:Turn(-1);break;
            case K.Shift|K.Right:Turn(1);break;
            case K.Control|K.Left:case K.Control|K.Right:case K.Control|K.Up:case K.Control|K.Down:
                stage.Focus();
                var q=cursor??new Point(stage.Width/2,stage.Height/2);
                int step=Math.Max(1,picture.Width/180);
                switch(keyData&K.KeyCode){
                    case K.Left:q.X-=step;break;case K.Right:q.X+=step;break;
                    case K.Up:q.Y-=step;break;case K.Down:q.Y+=step;break;
                }
                cursor=new Point(Math.Clamp(q.X,1,stage.Width-1),Math.Clamp(q.Y,1,stage.Height-1));
                stage.Invalidate();status.Text="Ctrl + arrows move the brush. Enter applies the tool.";break;
            case K.Enter when stage.Focused:
                previous=cursor??new Point(stage.Width/2,stage.Height/2);
                if(tool==2)Sample(previous);
                else {Stroke(previous);stroking=false;}
                break;
            case K.Home:Orbit(0,22);Zoom(100-zoom);break;
            case K.V:SwitchView(!spatial);break;
            case K.Up when spatial:Orbit(yaw,pitch+5);break;
            case K.Down when spatial:Orbit(yaw,pitch-5);break;
            case K.Add:case K.Oemplus:case K.Shift|K.Oemplus:Zoom(25);break;
            case K.Subtract:case K.OemMinus:Zoom(-25);break;
            case K.D0:case K.NumPad0:Zoom(100-zoom);break;
            case K.F1:Shortcuts();break;
            default:return base.ProcessCmdKey(ref msg,keyData);
        }
        return true;
    }
    void Shortcuts(){
        using var dialog=new Form{Text="Coat Studio shortcuts",ShowIcon=false,ShowInTaskbar=false,StartPosition=FormStartPosition.CenterParent,
            MaximizeBox=false,MinimizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog,BackColor=CatTheme.Paper,ForeColor=CatTheme.Ink,
            ClientSize=new(D(458),D(501)),Font=Font};
        dialog.HandleCreated+=(_,_)=>CatTheme.Frame(dialog);
        int y=14;
        void Row(string command,string key){
            dialog.Controls.Add(new Label{Text=command,Bounds=new(D(16),D(y),D(260),D(23))});
            dialog.Controls.Add(new Label{Text=key,Font=bold,Bounds=new(D(282),D(y),D(162),D(23))});
            y+=23;
        }
        Row("Brush, eraser, color picker","B, E, I");
        Row("Choose brush color","C");
        Row("Smaller or larger brush","[   ]");
        Row("Move brush on canvas","Ctrl + arrows");
        Row("Apply tool on canvas","Enter");
        Row("Mirror strokes","M");
        Row("Fill part, camera views","F, G");
        Row("Stand, step, nap, seated back","1, 2, 3, 4");
        Row("Rotate left or right","←  →   or   A, D");
        Row("Fine rotation","Shift + ←  →");
        Row("Tilt the 3D model","↑  or  ↓");
        Row("3D model or exact cursor","V");
        Row("Front, underside","Home, End");
        Row("Zoom in or out","+   −   or Ctrl + wheel");
        Row("Pan while zoomed in","Middle-drag");
        Row("Fit in view","0");
        Row("Desktop preview","P");
        Row("Undo or redo","Ctrl+Z, Ctrl+Y");
        Row("Save and apply","Ctrl+S");
        var ok=new StudioButton{Text="Done",Bounds=new(D(340),D(458),D(100),D(34)),Primary=true,DialogResult=DialogResult.OK};
        dialog.Controls.Add(ok);dialog.AcceptButton=dialog.CancelButton=ok;
        dialog.ShowDialog(this);
    }
}
