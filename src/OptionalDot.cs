using System.Runtime.InteropServices;

// Invoked only from the explicit tray checkbox. Never saves preferences to the registry.
internal sealed class OptionalDot : IDisposable
{
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern nint LoadImageW(nint inst,string file,uint type,int width,int height,uint flags);
    [DllImport("user32.dll",SetLastError=true)]
    static extern bool SetSystemCursor(nint cursor,uint role);
    [DllImport("user32.dll",SetLastError=true)]
    static extern bool SystemParametersInfoW(uint action,uint param,nint data,uint options);
    internal const int Default=0xff5132,Read=27,Set=28;
    internal int Rgb{get;private set;}=Default;
    static string Source=>Path.Combine(AppContext.BaseDirectory,"Coral-Dot.cur");
    [DllImport("user32.dll")]static extern bool DestroyCursor(nint h);
    internal bool Recolor(int rgb){
        if((uint)rgb>0xffffff)return false;
        if(rgb==Rgb)return true;
        if(Active&&!Apply(rgb))return false;
        Rgb=rgb;return true;
    }
    // Recolor only the coral-to-white coverage ramp. Leave the original
    // black outline, AND mask, DPI directory and hotspot bytes intact.
    static void Tint(byte[] data,int rgb){
        if(data.Length!=204702||BitConverter.ToInt32(data)!=0x20000||BitConverter.ToUInt16(data,4)!=9)throw new InvalidDataException();
        for(int k=0;k<9;k++){
            int e=6+16*k,w=data[e],start=BitConverter.ToInt32(data,e+12);
            if(w!=data[e+1]||w<32||w>128||start<150||start>data.Length-40-4*w*w||
                BitConverter.ToInt32(data,start)!=40||BitConverter.ToInt16(data,start+14)!=32)throw new InvalidDataException();
            for(int j=start+40,end=j+w*w*4;j<end;j+=4){
                if(data[j+3]!=255||data[j+2]!=255||data[j]>=255||data[j]<50)continue;
                int weight=255-data[j];
                for(int c=0;c<3;c++)data[j+c]=(byte)(255-((255-((rgb>>(8*c))&255))*weight+102)/205);
            }
        }
    }
    static nint Load(int rgb){
        if(rgb==Default)return LoadImageW(0,Source,2,0,0,0x50);
        var data=File.ReadAllBytes(Source);Tint(data,rgb);
        var path=Path.Combine(Path.GetTempPath(),"CatCursor-"+Guid.NewGuid().ToString("N")+".cur");
        using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.Read)){
            try{file.Write(data);file.Flush();}
            catch{file.Close();File.Delete(path);throw;}
        }
        try{return LoadImageW(0,path,2,0,0,0x50);}
        finally{try{File.Delete(path);}catch(Exception e)when(e is IOException or UnauthorizedAccessException){}}
    }
    static bool Apply(int rgb){
        try{
            nint cursor=Load(rgb);
            return cursor!=0&&SetSystemCursor(cursor,32512);
        }catch(Exception e)when(e is IOException or InvalidDataException or UnauthorizedAccessException){return false;}
    }
    internal static int Check(){
        var original=File.ReadAllBytes(Source);
        foreach(int rgb in new[]{Default,0,0xffffff,0x00bfde,0x8412ef}){
            var data=(byte[])original.Clone();Tint(data,rgb);
            if(!data.AsSpan(0,150).SequenceEqual(original.AsSpan(0,150)))throw new Exception("Directory changed");
            for(int k=0;k<9;k++){
                int e=6+k*16,w=data[e],at=BitConverter.ToInt32(data,e+12)+40;
                int x=BitConverter.ToUInt16(data,e+4),y=BitConverter.ToUInt16(data,e+6);
                if((BitConverter.ToInt32(data,at+4*((w-1-y)*w+x))&0xffffff)!=rgb)throw new Exception("Dot center");
                for(int i=at;i<at+4*w*w;i+=4)if(original[i+3]!=data[i+3]||original[i+2]!=255&&BitConverter.ToInt32(data,i)!=BitConverter.ToInt32(original,i))throw new Exception("Alpha or outline changed");
            }
            nint cursor=Load(rgb);if(cursor==0||!DestroyCursor(cursor))throw new Exception("Windows cursor load");
            var prefs=new Preferences(DotColor:rgb);
            if(System.Text.Json.JsonSerializer.Deserialize<Preferences>(System.Text.Json.JsonSerializer.Serialize(prefs))?.DotColor!=rgb)throw new Exception("Color save");
        }
        Console.WriteLine("Checked five colors at nine sizes, hotspot RGB, header, alpha, borders, preference round trips and native loads. No system cursor replaced.");return 0;
    }
    public bool Active{get;private set;}
    public bool TryChange(bool requested){
        if(requested==Active)return true;
        if(requested){
            if(!Apply(Rgb))return false; // OCR_NORMAL. Windows consumes the handle.
        }else if(!SystemParametersInfoW(0x57,0,0,0))return false;
        Active=requested;
        return true;
    }
    public void Dispose(){
        if(Active&&!TryChange(false))
            MessageBox.Show("Windows could not reload the saved pointers. Reapply your saved scheme in Mouse Properties → Pointers.","Cat Cursor",MessageBoxButtons.OK,MessageBoxIcon.Warning);
    }
}
