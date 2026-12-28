using System.Drawing.Drawing2D;
using T=CatTheme;

internal static partial class CatLibrary
{
    static void CheckSource(Coat original,Pattern draft,Coat live,string file){
        if(original==live){
            if(live!=Coat.Custom)return;
            var now=Read<Pattern>(file,MaxShare);
            if(now.Valid&&now.Base==draft.Base&&now.Ink.AsSpan().SequenceEqual(draft.Ink)
                &&now.Marks.AsSpan().SequenceEqual(draft.Marks))return;
        }
        throw new IOException("Your usual coat changed. Reopen My Cats to save the latest design.");
    }
    internal static Pattern? Show(IWin32Window owner,Func<Coat> usualCoat,Func<bool> reload){
        try{
            var library=new Library(AppContext.BaseDirectory).Load();
            var original=usualCoat();
            var current=Pattern.OpeningCoat(original);
            string source=original==Coat.Custom?"My cat":Coats.For(original).Name;
            using var window=new Browser(library,current,source,
                ()=>CheckSource(original,current,usualCoat(),Pattern.Location),reload);
            return window.ShowDialog(owner)==DialogResult.OK?window.Chosen:null;
        }catch(Exception ex)when(Recoverable(ex)){
            MessageBox.Show(owner,ex.Message,"Couldn’t open My Cats",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return null;
        }
    }
    sealed class Browser:Form
    {
        readonly Library library;
        readonly Pattern draft;
        readonly string source;
        readonly Action checkSource;
        readonly Func<bool> reload;
        readonly ModelView model=new();
        readonly ListBox cats=new(){DrawMode=DrawMode.OwnerDrawFixed,IntegralHeight=false,BorderStyle=BorderStyle.None,AccessibleName="Saved cats"};
        readonly ComboBox versions=new(){DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,AccessibleName="Version history"};
        readonly CanvasPanel stage=new(){AccessibleRole=AccessibleRole.Graphic};
        readonly DeskButton add,load,star,rename,duplicate,remove,export,save,restore,apply,cancel,turn;
        bool ready,broken;
        int angle=6;
        Entry? Selected=>cats.SelectedItem as Entry;
        Revision? Viewed=>versions.SelectedItem as Revision;
        Pattern Preview=>Viewed?.Cat??draft;
        internal Pattern? Chosen{get;private set;}
        int U(double x)=>Desk.U(this,x);
        internal Browser(Library library,Pattern draft,string source,Action checkSource,Func<bool> reload){
            this.library=library;this.draft=draft;this.source=source;
            this.checkSource=checkSource;this.reload=reload;
            Text="My Cats";Font=new("Segoe UI",10);AutoScaleMode=AutoScaleMode.None;
            DoubleBuffered=true;ResizeRedraw=true;StartPosition=FormStartPosition.CenterParent;
            ShowInTaskbar=false;ShowIcon=false;MinimizeBox=false;
            DeskButton ActionButton(string label,Action action,string glyph=""){
                var b=new DeskButton(label,()=>{
                    try{action();}
                    catch(Exception ex)when(Recoverable(ex)){
                        MessageBox.Show(this,ex is System.Text.Json.JsonException?"Choose a valid Cat Cursor design.":ex.Message,
                            "Couldn’t finish the change",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    }
                },glyph);
                Controls.Add(b);return b;
            }
            add=ActionButton("Save as new",()=>Create("Save a copy of "+source,source,draft,true),"\ue710");
            add.AccessibleDescription="Save a copy of your usual coat, "+source;
            load=ActionButton("Import .cat",Open,"\ue8e5");
            Controls.Add(cats);
            star=ActionButton("Favorite",()=>Change(Selected! with{Favorite=!Selected.Favorite}),"\ue734");
            stage.Paint+=PaintPreview;
            Controls.Add(stage);
            turn=ActionButton("Turn",()=>{angle=(angle+8)%64;stage.Invalidate();},"\ue7ad");
            stage.Controls.Add(turn);turn.AccessibleDescription="Turn the preview by 45 degrees";
            Controls.Add(versions);
            restore=ActionButton("Restore",()=>Update(true));
            save=ActionButton("Save version",()=>Update(false));
            rename=ActionButton("Rename",()=>{
                var item=Selected!;
                if(Ask("Rename cat",item.Name,item) is string name)Change(item with{Name=name});
            });
            duplicate=ActionButton("Duplicate",()=>Create("Duplicate this version",Selected!.Name,Preview));
            export=ActionButton("Export .cat",ExportOne);
            remove=ActionButton("Delete",()=>{
                if(Confirm($"Delete “{Selected!.Name}” and all its versions?\n\nThis also removes it from rotation. Your usual coat stays the same."))Change(null);
            });
            cancel=ActionButton("Close",()=>DialogResult=DialogResult.Cancel);CancelButton=cancel;
            apply=ActionButton("Use this cat",()=>{Chosen=Preview;DialogResult=DialogResult.OK;});
            apply.Primary=true;AcceptButton=apply;
            cats.SelectedIndexChanged+=(_,_)=>SelectCat();
            cats.DrawItem+=DrawRow;
            versions.SelectedIndexChanged+=(_,_)=>RefreshPreview();
            versions.DrawMode=DrawMode.OwnerDrawFixed;
            versions.DrawItem+=(_,e)=>{
                if(e.Index<0||e.Index>=versions.Items.Count)return;
                bool highlight=(e.State&DrawItemState.Selected)!=0;
                using var back=new SolidBrush(highlight?T.Soft:T.Panel);
                e.Graphics.FillRectangle(back,e.Bounds);
                using var font=Desk.Typeface(this,14);
                Desk.Text(e.Graphics,versions.Items[e.Index]!.ToString()!,font,Rectangle.Inflate(e.Bounds,-U(6),0),
                    highlight?(T.Contrast?T.AccentInk:T.Accent):T.Ink);
                e.DrawFocusRectangle();
            };
            Shown+=(_,_)=>{T.Frame(this);if(Selected!=null)cats.Focus();};
            ready=true;
            Fit();Palette();Populate(null);
            T.Changed+=Palette;
        }
        void Fit(){
            var area=Screen.FromControl(this).WorkingArea;
            MinimumSize=SizeFromClientSize(new(U(746),U(436)));
            ClientSize=new(Math.Min(U(850),area.Width-U(58)),Math.Min(U(598),area.Height-U(95)));
            cats.ItemHeight=U(60);versions.ItemHeight=U(25);
        }
        void Palette(){
            BackColor=T.Paper;cats.BackColor=versions.BackColor=T.Panel;
            ForeColor=cats.ForeColor=versions.ForeColor=T.Ink;stage.BackColor=T.Panel;
            T.Frame(this);Invalidate(true);
        }
        protected override void OnDpiChanged(DpiChangedEventArgs e){
            base.OnDpiChanged(e);
            if(ready){Fit();PerformLayout();}
        }
        protected override void OnLayout(LayoutEventArgs levent){
            base.OnLayout(levent);
            if(!ready)return;
            int left=U(260),pad=U(23),x=left+pad,w=ClientSize.Width-x-pad,h=ClientSize.Height;
            int bh=U(42),footer=h-U(62),row=footer-U(64),hist=row-U(50);
            add.SetBounds(U(14),U(93),left-U(28),bh);
            load.SetBounds(U(14),footer,left-U(28),bh);
            cats.SetBounds(U(8),U(148),left-U(16),Math.Max(1,footer-U(163)));
            star.SetBounds(x+w-U(148),U(23),U(148),bh);
            stage.SetBounds(x,U(86),w,Math.Max(U(96),(Selected==null?row:hist)-U(100)));
            turn.SetBounds(w-U(103),stage.Height-U(51),U(94),bh);
            versions.SetBounds(x,hist+U(7),w-U(239),U(34));
            restore.SetBounds(x+w-U(231),hist,U(100),bh);
            save.SetBounds(x+w-U(128),hist,U(128),bh);
            int i=0;
            foreach(var button in new[]{rename,duplicate,export,remove}){
                button.SetBounds(x+i*w/4,row,w/4-U(1),bh);i++;
            }
            cancel.SetBounds(x+w-U(Selected==null?95:238),footer,U(91),bh);
            if(Selected==null)export.SetBounds(x+w-U(132),row,U(132),bh);
            apply.SetBounds(x+w-U(144),footer,U(144),bh);
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            var g=e.Graphics;
            using var panel=new SolidBrush(T.Panel);
            using var border=new Pen(T.Line);
            using var title=Desk.Typeface(this,26,true);
            using var name=Desk.Typeface(this,23,true);
            using var note=Desk.Typeface(this,14);
            g.FillRectangle(panel,0,0,U(260),Height);
            g.DrawLine(border,U(260),0,U(260),Height);
            Desk.Text(g,"My Cats",title,new(U(22),U(17),U(215),U(42)),T.Ink);
            Desk.Text(g,"Usual coat · "+source,note,new(U(23),U(58),U(222),U(24)),T.Muted);
            if(Selected==null){
                Desk.Text(g,"Save your first cat above",note,new(U(22),U(163),U(220),U(28)),T.Muted);
                Desk.Text(g,"or import a .cat file below.",note,new(U(22),U(186),U(220),U(28)),T.Muted);
            }
            int x=stage.Left,w=star.Left-x-U(4);
            Desk.Text(g,Selected?.Name??source,name,new(x,U(14),w,U(38)),T.Ink);
            Desk.Text(g,Coats.For(Preview.Base).Name+"   ·   "+(Selected==null?"Preview":$"{Preview.Marks.Length:N0} marks"),
                note,new(x,U(49),w,U(25)),T.Muted);
            g.DrawLine(border,x,cancel.Top-U(10),stage.Right,cancel.Top-U(10));
            Desk.Text(g,Selected==null?"Save or import to start":$"Keep up to {History} versions",note,
                new(x,cancel.Top,cancel.Left-x-U(5),cancel.Height),T.Muted);
        }
        void DrawRow(object? sender,DrawItemEventArgs e){
            if(e.Index<0||e.Index>=cats.Items.Count)return;
            var item=(Entry)cats.Items[e.Index];var v=item.Versions[0];
            var g=e.Graphics;var r=e.Bounds;
            bool selected=(e.State&DrawItemState.Selected)!=0;
            Color fg=selected&&T.Contrast?T.AccentInk:T.Ink;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var back=new SolidBrush(T.Panel))g.FillRectangle(back,r);
            var box=Rectangle.Inflate(r,-U(3),-U(2));
            if(selected)Desk.Box(g,box,T.Soft,U(9),cats.Focused?T.Accent:null);
            using var title=Desk.Typeface(this,15,true);
            using var note=Desk.Typeface(this,13);
            int x=r.X+U(16),y=r.Y+U(7);
            Desk.Text(g,item.Name,title,new(x,y,r.Width-U(55),U(23)),fg);
            if(item.Favorite)Desk.Glyph(g,"\ue735",new(r.Right-U(35),y,U(21),U(23)),selected&&T.Contrast?fg:T.Accent);
            Swatches(g,v.Cat,x,y+U(34),12);
            Desk.Text(g,$"v{v.Number}  ·  {Coats.For(v.Cat.Base).Name}",note,new(x+U(81),y+U(23),r.Width-U(106),U(22)),selected?fg:T.Muted);
        }
        void Swatches(Graphics g,Pattern p,int x,int y,int size){
            int d=U(size);using var pen=new Pen(T.Line);
            foreach(int ink in p.Ink){
                using var brush=new SolidBrush(Color.FromArgb(ink|unchecked((int)0xff000000)));
                g.FillEllipse(brush,x,y-d/2,d,d);g.DrawEllipse(pen,x,y-d/2,d,d);
                x+=d+U(3);
            }
        }
        void PaintPreview(object? _,PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            var box=stage.ClientRectangle;
            g.Clear(T.Paper);Desk.Box(g,Rectangle.Inflate(box,-1,-1),T.Panel,U(15),T.Line);
            int side=Math.Min(box.Width-U(135),box.Height-U(9));
            if(!broken){
                try{
                    int pixels=Math.Min(600,side);
                    var frame=model.Render(pixels,pixels,angle*5.625,22,0,Preview);
                    g.DrawImage(frame,new Rectangle((box.Width-side)/2,(box.Height-side)/2,side,side));
                }catch(Exception ex)when(Recoverable(ex)){broken=true;}
            }
            if(broken)Desk.Text(g,"Preview unavailable",Font,box,T.Muted,TextFormatFlags.HorizontalCenter);
            Swatches(g,Preview,U(16),box.Height-U(26),16);
        }
        void Populate(Entry? select){
            cats.BeginUpdate();
            try{
                cats.Items.Clear();
                foreach(var item in library.Items.OrderByDescending(x=>x.Favorite).ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase))
                    cats.Items.Add(item);
                if(select!=null)cats.SelectedItem=select;
                else if(cats.Items.Count>0)cats.SelectedIndex=0;
                else SelectCat();
            }finally{cats.EndUpdate();}
        }
        void SelectCat(){
            var item=Selected;
            bool any=item!=null;
            foreach(Control b in new Control[]{star,rename,duplicate,remove,save,versions,apply})b.Enabled=any;
            star.Visible=versions.Visible=restore.Visible=save.Visible=rename.Visible=duplicate.Visible=remove.Visible=apply.Visible=any;
            star.Selected=item?.Favorite==true;star.Glyph=star.Selected?"\ue735":"\ue734";
            star.Text=star.AccessibleName=star.Selected?"Unfavorite":"Favorite";star.Invalidate();
            versions.Items.Clear();
            if(item!=null){versions.Items.AddRange(item.Versions);versions.SelectedIndex=0;}
            PerformLayout();RefreshPreview();
        }
        void RefreshPreview(){
            restore.Enabled=versions.SelectedIndex>0;
            stage.AccessibleName=(Selected?.Name??source)+" preview";
            stage.Invalidate();Invalidate();
        }
        protected override void Dispose(bool disposing){
            if(disposing){T.Changed-=Palette;model.Dispose();}
            base.Dispose(disposing);
        }
        bool Confirm(string prompt)=>MessageBox.Show(this,prompt,"My Cats",MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        void Change(Entry? next){
            library.Replace(Selected!,next);AfterSave(next);
        }
        void AfterSave(Entry? next){
            Populate(next);
            if(library.ReloadRotation&&!reload())
                MessageBox.Show(this,"Saved your changes. Restart Cat Cursor to refresh rotation.","My Cats");
        }
        void Update(bool restoreVersion){
            var item=Selected!;
            string question=restoreVersion?$"Restore version {Viewed!.Number} of “{item.Name}” as a new version?"
                :$"Save your usual coat, “{source}”, as the next version of “{item.Name}”?";
            if(item.Versions.Length==History)question+="\n\nRemove the oldest version to keep the latest "+History+".";
            if(!Confirm(question))return;
            if(!restoreVersion)checkSource();
            Change(item.Update(restoreVersion?Preview:draft));
        }
        void Create(string title,string suggestion,Pattern cat,bool fromUsual=false){
            if(Ask(title,library.Suggest(suggestion)) is not string name)return;
            if(fromUsual)checkSource();
            AfterSave(library.Add(name,cat));
        }
        string? Ask(string title,string value,Entry? existing=null){
            using var form=new Form{Text=title,ShowInTaskbar=false,StartPosition=FormStartPosition.CenterParent,
                BackColor=T.Paper,ForeColor=T.Ink,Font=Font,AutoScaleMode=AutoScaleMode.None,
                FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,ShowIcon=false,
                ClientSize=new(U(408),U(174))};
            var input=new TextBox{AccessibleName="Cat name",Text=value,MaxLength=MaxName,BackColor=T.Panel,ForeColor=T.Ink};
            var hint=new Label{UseMnemonic=false,ForeColor=T.Muted};
            var ok=new DeskButton("Save",()=>form.DialogResult=DialogResult.OK){Primary=true};
            var back=new DeskButton("Cancel",()=>form.DialogResult=DialogResult.Cancel);
            form.Controls.AddRange([input,hint,back,ok]);form.AcceptButton=ok;form.CancelButton=back;
            input.SetBounds(U(22),U(25),U(364),U(33));hint.SetBounds(U(22),U(61),U(364),U(39));
            back.SetBounds(U(166),U(110),U(102),U(42));ok.SetBounds(U(274),U(110),U(112),U(42));
            void CheckName(){
                string name=input.Text.Trim();ok.Enabled=library.Available(name,existing);
                hint.Text=!ValidName(name)?"Enter a name without reserved filename characters.":
                    ok.Enabled?"Choose a unique name for your cat.":"Choose another name. My Cats already uses this one.";
            }
            input.TextChanged+=(_,_)=>CheckName();
            form.Shown+=(_,_)=>{T.Frame(form);input.SelectAll();};CheckName();
            return form.ShowDialog(this)==DialogResult.OK?input.Text.Trim():null;
        }
        const string Filter="Cat Cursor design (*.cat)|*.cat";
        void Open(){
            using var picker=new OpenFileDialog{Title="Import a cat",Filter=Filter,RestoreDirectory=true,CheckFileExists=true};
            if(picker.ShowDialog(this)!=DialogResult.OK)return;
            var share=Import(picker.FileName);
            Create("Import this cat",share.Name,share.Cat);
        }
        void ExportOne(){
            string name=Selected?.Name??source;
            using var picker=new SaveFileDialog{Title="Export this version",Filter=Filter,FileName="Cat - "+name+".cat",
                DefaultExt="cat",AddExtension=true,RestoreDirectory=true,OverwritePrompt=true};
            if(picker.ShowDialog(this)!=DialogResult.OK)return;
            if(Selected==null)checkSource();
            Export(picker.FileName,name,Preview);
        }
        internal void CheckPreview(string path){
            ClientSize=new(U(850),U(598));ShowInTaskbar=false;Opacity=0;
            Show();PerformLayout();
            if(cats.Items.Count<2||Selected?.Favorite!=true||!star.Selected||restore.Enabled||!apply.Enabled)
                throw new Exception("My Cats selection failed");
            versions.SelectedIndex=1;
            if(!restore.Enabled||Viewed!=Selected.Versions[1])throw new Exception("My Cats version selection failed");
            versions.SelectedIndex=0;
            using var shot=new Bitmap(Width,Height);
            DrawToBitmap(shot,new Rectangle(0,0,Width,Height));
            shot.Save(path,System.Drawing.Imaging.ImageFormat.Png);
            if(broken)throw new Exception("My Cats preview failed");
            Close();
        }
    }
}
