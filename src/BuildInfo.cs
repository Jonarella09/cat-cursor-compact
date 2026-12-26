using System.Reflection;
internal static class BuildInfo
{
    static readonly string Version = (typeof(BuildInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(BuildInfo).Assembly.GetName().Version!.ToString(3)).Split('+')[0].Replace("-rc."," RC",StringComparison.Ordinal);
    internal static readonly string Edition="Compact "+Version+" · Direct";
    internal static readonly string Product="Cat Cursor "+Edition;
    internal static readonly string StudioTitle="Coat Studio   /   "+Product;
    internal static readonly string RulesTitle="App rules   /   "+Product;
    internal static string Tray(bool paused,bool hidden)=>Product+(paused?" (paused)":hidden?" (hidden by app rule)":"");
    internal static void Header(ContextMenuStrip menu)
    {
        var title=new ToolStripLabel(Product){AccessibleName=Product,Alignment=ToolStripItemAlignment.Left,
            TextAlign=ContentAlignment.MiddleLeft,Margin=new Padding(0,4,0,4)};
        menu.Items.Add(title);
        menu.Items.Add(new ToolStripSeparator());
    }
    internal static void Verify()
    {
        using var menu=new ContextMenuStrip();
        Header(menu);
        foreach(var state in new[]{Tray(false,false),Tray(true,false),Tray(false,true)}){
            if(!state.StartsWith(Product,StringComparison.Ordinal)||state.Length>63)
                throw new InvalidOperationException("Tray identity or length mismatch");
        }
        if(menu.Items[0].Text!=Product||menu.Items[0].AccessibleName!=Product||!RulesTitle.Contains(Product,StringComparison.Ordinal))
            throw new InvalidOperationException("Product labels disagree.");
        Console.WriteLine($"Tray heading, accessible name, tooltip, paused and excluded states verified for {Product}.");
    }
}
