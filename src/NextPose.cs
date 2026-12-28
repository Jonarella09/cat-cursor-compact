
// A three-pose horizon for authored loops. A foreground miss always asks
// for that exact pose. The speculative worker never touches renderer state.
internal static class NextPose {
    sealed class Slot {
        internal uint[] Pixels=new uint[180*180];
        internal int Bank=-1,Key=-1,X,Y;
        internal Rectangle Box;
        internal CoatSource Coat;
    }
    static readonly object sync=new();
    static readonly Slot?[] slots=new Slot[8];
    static int bank=-1,key,direction=1,epoch,fg;
    static CoatSource coat;
    static bool closing;
    static int lastBank=-1,lastKey=-1;
    static int fadeKey=-1;
    internal static void Fade(int k,CoatSource c){
        lock(sync){
            if(!closing&&c==coat&&bank==0&&fadeKey==-1)fadeKey=k;
        }
    }
    static Thread? worker;
    internal static int Ready,Miss,Made,Errors;
    internal static bool Valid(int serial){lock(sync)return !closing&&epoch==serial&&fg==0;}
    internal static void Land(int k,CoatSource c){lock(sync){if(!closing&&Lookup(2,k,c)==null)Ask(2,k,c);}}
    // A direct prefix makes time for the next few frames to be solved.
    // Never cross the boundary into another gesture or another heading.
    internal static void PrepareAction(int b,int first,CoatSource c){
        lock(sync){
            if(closing||Lookup(b,first,c)!=null||(bank==b&&key==first-1&&coat==c))return;
            lastBank=-1;
            Ask(b,first-1,c);
        }
    }
    static int Forecast(int bank,int key,int delta){
        if(bank is 9 or 10 or 11){
            int span=bank==9?128:bank==10?80:112;
            int local=key%span;
            int begin=bank==9&&local>=32?32:0;
            int end=bank==9&&local<32?32:span;
            int target=local+delta;
            return target>=end||target<begin?-1:key+delta;
        }
        int n=bank==0?948:576;
        int pos=key%n, low=0,high=n;
        if(bank==0){
            if(pos>=428)low=428;
            else if(pos>=124){low=124;high=428;}
            else if(pos>=60){low=60;high=124;}
            else high=60;
        }
        int phase=pos+delta;
        if(bank==0&&low!=428&&(phase<low||phase>=high))return -1;
        if(phase>=high)phase-=high-low;
        if(phase<low)phase+=high-low;
        return key-pos+phase;
    }
    static Slot? Lookup(int b,int k,CoatSource c){
        var r=slots[k&7];return r!=null&&r.Bank==b&&r.Key==k&&r.Coat==c?r:null;
    }
    static void Ask(int b,int k,CoatSource c){
        direction=lastBank==b&&k==Forecast(b,lastKey,-1)?-1:1;
        if(b!=2&&lastBank==b&&Math.Abs(lastKey-k)>4&&Math.Abs(lastKey-k)<500){lastKey=k;epoch++;bank=-1;return;}
        lastBank=b;lastKey=k;
        bank=b;key=k;coat=c;epoch++;
        if(worker==null){
            worker=new Thread(Work){Name="Cat pose preparation",IsBackground=true,Priority=ThreadPriority.BelowNormal};
            worker.Start();
        }
        Monitor.PulseAll(sync);
    }
    internal static void Get(int b,int k,CoatSource c,Span<uint> dst,out int x,out int y,out Rectangle box){
        bool loop=b is 0 or 3 or 4 or 9 or 10 or 11;
        int serial;
        lock(sync){
            if(closing)throw new ObjectDisposedException(nameof(NextPose));
            if((loop||b==2)&&Lookup(b,k,c) is Slot s){
                s.Pixels.AsSpan().CopyTo(dst);
                x=s.X;y=s.Y;box=s.Box;Ready++;
                if(loop)Ask(b,k,c);return;
            }
            bank=-1;if(!loop)fadeKey=-1;serial=++epoch;fg++;
        }
        try{
            DrawWorker.RenderOne(b,k,c,dst,out x,out y,out box);
        }finally{
            lock(sync){fg--;Monitor.PulseAll(sync);}
        }
        lock(sync){Miss++;if(loop&&!closing&&serial==epoch)Ask(b,k,c);}
    }
    // A speculative render can fail or be interrupted during shutdown.
    // Only the current request may cancel the active forecast.
    static void Failed(int serial,Exception ex,bool cancel){
        System.Diagnostics.Debug.WriteLine(ex);
        lock(sync){
            if(closing)return;
            Errors++;
            if(cancel&&epoch==serial)bank=-1;
        }
    }
    static void Work(){
        var back=new Slot();
        int seen=-1;
        while(true){
            int b,k,dir;CoatSource c;
            lock(sync){
                while(!closing&&(bank<0||seen==epoch||fg!=0))Monitor.Wait(sync);
                if(closing)return;
                seen=epoch;b=bank;k=key;dir=direction;c=coat;
            }
            if(b==0){
                int fk;
                lock(sync){fk=fadeKey;}
                if(fk>=0){
                    lock(DrawWorker.Access){
                        if(Valid(seen)){
                            try{
                                DrawWorker.RenderOne(8,fk,c,back.Pixels,out _,out _,out _);
                                lock(sync){if(epoch==seen&&fadeKey==fk)fadeKey=-2;Made++;}
                            }catch(Exception ex){Failed(seen,ex,false);}
                        }
                    }
                }
            }
            for(int i=1;i<=(b==2?1:3);i++){
                int next=b==2?k:Forecast(b,k,i*dir);
                if(next<0)break;
                lock(sync){
                    if(closing)return;
                    if(epoch!=seen||fg!=0)break;
                    if(Lookup(b,next,c)!=null)continue;
                }
                try{
                    lock(DrawWorker.Access){
                        if(!Valid(seen))break;
                        DrawWorker.RenderOne(b,next,c,back.Pixels,out back.X,out back.Y,out back.Box);
                    }
                }catch(Exception ex){
                    Failed(seen,ex,true);break;
                }
                lock(sync){
                    Made++;
                    if(closing)return;
                    if(seen!=epoch||fg!=0||b!=bank||c!=coat)break;
                    back.Bank=b;back.Key=next;back.Coat=c;
                    int s=next&7;var old=slots[s];slots[s]=back;back=old??new Slot();
                }
            }
        }
    }
    internal static void Reset(bool stop){
        lock(sync){bank=lastBank=fadeKey=-1;epoch++;Array.Clear(slots);coat=default;if(stop)closing=true;Monitor.PulseAll(sync);}
        if(stop&&worker!=null&&!worker.Join(1500)){
            DrawWorker.AbortPending();worker.Join(1000);
        }
    }
}
