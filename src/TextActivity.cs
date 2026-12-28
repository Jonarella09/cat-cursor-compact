using System.Runtime.InteropServices;
using System.Diagnostics;
using static Native;

internal sealed partial class Overlay {
    // Never inspect text, key codes or clipboard contents. Listen only for
    // a changed value of the currently focused Windows edit control.
    delegate void EditCallback(nint hook,uint kind,nint target,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")] static extern nint SetWinEventHook(uint first,uint last,nint dll,EditCallback cb,uint process,uint thread,uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll",ExactSpelling=true)] static extern unsafe int GetClassNameW(nint hwnd,char* ptr,int length);
    [DllImport("user32.dll",ExactSpelling=true)] static extern nint GetWindowLongPtrW(nint hwnd,int index);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
    EditCallback? changedValue;
    nint edits,editor,keptFocus,beam;
    uint lastEdit,checkedAt,guardAt;
    long tapUntil;
    bool sawBeam;

    void WatchEdits(bool enabled){
        if(!enabled){
            if(edits!=0)UnhookWinEvent(edits);
            if(focusEvents!=0)UnhookWinEvent(focusEvents);
            if(browserHost!=0)modern?.Focus(0);
            edits=focusEvents=browserHost=0;EndTaps();sawBeam=false;
        }else if(edits==0){
            changedValue??=OnValueChanged;
            edits=SetWinEventHook(0x800e,0x800e,0,changedValue,0,0,2);
            changedFocus??=(_,_,_,_,_,_,_)=>RefreshEditor();
            focusEvents=SetWinEventHook(0x8005,0x8005,0,changedFocus,0,0,2);
            RefreshEditor();
            mouseAt=lastEdit=(uint)Environment.TickCount;
        }
        if(beam==0)beam=LoadCursorW(0,32513);
    }
    void EndTaps(){tapUntil=0;modernTicket=0;editor=keptFocus=0;}
    static bool EditorClass(ReadOnlySpan<char> name,long style){
        if((style&(0x800|0x20))!=0)return false; // read-only / password
        const StringComparison mode=StringComparison.OrdinalIgnoreCase;
        return name.Equals("Edit",mode)||name.StartsWith("RichEdit",mode)||
            name.StartsWith("WindowsForms10.EDIT.",mode)||name.StartsWith("WindowsForms10.RichEdit",mode);
    }
    static unsafe bool Editable(nint w){
        if(w==0)return false;
        char* data=stackalloc char[128];
        int len=GetClassNameW(w,data,128);
        return len>0&&EditorClass(new ReadOnlySpan<char>(data,len),GetWindowLongPtrW(w,-16));
    }
    static unsafe bool Focus(out GuiInfo info){
        info=new(){Size=(uint)sizeof(GuiInfo)};
        return GetGUIThreadInfo(0,ref info)&&info.Focus!=0&&info.Active!=0&&(info.Flags&0x1e)==0&&info.Capture==0;
    }
    static bool EditingContext()=>Focus(out var info)&&(info.Caret!=0||Editable(info.Focus));
    static bool Recent(uint t,uint mouse,uint now,uint age)=>unchecked((int)(t-mouse))>0&&unchecked(now-t)<=age;
    void OnValueChanged(nint hook,uint kind,nint target,int obj,int child,uint thread,uint time){
        if(hook!=edits||!Enabled||target==0||obj!=-4||left||right||inPopup||typing)return;
        uint now=unchecked((uint)Environment.TickCount);
        if(unchecked(now-time)>380||!Focus(out var info))return;
        if(info.Focus==browserHost&&modern!=null){
            LastInput input=new(){Size=8};
            if(GetLastInputInfo(ref input)&&input.Time!=lastEdit&&Recent(input.Time,mouseAt,now,330))
                modern.ValueEvent(target,child);
            return;
        }
        if(child!=0||target!=info.Focus||!Editable(target))return;
        StartTaps(target,0,now);
    }
    void StartTaps(nint target,int ticket,uint now){
        LastInput input=new(){Size=8};
        if(!GetLastInputInfo(ref input)||input.Time==lastEdit||!Recent(input.Time,mouseAt,now,330))return;
        lastEdit=input.Time;
        if(hideTyping){typing=true;HideCat(true);return;}
        if(quiet||Precision||Options.NoTypingPaws)return;
        long stamp=Stopwatch.GetTimestamp();
        bool wake=tapUntil<=stamp||editor!=target;
        lastTapRequest=stamp;modernTicket=ticket;
        editor=target;checkedAt=now;tapUntil=stamp+Stopwatch.Frequency*9/10;
        if(wake)Queue();
    }
    bool TapActive(long stamp){
        if(tapUntil==0)return false;
        if(stamp>=tapUntil||hideTyping||Options.NoTypingPaws||quiet||Precision){
            tapUntil=0;editor=0;return false;
        }
        uint now=unchecked((uint)Environment.TickCount);
        if(unchecked(now-checkedAt)>=66){
            if(!Focus(out var info)||info.Focus!=editor||(modernTicket!=0?modern?.Current(modernTicket)!=true:!Editable(info.Focus))){EndTaps();return false;}
            checkedAt=now;
        }
        return true;
    }
    // A hidden pointer over an editor can be the OS "hide pointer while
    // typing" policy. Do not treat that as a game capturing the pointer.
    // Never override touch suppression, focus loss, movement or a menu.
    unsafe bool PointerForDrawing(out Point p,out nint cursor){
        CursorInfo ci=new(){Size=(uint)sizeof(CursorInfo)};
        bool ok=GetCursorInfo(ref ci);
        p=ci.Position;cursor=ci.Handle;
        if(ok&&ci.Flags==1&&cursor!=0){
            sawBeam=cursor==beam;keptFocus=0;return true;
        }
        if(!ok||ci.Flags!=0||hideTyping||left||right||inPopup||p!=last||(!visible&&editor==0))return false;
        uint now=unchecked((uint)Environment.TickCount);
        if(keptFocus==0){
            LastInput input=new(){Size=8};
            if(!GetLastInputInfo(ref input)||!Recent(input.Time,mouseAt,now,1100))return false;
        }
        if(keptFocus==0||unchecked(now-guardAt)>65){
            if(!Focus(out var info)||(keptFocus!=0&&info.Focus!=keptFocus))return false;
            if(!Editable(info.Focus)&&info.Caret==0&&!sawBeam&&!(info.Focus==browserHost&&modern?.Armed==true))return false;
            keptFocus=info.Focus;guardAt=now;
        }
        cursor=sawBeam?beam:0;
        return true;
    }
    internal static int TextChecks(){
        if(!ModernEdits.Writable(42,4)||ModernEdits.Writable(42,0)||ModernEdits.Writable(42,0x44)||
           ModernEdits.Writable(42,0x20000004)||ModernEdits.Writable(42,5)||ModernEdits.Writable(9,4))
            throw new Exception("Accessibility edit filter");
        if(!EditorClass("Edit",0)||!EditorClass("RichEditD2DPT",0)||!EditorClass("WindowsForms10.EDIT.app.0",0)||
           EditorClass("Edit",32)||EditorClass("RichEdit50W",0x800)||EditorClass("Button",0)||
           EditorClass("Chrome_WidgetWin_1",0)||Recent(20,20,40,330)||Recent(20,21,24,330)||
           Recent(5,1,400,330)||!Recent(33,0xfffffff0,50,330))throw new Exception("Editor filter");
        using var box=new TextBox();
        if(!Editable(box.Handle))throw new Exception("Native editor excluded");
        int seen=0;
        EditCallback observer=(h,e,w,o,c,t,when)=>{
            if(w==box.Handle&&o==-4&&c==0)seen++;
        };
        nint check=SetWinEventHook(0x800e,0x800e,0,observer,(uint)Environment.ProcessId,0,0);
        if(check==0)throw new Exception("No edit notifications");
        try{
            box.SelectedText="example";
            for(int i=0;i<22&&seen==0;i++){Application.DoEvents();Thread.Sleep(5);}
        }finally{UnhookWinEvent(check);GC.KeepAlive(observer);}
        if(seen==0)throw new Exception("No value-change event from Windows Edit");
        Console.WriteLine("Windows Edit emitted "+seen+" value-change notification(s).");
        box.ReadOnly=true;if(Editable(box.Handle))throw new Exception("Read only");
        box.ReadOnly=false;box.UseSystemPasswordChar=true;if(Editable(box.Handle))throw new Exception("Private field");
        return 0;
    }
}
