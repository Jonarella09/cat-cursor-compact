using System.Text.Json.Serialization;

// Each null follows the global setting. Keep the value independent of the app identity
// so switching between two equivalent profiles never rebuilds the animation surface.
internal readonly record struct AppProfile(int? NormalSize=null, int? MenuSize=null, int? FrameCap=null,
    bool? HideWhileTyping=null, bool? ReducedMotion=null, bool? CursorDot=null,Coat? Skin=null,int? Style=null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] bool HideFullscreen=false)
{
    internal bool Valid => (NormalSize is null or >= CursorSizes.Min and <= CursorSizes.Max)
        && (MenuSize is null or >= CursorSizes.Min and <= CursorSizes.Max)
        && (FrameCap is null or 60 or 72 or 120 or 144)
        && (Skin is null||Skin!=Coat.Custom&&Enum.IsDefined(Skin.Value))&&(Style is null or >=0 and <=6);
}

internal sealed record AppProfileRule(AppRule App, AppProfile Settings);

// Keep the app match separate from the window bounds, which can change without a focus event.
internal readonly record struct AppProfileMatch(AppProfile Profile,bool Excluded,bool WatchFullscreen)
{
    internal (bool Hidden,AppProfile Profile) Resolve(bool full)=>(Excluded||WatchFullscreen&&full,Profile);
}

// Build once per reload. No enumeration, Shell queries or string construction per frame.
internal sealed class AppProfileIndex
{
    readonly HashSet<string> hidden=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,AppProfile> profiles=new(StringComparer.OrdinalIgnoreCase);
    readonly bool HideFullscreen;
    internal bool HasApps=>hidden.Count!=0||profiles.Count!=0;
    internal bool Any=>HideFullscreen||HasApps;

    internal AppProfileIndex(Rules rules)
    {
        HideFullscreen=rules.HideFullscreen;
        foreach(var app in rules.Hidden)hidden.Add(app.Id);
        foreach(var rule in rules.Profiles)profiles.TryAdd(rule.App.Id,rule.Settings);
    }

    // A package may refine a broad executable profile. A hide rule always wins,
    // even if the matching profile uses a more specific identity.
    internal AppProfileMatch Match(string id,string exe,string host)
    {
        bool excluded=hidden.Contains(id)||hidden.Contains(exe)||hidden.Contains(host);
        if(!profiles.TryGetValue(id,out var profile)&&!profiles.TryGetValue(exe,out profile))
            profiles.TryGetValue(host,out profile);
        return new(profile,excluded,!excluded&&(HideFullscreen||profile.HideFullscreen));
    }
    internal (bool Hidden,AppProfile Profile) Resolve(string id,string exe,string host,bool full)
        =>Match(id,exe,host).Resolve(full);
}