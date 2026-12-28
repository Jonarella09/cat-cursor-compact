using System.Diagnostics;
using static Native;
internal sealed partial class Overlay {
    const int EditorChanged=0x8000+188,EditArrived=0x8000+189;
    EditCallback? changedFocus;
    nint focusEvents,browserHost;
    ModernEdits? modern;
    int modernTicket;
    bool rescan;
    long lastTapRequest,lastTapFrame;
    internal int TypingStatus(){
        long now=Stopwatch.GetTimestamp();
        if(!Enabled)return 1;
        if(hideTyping)return 2;
        if(quiet)return 3;
        if(Precision)return 4;
        if(Options.NoTypingPaws)return 5;
        if(lastTapFrame>0&&now-lastTapFrame<Stopwatch.Frequency)return 7;
        if(lastTapRequest>0&&now-lastTapRequest<Stopwatch.Frequency)return 6;
        return 0;
    }
    void RefreshEditor(){
        if(focusEvents!=0&&Enabled&&!rescan)rescan=PostMessageW(Handle,EditorChanged,0,0);
    }
    static unsafe bool ModernHost(nint window){
        char* data=stackalloc char[128];
        int n=GetClassNameW(window,data,128);
        if(n<=0)return false;
        var s=new ReadOnlySpan<char>(data,n);
        return s.StartsWith("Chrome_")||s.StartsWith("Mozilla")||s.StartsWith("HwndWrapper")||
            s.StartsWith("Windows.UI.")||s.StartsWith("Microsoft.UI.")||s.StartsWith("WinUIDesktop")||
            s.StartsWith("ApplicationFrame")||s.StartsWith("DesktopWindowContentBridge");
    }
    void SelectEditor(){
        rescan=false;
        nint next=Enabled&&focusEvents!=0&&Focus(out var info)&&ModernHost(info.Focus)?info.Focus:0;
        if(next==0&&browserHost==0)return;
        browserHost=next;
        if(next!=0&&modern==null){
            nint owner=Handle;
            modern=new ModernEdits((hw,id)=>PostMessageW(owner,EditArrived,hw,id));
        }
        modern?.Focus(next);
    }
    void ModernChange(nint target,int id){
        if(!Enabled||target==0||target!=browserHost||modern?.Current(id)!=true||left||right||inPopup||typing)return;
        if(!Focus(out var info)||info.Focus!=target)return;
        StartTaps(target,id,unchecked((uint)Environment.TickCount));
    }
}
