using System.Diagnostics;

// UI thread only. Both WM_INPUT and GetAsyncKeyState describe physical buttons.
// Merge them before mapping to the user's primary/secondary paws.
internal sealed class MouseState
{
    struct Button
    {
        internal bool Held;
        bool rawDown, awaitLow;
        long lastHigh, released, pollReleased;

        internal int Raw(int bits, long now)
        {
            int edges=0;
            // If the whole tap was already seen through polling, a delayed
            // matching DOWN is an acknowledgement. A raw UP always ends this
            // match, so complete raw double taps have no minimum interval.
            if(pollReleased!=0 && now-pollReleased<Stopwatch.Frequency/40)bits&=~1;
            if((bits&3)!=0)pollReleased=0;
            if((bits&1)!=0){
                if(!Held)edges=1;
                Held=rawDown=true;
                lastHigh=now;
                awaitLow=false;
            }
            if((bits&2)!=0){
                if(Held)edges|=2;
                Held=rawDown=false;
                awaitLow=true;
                released=now;
            }
            return edges;
        }

        internal int Poll(bool down, bool initial, bool moving, long now, long lastRaw)
        {
            if(!Held){
                // Resuming over an existing press isn't a new click. A stale high
                // sample after raw UP must not start a second animation, either.
                if(!down){awaitLow=false;return 0;}
                if(initial || released!=0 && now-released<Stopwatch.Frequency/40)awaitLow=true;
                if(awaitLow)return 0;
                Held=true;
                pollReleased=0;
                lastHigh=now;
                return 1;
            }
            if(down){lastHigh=now;return 0;}
            // A move/size loop can sustain a real hold but can also come from the
            // keyboard, so it never creates one. Raw UP always wins immediately.
            if(moving)return 0;
            if(rawDown){
                // GetAsyncKeyState can report zero during foreground transitions.
                // Keep an unpollable raw drag alive while packets still arrive.
                if(now-Math.Max(lastHigh,lastRaw)<Stopwatch.Frequency/8)return 0;
                // A resumed poll of the same held button is not a fresh click.
                awaitLow=true;released=now;
            }
            else pollReleased=now;
            Held=rawDown=false;
            return 2;
        }
    }

    Button physicalL, physicalR;
    UInt128 packets;
    int count, wheel;
    long lastRaw;
    bool started, middle;
    internal bool Left {get; private set;}
    internal bool Right {get; private set;}
    internal bool Pending=>count!=0 || wheel!=0;

    internal void Reset()
    {
        physicalL=physicalR=default;
        Left=Right=started=middle=false;
        packets=0;
        count=wheel=0;
        lastRaw=0;
    }

    internal void Raw(int bits, long now)
    {
        lastRaw=now;
        bits&=63;
        if(bits==0)return;
        // Keep complete taps between paints. Bound work after a stalled UI thread.
        if(count==16){packets>>=8;count--;}
        packets|=(UInt128)(uint)bits<<(8*count++);
    }

    internal bool Horizontal {get;private set;}
    internal void Wheel(int delta,bool horizontal=false){
        if(delta==0)return;
        if(horizontal!=Horizontal)wheel=0;
        Horizontal=horizontal;
        wheel=(int)Math.Clamp((long)wheel+delta,-32768,32767);
    }
    internal int TakeWheel(){int delta=wheel;wheel=0;return delta;}

    internal int Sample(long now, bool swapped, bool physicalLeft, bool physicalRight, bool movingWindow)
    {
        int flags=0;
        while(count!=0){
            int bits=(int)(packets&63);
            // Another press gets another render. Never time-debounce real edges.
            if(flags!=0 && (bits&21)!=0)break;
            packets>>=8;
            count--;
            if((bits&16)!=0&&!middle){flags|=16;middle=true;}
            if((bits&32)!=0)middle=false;
            flags|=physicalL.Raw(bits,now) | physicalR.Raw(bits>>2,now)<<2;
        }
        // A poll describes the newest state, possibly ahead of our queued edges.
        if(count==0){
            flags|=physicalL.Poll(physicalLeft,!started,!swapped&&movingWindow,now,lastRaw);
            flags|=physicalR.Poll(physicalRight,!started,swapped&&movingWindow,now,lastRaw)<<2;
        }
        started=true;
        Left=swapped?physicalR.Held:physicalL.Held;
        Right=swapped?physicalL.Held:physicalR.Held;
        return swapped?((flags&3)<<2)|((flags&12)>>2)|(flags&16):flags;
    }
}
