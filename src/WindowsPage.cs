using T=CatTheme;
internal sealed partial class CatCenter {
    readonly OptionRow keysRow=new("Global keyboard shortcuts","Use these keys even when the settings window is closed."){Standalone=true};
    bool readingKeys;
    internal static int HotkeyFlags(int flags,bool enabled)=>enabled?flags|16:flags&~16;
    void SetupSystemOptions(){
        windows.Controls.Add(keysRow);keysRow.TabIndex=22;
        keysRow.CheckedChanged+=(_,_)=>{
            if(preview||readingKeys)return;
            int current=Query(31)-1;
            if(current>=0){
                int next=HotkeyFlags(current,keysRow.Checked);
                if(Query(32,next)!=next+1)
                    MessageBox.Show(this,"Another app may already use these keys.","Couldn’t set shortcuts",MessageBoxButtons.OK,MessageBoxIcon.Information);
            }
            RefreshKeys();
        };
        windows.Paint+=PaintWindows;
    }
    void RefreshKeys(){
        if(preview)return;
        int flags=Query(31)-1;
        readingKeys=true;
        try{keysRow.Enabled=flags>=0;keysRow.Checked=flags>=0&&(flags&16)!=0;}
        finally{readingKeys=false;}
    }
    void ArrangeWindows(){
        windows.AutoScrollMinSize=new(U(706),U(546));
        int y=windows.AutoScrollPosition.Y,l=U(31)+windows.AutoScrollPosition.X;
        int w=Math.Max(U(706),windows.ClientSize.Width)-U(62),gap=U(14),half=(w-gap)/2;
        startup.SetBounds(l,y+U(142),w,U(66));
        deskLink.SetBounds(l,y+U(220),half,U(66));
        menuLink.SetBounds(l+half+gap,y+U(220),half,U(66));
        keysRow.SetBounds(l,y+U(351),w,U(66));
        windows.Invalidate();
    }
    void PaintWindows(object? sender,PaintEventArgs e){
        var g=e.Graphics;
        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        int y=windows.AutoScrollPosition.Y,l=U(31)+windows.AutoScrollPosition.X;
        int w=Math.Max(U(706),windows.ClientSize.Width)-U(62);
        using var title=Desk.Typeface(this,30,true);using var normal=Desk.Typeface(this,15);using var bold=Desk.Typeface(this,15,true);
        Desk.Text(g,"Windows",title,new(l,y+U(26),w,U(48)),T.Ink);
        Desk.Text(g,"Choose how to start Cat Cursor and where to find it.",normal,new(l,y+U(73),w,U(22)),T.Muted);
        Desk.Text(g,"Startup and shortcuts",bold,new(l,y+U(110),w,U(25)),T.Ink);
        Desk.Text(g,"Keyboard",bold,new(l,y+U(318),w,U(25)),T.Ink);
        void KeyRow(int top,string action,string key){
            Desk.Text(g,action,normal,new(l+U(14),y+U(top),w-U(280),U(34)),T.Ink);
            int right=l+w-U(14);
            foreach(string label in new[]{key,"Alt","Ctrl"}){
                var keycap=new Rectangle(right-U(49),y+U(top+1),U(49),U(32));
                Desk.Box(g,keycap,T.Panel,U(7),T.Line);
                Desk.Text(g,label,bold,keycap,T.Ink,TextFormatFlags.HorizontalCenter);
                right-=U(56);
            }
        }
        KeyRow(433,"Toggle precision mode","F8");
        KeyRow(479,"Pause or resume Cat Cursor","F9");
    }
}
