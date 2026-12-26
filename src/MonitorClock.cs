using System.Diagnostics;
using System.Runtime.InteropServices;
using static System.Math;

// Windows SDK layouts, Win32 x64. QPC ticks are shared by DirectComposition
// and Stopwatch. No waiting, per-frame polling, or global timer changes.
// https://learn.microsoft.com/windows/win32/directcomp/compositor-clock/compositor-clock
internal unsafe sealed class MonitorClock
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct Mon { internal uint size; internal int left,top,right,bottom,x,y,w,h; internal uint flags; internal fixed char name[32];}
    [StructLayout(LayoutKind.Sequential)] struct Luid {internal uint lo,hi;}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct SourceName {internal uint type,size; internal Luid luid; internal uint id; internal fixed char name[32];}
    [StructLayout(LayoutKind.Sequential)] struct Path {internal Luid source; internal uint srcId,srcMode,srcFlags; internal Luid target;internal uint tgtId,tgtMode,output,rotate,scale,num,den,scan,avail,tgtFlags,flags;}
    [StructLayout(LayoutKind.Explicit,Size=64)] struct Mode {[FieldOffset(0)]internal uint type; [FieldOffset(32)] internal uint vnum; [FieldOffset(36)] internal uint vden;}
    [StructLayout(LayoutKind.Sequential)] struct Frame {internal long start,target,period;}
    [StructLayout(LayoutKind.Sequential)] struct Target {internal Luid display,render; internal uint sourceId,targetId,uid;}
    [StructLayout(LayoutKind.Sequential)] struct Stats { internal uint presents,refreshes,virtuals;internal long time;}
    [StructLayout(LayoutKind.Sequential)] struct TargetStats { internal uint outstanding;internal long presentTime,vblankDuration; internal Stats presented,completed;}
    [DllImport("user32.dll", ExactSpelling=true)] static extern bool GetMonitorInfoW(nint handle,ref Mon mon);
    [DllImport("user32.dll", ExactSpelling=true)] static extern bool EnumDisplaySettingsW(string device,int mode,byte* devmode);
    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags,out uint paths,out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags,ref uint paths,Path* pp,ref uint modes,Mode* pm,nint current);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref SourceName src);
    [DllImport("dcomp.dll")] static extern int DCompositionGetFrameId(int type,out ulong id);
    [DllImport("dcomp.dll")] static extern int DCompositionGetStatistics(ulong id,out Frame f,uint count,Target* t,out uint actual);
    [DllImport("dcomp.dll")] static extern int DCompositionGetTargetStatistics(ulong id,ref Target t,out TargetStats s);
    static readonly long Freq=Stopwatch.Frequency;
    internal long Period{get;private set;}
    internal long Anchor{get;private set;}
    internal double DisplayHz{get;private set;}
    internal double Hz{get;private set;}
    internal bool Locked{get;private set;}
    internal string Device{get;private set;}="";
    Path path;
    bool matched,available=OperatingSystem.IsWindowsVersionAtLeast(10,0,22000),syncToGrid;
    long sampleAfter,lead;
    internal int Sampling=2; // Timed 144 Hz benchmark uses the late profile. Overlay reads user preference.
    void PathForMonitor(){
        if(GetDisplayConfigBufferSizes(2,out uint n,out uint m)!=0||n is 0 or >128||m is 0 or >512)return;
        Path* paths=stackalloc Path[(int)n];Mode* modes=stackalloc Mode[(int)m];
        if(QueryDisplayConfig(2,ref n,paths,ref m,modes,0)!=0)return;
        for(int i=0;i<n;i++){
            Path p=paths[i];
            SourceName source=new(){type=1,size=(uint)sizeof(SourceName),luid=p.source,id=p.srcId};
            if(DisplayConfigGetDeviceInfo(ref source)!=0||!new ReadOnlySpan<char>(source.name,32).TrimEnd('\0').Equals(Device,StringComparison.OrdinalIgnoreCase))continue;
            path=p;matched=true;
            if(p.den!=0)DisplayHz=(double)p.num/p.den;
            if(p.tgtMode<m&&modes[p.tgtMode].type==2&&modes[p.tgtMode].vden!=0){
                Mode mode=modes[p.tgtMode];
                double physical=(double)mode.vnum/mode.vden;
                if(Abs(physical-DisplayHz)<.75||DisplayHz==0)DisplayHz=physical;
            }
            return;
        }
    }
    internal void Select(nint monitor,int cap,bool sync){
        var m=new Mon{size=(uint)sizeof(Mon)};
        DisplayHz=0;matched=false;Device="";
        cap=Clamp(cap,20,1000);
        if(GetMonitorInfoW(monitor,ref m)){
            Device=new string(m.name);
            PathForMonitor();
            if(DisplayHz is <20 or >1000){
                byte* buffer=stackalloc byte[220];new Span<byte>(buffer,220).Clear();*(ushort*)(buffer+68)=220;
                if(EnumDisplaySettingsW(Device,-1,buffer))DisplayHz=*(uint*)(buffer+184);
            }
        }
        if(!(DisplayHz>=20&&DisplayHz<=1000))DisplayHz=0;
        double requested=sync&&DisplayHz>0?Min(cap,DisplayHz):cap;
        syncToGrid=sync&&matched&&DisplayHz>=20&&Abs(requested-DisplayHz)<.2;
        nominal=Period=(long)Round(Freq/requested);
        Hz=requested;Anchor=0;Locked=false;
        if(syncToGrid)Sample(Stopwatch.GetTimestamp());
    }
    long nominal;
    // Query the most recently completed compositor frame. Windows may have
    // predicted a target vsync even when completedStats is empty, especially
    // on a second display where the desktop has not changed recently.
    bool ReadTarget(long now,out long stamp,out long interval){
        stamp=interval=0;
        if(!available)return false;
        try{
            if(DCompositionGetFrameId(2,out ulong id)!=0)return false;
            Target* targets=stackalloc Target[32];
            if(DCompositionGetStatistics(id,out _,32,targets,out uint count)!=0||count>32)return false;
            for(int i=0;i<count;i++){
                Target t=targets[i];
                if(t.display.lo!=path.target.lo||t.display.hi!=path.target.hi||
                   t.sourceId!=path.srcId||t.targetId!=path.tgtId)continue;
                if(DCompositionGetTargetStatistics(id,ref t,out var s)!=0)continue;
                interval=s.vblankDuration;
                if(interval<=0||Abs(interval-nominal)>nominal/100)return false;
                stamp=Max(s.completed.time,s.presented.time);
                return stamp>0&&stamp>=now-Freq/5&&stamp<=now+2*interval;
            }
        }catch(EntryPointNotFoundException){available=false;}
        catch(DllNotFoundException){available=false;}
        return false;
    }
    void Sample(long now){
        sampleAfter=now+Freq/2;
        if(!ReadTarget(now,out long phase,out long interval)){
            Locked=false;Anchor=0;Period=nominal;
            Hz=(double)Freq/Period;
            return;
        }
        Anchor=phase;Period=interval;
        Hz=(double)Freq/Period;
        // Classic, midpoint and late sampling. At 60 Hz retain classic timing.
        lead=Hz<115?interval/6:Sampling switch{1=>interval/2,2=>interval*3/4,_=>interval/6};
        Locked=true;
    }
    internal long Next(long now,long prior){
        if(syncToGrid&&now>=sampleAfter)Sample(now);
        long dt=Period;
        bool reset=prior<=0||now<prior||now-prior>=dt;
        long deadline=reset?now+dt:Max(prior+dt,now+dt/2);
        if(!Locked)return deadline;
        long delta=(Anchor+lead-deadline)%dt;
        if(delta>dt/2)delta-=dt;
        if(delta< -dt/2)delta+=dt;
        // Ease in small phase corrections after a late wake. Never schedule
        // a backlog of overdue frames. A click may reset the grid immediately.
        long limit=reset?dt/2:dt/28;
        return Max(now+dt/2,deadline+Clamp(delta,-limit,limit));
    }
}

