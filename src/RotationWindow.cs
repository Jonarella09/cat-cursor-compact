using System.Drawing.Drawing2D;
using T=CatTheme;

// Only constructed in the settings process. The overlay receives a scalar reload request after an atomic save.
internal sealed class RotationWindow:Form {
    readonly Font heading=new("Segoe UI",16,FontStyle.Bold),subhead=new("Segoe UI",11,FontStyle.Bold),listFace=new("Segoe UI",11);
    readonly Label note=new(),count=new();
    readonly Func<int,int,int> call;
    readonly string root;
    readonly ModeOption[] modes=new ModeOption[4];
    RotationMode mode;
    readonly CatList built=new(),saved=new();
    readonly DeskButton apply;
    readonly string[] names;
    static readonly string[] hints=[
        "Keep your usual coat and save your picks for next time.",
        "Pick a different cat every 20 to 90 minutes when two or more are selected.",
        "Switch at local midnight. Keep the same cat after a restart.",
        "Cycle through the selected cats in order, starting with the built-in coats."];
    internal RotationWindow(Func<int,int,int> query,string? folder=null){
        root=folder??AppContext.BaseDirectory;call=query;
        Text="Rotate cats";ShowInTaskbar=MinimizeBox=MaximizeBox=false;
        StartPosition=FormStartPosition.CenterParent;FormBorderStyle=FormBorderStyle.FixedDialog;
        Font=new("Segoe UI",10);AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new(96,96);
        BackColor=T.Paper;ForeColor=T.Ink;DoubleBuffered=true;AutoScroll=true;
        var area=Screen.FromPoint(Cursor.Position).WorkingArea;
        int width=Math.Min(770,area.Width*96/DeviceDpi-44),height=Math.Min(658,area.Height*96/DeviceDpi-76);
        ClientSize=new(width,height);
        // On very small displays the form can scroll as well as each list.
        width=Math.Max(678,width);height=Math.Max(410,height);
        AutoScrollMinSize=new(width,height);
        var plan=RotationPlan.Off;
        string? problem=null;
        try{
            var entries=CatLibrary.RotationEntries(root).OrderBy(i=>i.Choice.Name,StringComparer.OrdinalIgnoreCase).ToArray();
            names=entries.Select(i=>i.Choice.Name!).ToArray();
            saved.Palettes=entries.Select(i=>i.Choice.Design!.Ink).ToArray();
            var stars=entries.Where(i=>i.Star).Select(i=>i.Choice.Name!).ToArray();
            bool legacy=folder==null&&Preferences.Load().CycleFavorites;
            plan=RotationPlan.Load(root)??new RotationPlan(1,legacy?RotationMode.Every30Minutes:RotationMode.Off,
                !legacy&&stars.Length==0?Coats.All:[],stars);
        }catch(Exception){
            names=[];problem="Check Rotation.json and your My Cats library, then try again. Your settings are unchanged.";
        }
        void Place(Control control,int x,int y,int w,int h){
            control.SetBounds(x,y,w,h);control.TabIndex=Controls.Count;Controls.Add(control);
        }
        Label Line(string text,Font face)=>new(){Text=text,Font=face,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false};
        Place(Line("Rotate cats",heading),22,10,300,38);
        string[] labels=["Turn off","Shuffle","Change daily","Switch every 30 minutes"];
        int extra=(width-678)/4;
        int[] stops=[24,149+extra,277+2*extra,436+3*extra,width-24];
        for(int i=0;i<modes.Length;i++){
            var choice=(RotationMode)i;
            var button=modes[i]=new ModeOption{Text=labels[i],AccessibleName=labels[i],AccessibleDescription=hints[i]};
            Place(button,stops[i],54,stops[i+1]-stops[i]-(i==3?0:5),43);
            button.CheckedChanged+=(_,_)=>{
                if(!button.Checked)return;
                mode=choice;note.Text=hints[(int)mode];UpdateCount();
            };
        }
        note.TextAlign=count.TextAlign=ContentAlignment.MiddleLeft;note.ForeColor=T.Muted;
        Place(note,24,101,width-48,28);
        int column=(width-64)/2,rows=height-278;
        void Group(CatList list,string title,int x,string[] items,Func<int,bool> chosen){
            Place(Line(title,subhead),x,134,column-175,37);
            bool marking=false;
            void Mark(bool value){
                marking=true;list.BeginUpdate();
                try{for(int i=0;i<list.Items.Count;i++)list.SetItemChecked(i,value);}
                finally{list.EndUpdate();marking=false;UpdateCount();}
            }
            var all=new DeskButton("Select all",()=>Mark(true)){Quiet=true,AccessibleName="Select all "+title};
            var clear=new DeskButton("Clear",()=>Mark(false)){Quiet=true,AccessibleName="Clear "+title};
            Place(all,x+column-175,134,100,37);Place(clear,x+column-75,134,75,37);
            var panel=new CanvasPanel{BackColor=T.Paper,Padding=new Padding(5)};
            panel.Paint+=(_,e)=>{
                e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                Desk.Box(e.Graphics,Rectangle.Inflate(panel.ClientRectangle,-1,-1),T.Panel,panel.U(11),T.Line);
            };
            Place(panel,x,176,column,rows);
            list.AccessibleName=title;list.CheckOnClick=true;list.IntegralHeight=false;list.Dock=DockStyle.Fill;
            list.Font=listFace;list.BackColor=T.Panel;list.ForeColor=T.Ink;list.BorderStyle=BorderStyle.None;list.Cursor=Cursors.Hand;
            list.AccessibleDescription="Use the arrow keys to move and Space to include or remove a cat.";
            panel.Controls.Add(list);
            list.BeginUpdate();
            try{for(int i=0;i<items.Length;i++)list.Items.Add(items[i],chosen(i));}
            finally{list.EndUpdate();}
            list.ItemCheck+=(_,e)=>{
                if(!marking&&e.CurrentValue!=e.NewValue)UpdateCount(e.NewValue==CheckState.Checked?1:-1);
            };
            if(items.Length==0){
                all.Enabled=clear.Enabled=list.Visible=false;
                var empty=Line("Save a design in My cats to include it here.",Font);
                empty.ForeColor=T.Muted;empty.BackColor=T.Panel;empty.TextAlign=ContentAlignment.MiddleCenter;
                empty.Dock=DockStyle.Fill;empty.Padding=new Padding(24);panel.Controls.Add(empty);
            }
        }
        built.Heads=Coats.All.Select(Coats.Head).ToArray();
        Group(built,"Built-in coats",24,Coats.All.Select(c=>Coats.For(c).Name).ToArray(),i=>plan.BuiltIns.Contains(Coats.All[i]));
        var marked=plan.Saved.ToHashSet(StringComparer.OrdinalIgnoreCase);
        Group(saved,"Saved designs",40+column,names,i=>marked.Contains(names[i]));
        string footer=marked.Count>saved.CheckedItems.Count
            ?"Review your picks. Saving removes renamed or missing designs from rotation."
            :"Keep your usual coat and saved designs intact. App rules take priority.";
        var help=Line(footer,Font);help.ForeColor=T.Muted;
        Place(help,24,height-98,width-48,30);
        count.Font=subhead;
        Place(count,24,height-64,width-372,45);
        var cancel=new DeskButton("Cancel",Close);CancelButton=cancel;
        Place(cancel,width-342,height-64,129,46);
        apply=new DeskButton("Save rotation",Commit){Primary=true};AcceptButton=apply;
        Place(apply,width-203,height-64,179,46);
        modes[(int)plan.Mode].Checked=true;
        Shown+=(_,_)=>{
            T.Frame(this);
            if(problem!=null){MessageBox.Show(this,problem,"Couldn’t load rotation",MessageBoxButtons.OK,MessageBoxIcon.Warning);Close();}
        };
    }
    void UpdateCount(int delta=0){
        int n=built.CheckedItems.Count+saved.CheckedItems.Count+delta;
        apply.Enabled=n>0||mode==RotationMode.Off;
        count.ForeColor=apply.Enabled&&!T.Contrast?T.Accent:T.Ink;
        count.Text=!apply.Enabled?"Select at least one cat.":n==1?"1 cat selected":$"{n} cats selected";
    }
    void Commit(){
        try{
            var plan=new RotationPlan(1,mode,
                built.CheckedIndices.Cast<int>().Select(i=>Coats.All[i]).ToArray(),
                saved.CheckedIndices.Cast<int>().Select(i=>names[i]).ToArray());
            plan.Save(root);
            if(call(RotationPlan.Reload,0)!=1)
                MessageBox.Show(this,"Saved your rotation. Restart Cat Cursor to apply it.","Rotation saved");
            DialogResult=DialogResult.OK;
        }catch(Exception ex){MessageBox.Show(this,ex.Message,"Couldn’t save rotation",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
    }
    protected override void Dispose(bool disposing){
        base.Dispose(disposing);if(disposing){heading.Dispose();subhead.Dispose();listFace.Dispose();}
    }
    internal void CheckSelection(){
        modes[(int)RotationMode.Daily].Checked=true;
        for(int i=0;i<built.Items.Count;i++)built.SetItemChecked(i,Coats.All[i]==Coat.Tora);
        built.TopIndex=built.CheckedIndices[0];
        saved.SetItemChecked(0,true);
        if(!apply.Enabled||count.Text!="2 cats selected")throw new Exception("Rotation count");
        Commit();
    }

    sealed class ModeOption:RadioButton {
        internal ModeOption(){
            AutoSize=false;Cursor=Cursors.Hand;DoubleBuffered=true;
        }
        protected override void OnPaint(PaintEventArgs e){
            int U(double n)=>this.U(n);
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(T.Paper);
            Color fg=Checked?(T.Contrast?T.AccentInk:T.Accent):T.Ink;
            Desk.Box(g,Rectangle.Inflate(ClientRectangle,-U(2),-U(2)),Checked?T.Soft:T.Panel,U(9),
                Focused?T.Ink:Checked?T.Accent:T.Line,Focused?U(2):1);
            using var pen=new Pen(fg,U(1.5));
            int cy=Height/2;
            g.DrawEllipse(pen,U(14),cy-U(7),U(14),U(14));
            if(Checked){
                using var brush=new SolidBrush(fg);
                g.FillEllipse(brush,U(17),cy-U(4),U(8),U(8));
            }
            using var font=Desk.Typeface(this,14,Checked);
            Desk.Text(g,Text,font,new(U(37),0,Width-U(45),Height),fg);
        }
    }

    // Keep native check states, Space handling and accessibility. Only paint the visible rows.
    sealed class CatList:CheckedListBox {
        internal Bitmap[] Heads=[];
        internal int[][] Palettes=[];
        readonly ToolTip tip=new();
        int hovered=-1;
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public override int ItemHeight {get=>this.U(40);set{}}
        protected override void OnMeasureItem(MeasureItemEventArgs e)=>e.ItemHeight=ItemHeight;
        protected override void OnHandleCreated(EventArgs e){
            base.OnHandleCreated(e);
            if(T.Dark&&!T.Contrast)T.SetWindowTheme(Handle,"DarkMode_Explorer",null);
        }
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);
            int row=IndexFromPoint(e.Location);
            if(row==hovered)return;
            hovered=row;
            tip.SetToolTip(this,row>=0&&Palettes.Length>0?Items[row]?.ToString():null);
        }
        protected override void OnDrawItem(DrawItemEventArgs e){
            int i=e.Index;if(i<0||i>=Items.Count)return;
            int U(double n)=>this.U(n);
            var g=e.Graphics;var r=e.Bounds;
            bool check=GetItemChecked(i),focus=(e.State&DrawItemState.Focus)!=0&&Focused;
            using(var back=new SolidBrush(T.Panel))g.FillRectangle(back,r);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            var fg=check&&T.Contrast?T.AccentInk:T.Ink;
            if(check||focus)Desk.Box(g,Rectangle.Inflate(r,-U(2),-U(2)),check?T.Soft:T.Panel,U(7),
                focus?fg:null,U(2));
            int mid=r.Top+r.Height/2,x=r.Left+U(13);
            var box=new Rectangle(x,mid-U(8),U(16),U(16));
            var ink=check&&T.Contrast?T.AccentInk:T.Accent;
            Desk.Box(g,box,check?ink:T.Panel,U(4),check?ink:T.Muted);
            if(check){
                using var pen=new Pen(T.Contrast?T.Accent:T.AccentInk,U(2)){LineJoin=LineJoin.Round};
                g.DrawLines(pen,new Point[]{new(x+U(3),mid),new(x+U(7),mid+U(4)),new(x+U(13),mid-U(4))});
            }
            x+=U(26);
            if(Heads.Length>0){
                g.DrawImage(Heads[i],new Rectangle(x,mid-U(16),U(32),U(32)));x+=U(39);
            }
            int end=r.Right-U(12);
            if(Palettes.Length>0){
                using var pen=new Pen(T.Line);
                var colors=Palettes[i];
                for(int j=colors.Length-1;j>=0;j--){
                    using var paint=new SolidBrush(Color.FromArgb(colors[j]|unchecked((int)0xff000000)));
                    var swatch=new Rectangle(end-U(12),mid-U(6),U(12),U(12));
                    g.FillEllipse(paint,swatch);g.DrawEllipse(pen,swatch);end-=U(15);
                }
                end-=U(6);
            }
            Desk.Text(g,Items[i]!.ToString()!,Font,new(x,r.Y,end-x,r.Height),fg);
        }
        protected override void Dispose(bool disposing){
            if(disposing){tip.Dispose();foreach(var head in Heads)head.Dispose();}
            base.Dispose(disposing);
        }
    }
}
