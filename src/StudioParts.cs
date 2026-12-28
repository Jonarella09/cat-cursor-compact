internal sealed partial class CoatStudio
{
    void Look(double azimuth,double elevation){
        if(!spatial)SwitchView(true);
        Orbit(azimuth,elevation);Zoom(100-zoom);
        if(elevation==-90)status.Text="Underside. Drag to paint the belly. Press Home to face forward.";
    }
    bool seated;
    void SeatBack(){
        if(drawing||panning||turning)return;
        StopWalk();SwitchView(false);seated=true;pan=default;
        foreach(var b in poses)Mark(b,false);
        Orbit(180,22);Zoom(100-zoom);
        status.Text="Seated view. Drag to paint the nape. Scroll to turn. Press 1 to stand.";
    }
    void ShowViews(){
        (string,Action,bool) View(string text,double azimuth,double elevation)=>
            (text,()=>Look(azimuth,elevation),spatial&&yaw==azimuth&&pitch==elevation);
        MenuUnder(viewsMenu,
            View("Front",0,22),View("Three-quarter",33.75,22),
            View("Side facing left",270,0),View("Side facing right",90,0),
            View("Back",180,22),("Seated from behind    4",SeatBack,seated),View("Top",0,90),View("Underside",0,-90));
    }
    void ShowParts(){
        (string,Action,bool) Part(string label,params int[] parts)=>
            (label,()=>FillParts(label,parts),false);
        MenuUnder(fillPart,
            Part("Head and ears",6,7,8),Part("Head only",6),Part("Both ears",7,8),
            Part("Body",0),Part("Tail",5),Part("Front legs",1,2),Part("Back legs",3,4),
            Part("All four legs",1,2,3,4),Part("Whole cat",0,1,2,3,4,5,6,7,8));
    }
    void FillParts(string label,params int[] parts){
        if(drawing||turning||panning)return;
        // Replace only the selected surfaces. A single undo restores the
        // full previous design, including small markings beneath the fill.
        parts=parts.Where(Allowed).ToArray();
        if(parts.Length==0){status.Text="Choose All parts or select the matching region.";return;}
        var keep=ActiveMarks().Where(m=>!parts.Contains(m.Part)).ToList();
        if(keep.Count+parts.Length+(upper?cut:design.Marks.Length-cut)>Pattern.Limit){NoRoom();return;}
        foreach(int part in parts)keep.Add(Spot.Whole(part,paint));
        ReplaceLayer(keep.ToArray());Tool(0);
        status.Text="Filled "+(region==0?label:"selected parts")+" with #"+paint.ToString("X6")+". Ctrl + Z to undo.";
    }
}
