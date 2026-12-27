using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

internal static partial class DirectUpdate
{
    internal const string Bundle="CatCursorCompact-Offline-Setup-x64.zip";
    const string Kit="Cat Cursor Offline Kit",Product="Cat Cursor Compact";
    const string Known3="CD706D4F80086D79B51F9FB215147530E83A921F2C3638DF7CC4AFD2CDC79EBD";
    const long MiB=1024*1024;
    internal record Asset(Uri Url,long Size,string Hash);
    static void Require(bool ok,string message){if(!ok)throw new InvalidDataException(message);}
    static string Hash(string path){
        using var input=File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(input));
    }
    internal static Asset ReadAsset(JsonElement r,Version version,string package){
        Require(Allowed(version,package),"Unexpected Windows ZIP.");
        string tag="v"+version;
        Require(!r.GetProperty("draft").GetBoolean()&&!r.GetProperty("prerelease").GetBoolean()&&
            r.GetProperty("tag_name").GetString()==tag,"The selected release is no longer stable.");
        var assets=r.GetProperty("assets").EnumerateArray().Where(v=>v.GetProperty("name").GetString()==package).Take(2).ToArray();
        Require(assets.Length==1,"Expected one Windows setup ZIP.");
        var a=assets[0];
        var size=a.GetProperty("size").GetInt64();
        var url=new Uri($"https://github.com/{StableRelease.Official}/releases/download/{tag}/{package}");
        Require(a.GetProperty("state").GetString()=="uploaded"&&size>0&&size<=512*MiB&&
                a.GetProperty("browser_download_url").GetString()==url.AbsoluteUri,"The official ZIP is unavailable.");
        string digest=a.GetProperty("digest").GetString()??"";
        Require(digest.Length==71&&digest.StartsWith("sha256:",StringComparison.Ordinal)&&digest[7..].All(char.IsAsciiHexDigit),
            "GitHub has no valid SHA-256 for this ZIP.");
        string hash=digest[7..].ToUpperInvariant();
        Require(version!=new Version(3,0,0)||hash==Known3,"The 3.0.0 ZIP differs from the tested build.");
        return new(url,size,hash);
    }
    static async Task Fetch(Version version,string package,string file,Action<int,string> report,CancellationToken token){
        using var http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,AutomaticDecompression=DecompressionMethods.None}){
            Timeout=TimeSpan.FromSeconds(35),MaxResponseContentBufferSize=2*MiB};
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"CatCursorCompact/{typeof(BuildInfo).Assembly.GetName().Version!.ToString(3)}");
        string api="https://api.github.com/repos/"+StableRelease.Official;
        using var meta=JsonDocument.Parse(await http.GetByteArrayAsync(api,token));
        var repo=meta.RootElement;
        Require(repo.GetProperty("id").GetInt64()==StableRelease.RepoId&&repo.GetProperty("owner").GetProperty("id").GetInt64()==StableRelease.OwnerId&&
                repo.GetProperty("full_name").GetString()==StableRelease.Official,"The update repository identity changed.");
        using var release=JsonDocument.Parse(await http.GetByteArrayAsync($"{api}/releases/tags/v{version}",token));
        var asset=ReadAsset(release.RootElement,version,package);
        Uri current=asset.Url;
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(12));
        token=deadline.Token;
        for(int i=0;i<=3;i++){
            using var response=await http.GetAsync(current,HttpCompletionOption.ResponseHeadersRead,token);
            if((int)response.StatusCode is 301 or 302 or 303 or 307 or 308){
                var dest=response.Headers.Location;
                if(dest==null||!dest.IsAbsoluteUri||dest.Scheme!="https"||!dest.IsDefaultPort||dest.UserInfo!=""||
                    dest.Host is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com" or "github.com"))
                    throw new InvalidDataException("GitHub redirected to an unexpected host.");
                current=dest;continue;
            }
            response.EnsureSuccessStatusCode();
            Require(response.Content.Headers.ContentLength is not long length||length==asset.Size,"Unexpected download length.");
            await using var input=await response.Content.ReadAsStreamAsync(token);
            await using var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true);
            using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] block=new byte[131072];long total=0;int last=-1;
            int n;
            while((n=await input.ReadAsync(block,token))!=0){
                total+=n;Require(total<=asset.Size,"The download is larger than the release.");
                digest.AppendData(block,0,n);await output.WriteAsync(block.AsMemory(0,n),token);
                int percent=(int)(total*32/asset.Size);
                if(percent!=last){report(2+percent,$"Downloading   {total/1e6:F1} / {asset.Size/1e6:F1} MB");last=percent;}
            }
            Require(total==asset.Size&&Convert.ToHexString(digest.GetHashAndReset())==asset.Hash,"Download verification failed. Keep the current version.");
            report(35,"Verified GitHub ZIP and SHA-256");return;
        }
        throw new InvalidDataException("Too many redirects.");
    }

    internal static string SafePath(string dir,string relative){
        string[] parts=relative.Split('/');
        Require(parts.All(p=>p.Length>0&&p!="."&&p!=".."&&!p.EndsWith('.')&&!p.EndsWith(' ')&&
            !p.Any(c=>c<' '||"\\:*?\"<>|".Contains(c))&&!System.Text.RegularExpressions.Regex.IsMatch(p,
            @"^(?:con|prn|aux|nul|com\d|lpt\d)(?:\.|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase)),
                "Invalid path in the update.");
        string root=Path.GetFullPath(dir)+Path.DirectorySeparatorChar;
        string full=Path.GetFullPath(Path.Combine(root,relative));
        Require(full.StartsWith(root,StringComparison.OrdinalIgnoreCase),"Unexpected location in the update.");
        return full;
    }
    internal static void Unpack(string zip,string dir,CancellationToken token){
        using var source=ZipFile.OpenRead(zip);
        long total=0;
        Require(source.Entries.Count is >0 and <=4096,"Unexpected package contents.");
        foreach(var entry in source.Entries){
            token.ThrowIfCancellationRequested();
            string name=entry.FullName.Replace('\\','/');
            Require(name.StartsWith(Kit+"/",StringComparison.Ordinal)&&entry.Length<=512*MiB&&(total+=entry.Length)<=1024*MiB&&
                (entry.ExternalAttributes&0xf0000000)!=0xa0000000&&(entry.ExternalAttributes&1024)==0,"Unexpected ZIP entry.");
            string dest=SafePath(dir,name.TrimEnd('/'));
            if(name.EndsWith('/')){Require(entry.Length==0,"Invalid directory entry.");continue;}
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            entry.ExtractToFile(dest,false);
        }
    }
    internal sealed record Entry(string Name,long Length,string Digest){
        internal bool Match(string path)=>File.Exists(path)&&new FileInfo(path).Length==Length&&
            (File.GetAttributes(path)&FileAttributes.ReparsePoint)==0&&Hash(path).Equals(Digest,StringComparison.OrdinalIgnoreCase);
        internal bool Reusable=>Name.StartsWith("App/",StringComparison.Ordinal)&&Name.Count(c=>c=='/')==1&&Path.GetExtension(Name) is ".bin" or ".rig" or ".frames";
    }
    static List<Entry> ReadManifest(string setup){
        var manifest=Directory.GetFiles(setup,"v*.json").Single();
        using var doc=JsonDocument.Parse(File.ReadAllBytes(manifest));
        var items=new List<Entry>();var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);long total=0;
        foreach(var f in doc.RootElement.EnumerateObject()){
            var item=new Entry(f.Name,f.Value[0].GetInt64(),f.Value[1].GetString()??"");
            SafePath(setup,item.Name);
            Require(names.Add(f.Name)&&item.Length>=0&&item.Length<=1024*MiB&&(total+=item.Length)<5L*1024*MiB&&
                item.Digest.Length==64&&item.Digest.All(char.IsAsciiHexDigit),"Invalid package manifest.");
            items.Add(item);
        }
        Require(names.Contains("App/CatCursorCompact.exe")&&names.Contains("App/CatCursorCompact.dll")&&names.Contains("Cat Cursor with dot.exe"),"Incomplete package.");
        return items;
    }
    static ProcessStartInfo Tool(string path,string dir,params string[] args){
        var info=new ProcessStartInfo(path){WorkingDirectory=dir,UseShellExecute=false,CreateNoWindow=true};
        foreach(var arg in args)info.ArgumentList.Add(arg);
        return info;
    }
    static async Task Bake(string setup,Action<int,string> report,CancellationToken cancel){
        var command=Tool(Path.Combine(setup,"node.exe"),setup,Path.Combine(setup,"prepare.cjs"));
        foreach(string name in new[]{"NODE_PATH","NODE_OPTIONS","NAPI_RS_NATIVE_LIBRARY_PATH","NAPI_RS_FORCE_WASI","DOTNET_STARTUP_HOOKS"})command.Environment.Remove(name);
        command.RedirectStandardOutput=true;command.StandardOutputEncoding=System.Text.Encoding.UTF8;
        using var job=Process.Start(command)??throw new IOException("Could not start the offline setup.");
        using var stop=cancel.Register(()=>{try{if(!job.HasExited)job.Kill(true);}catch(Exception){}});
        string last="";
        while(await job.StandardOutput.ReadLineAsync() is string line){
            var fields=line.Split('|',2);
            if(fields.Length==2&&int.TryParse(fields[0],out int pc)){
                last=fields[1];report(45+Math.Clamp(pc,0,100)*36/100,last);
            }
        }
        await job.WaitForExitAsync();cancel.ThrowIfCancellationRequested();
        if(job.ExitCode!=0)throw new IOException("Setup stopped. "+last);
    }
}
