using System.Windows.Automation;
using System.Threading;
using System.Runtime.InteropServices;

// One MTA worker manages this subscription. Avoid walking trees, text ranges
// and value events carrying document content. Only the focused field qualifies.
internal sealed class ModernEdits:IDisposable {
    readonly AutoResetEvent changed=new(false);
    readonly Action<nint,int> signal;
    readonly object gate=new();
    nint requested;
    int ticket;
    bool stopping;
    volatile int listening,legacy;
    int pending;
    // This API identifies an accessibility node from an edit notification.
    // Request the role and state flags only. Never request its value.
    [DllImport("oleacc.dll")]
    static extern int AccessibleObjectFromEvent(nint hwnd,int obj,int child,
        [MarshalAs(UnmanagedType.Interface)]out Accessibility.IAccessible node,
        [MarshalAs(UnmanagedType.Struct)]out object part);
    internal static bool Writable(int role,int state){
        const int disabled=1,focused=4,readOnly=0x40,invisible=0x8000,secret=0x20000000;
        return role==0x2a&&(state&(disabled|focused|readOnly|invisible|secret))==focused;
    }
    internal void ValueEvent(nint source,int child){
        nint host;int id;
        lock(gate){
            if(stopping||requested==0||pending!=0)return;
            host=requested;id=ticket;pending=1;
        }
        ThreadPool.QueueUserWorkItem(_=>{
            try{
                ForegroundWatch.GetWindowThreadProcessId(host,out uint owner);
                ForegroundWatch.GetWindowThreadProcessId(source,out uint sender);
                if(owner==0||sender!=owner)return;
                if(AccessibleObjectFromEvent(source,-4,child,out var node,out var part)!=0||node==null)return;
                if(node.get_accRole(part) is not int role||node.get_accState(part) is not int state||!Writable(role,state))return;
                lock(gate){
                    if(stopping||ticket!=id)return;
                    legacy=-id;
                }
                signal(host,-id);
            }catch(Exception){/* A provider may disappear between the event and lookup. */}
            finally{lock(gate)pending=0;}
        });
    }
    internal bool Armed=>listening!=0||legacy!=0;
    internal bool Current(int id)=>id!=0&&(listening==id||legacy==id);
    internal ModernEdits(Action<nint,int> onEdit){
        signal=onEdit;
        var thread=new Thread(Worker){Name="Cat Cursor editor events",IsBackground=true,Priority=ThreadPriority.BelowNormal};
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }
    internal void Focus(nint target){
        lock(gate){
            if(stopping)return;
            requested=target;ticket=ticket==int.MaxValue?1:ticket+1;listening=legacy=0;
            changed.Set();
        }
    }
    public void Dispose(){lock(gate){if(stopping)return;stopping=true;listening=legacy=0;changed.Set();}}
    static bool Eligible(AutomationElement el,uint owner){
        var c=el.Current;
        if(c.ProcessId!=owner||!c.HasKeyboardFocus||!c.IsEnabled||c.IsPassword)return false;
        var type=c.ControlType;
        if(type!=ControlType.Edit&&type!=ControlType.Document&&type!=ControlType.ComboBox)return false;
        var ro=el.GetCurrentPropertyValue(ValuePattern.IsReadOnlyProperty,true);
        if(ro is bool flag)return !flag;
        if(!el.TryGetCurrentPattern(TextPattern.Pattern,out var pattern))return false;
        // Request only the read-only bit, never the text.
        return ((TextPattern)pattern).DocumentRange.GetAttributeValue(TextPattern.IsReadOnlyAttribute) is false;
    }
    void Worker(){
        AutomationElement? field=null;
        AutomationEventHandler? handler=null;
        void Unsubscribe(){
            if(field!=null&&handler!=null){
                try{Automation.RemoveAutomationEventHandler(TextPattern.TextChangedEvent,field,handler);}
                catch(Exception){/* A closing provider can already have disappeared. */}
            }
            field=null;handler=null;
        }
        try{
            while(true){
                changed.WaitOne();
                // Merge focus events and the corresponding mouse release.
                while(changed.WaitOne(22)){}
                Unsubscribe();
                nint handle;int id;
                lock(gate){if(stopping)break;handle=requested;id=ticket;}
                if(handle==0)continue;
                try{
                    ForegroundWatch.GetWindowThreadProcessId(handle,out uint owner);
                    if(owner==0)continue;
                    var element=AutomationElement.FocusedElement;
                    if(element==null||!Eligible(element,owner))continue;
                    field=element;
                    handler=(sender,_)=>{
                        if(!Current(id))return;
                        try{
                            if(sender is not AutomationElement source||!Automation.Compare(source,element))return;
                            if(!Eligible(element,owner)||!Current(id))return;
                            signal(handle,id);
                        }catch(Exception){/* Drop a notification from an invalidated element. */}
                    };
                    Automation.AddAutomationEventHandler(TextPattern.TextChangedEvent,element,TreeScope.Element,handler);
                    lock(gate){if(!stopping&&ticket==id)listening=id;}
                }catch(Exception){Unsubscribe();}
            }
        }finally{Unsubscribe();changed.Dispose();}
    }
}
