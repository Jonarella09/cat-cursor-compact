'use strict';
// The 5.0.1 client starts Setup/node.exe with this entry point. The desktop
// app uses no external Node installation. All prepared data ships in the kit.
const fs=require('node:fs'), path=require('node:path'),crypto=require('node:crypto');
const join=path.join, setup=__dirname, home=path.dirname(setup), live=join(home,'Cat Cursor Compact');
const src=join(setup,'runtime'), log=join(setup,'setup.log'), receipt='Installed files.json';
const report=(n,s)=>{console.log(n+'|'+s);try{fs.appendFileSync(log,new Date().toISOString()+' '+n+' '+s+'\n')}catch{}};
function requireIt(ok,s){if(!ok)throw Error(s)}
function plain(p,dir){
    const st=fs.lstatSync(p);
    requireIt(!st.isSymbolicLink() && (dir?st.isDirectory():st.isFile()),'Unexpected file type. Extract a fresh ZIP.');
    return st;
}
function verify(dir,manifest,checkReceipt){
    const names=new Set(Object.keys(manifest));
    const expected=names.size;
    requireIt(expected>0 && names.has('App/CatCursorCompact.exe')&&names.has('Cat Cursor with dot.exe'),'Incomplete file list.');
    const buf=Buffer.allocUnsafe(1024*1024);
    let last=-1;
    function walk(parent,prefix){
        plain(parent,true);
        for(const leaf of fs.readdirSync(parent)){
            const rel=prefix+leaf, file=join(parent,leaf);
            if(fs.lstatSync(file).isDirectory()){walk(file,rel+'/');continue}
            plain(file,false);
            if(!prefix&&leaf===receipt)continue;
            requireIt(names.delete(rel),'Extra files found. Extract to an empty folder.');
            const [size,sha]=manifest[rel];
            requireIt(fs.statSync(file).size===size,'Incomplete file '+rel+'. Extract the whole ZIP again.');
            const fd=fs.openSync(file,'r'),hash=crypto.createHash('sha256');
            try{for(let n;(n=fs.readSync(fd,buf,0,buf.length,null))>0;)hash.update(buf.subarray(0,n))}
            finally{fs.closeSync(fd)}
            requireIt(hash.digest('hex')===sha,'Checksum mismatch for '+rel+'. Extract the ZIP again.');
            const pct=2+Math.floor(94*(expected-names.size)/expected);
            if(pct!==last)report(last=pct,'Checking files   '+(expected-names.size)+' / '+expected);
        }
    }
    walk(dir,'');
    requireIt(names.size===0,'Missing file '+names.values().next().value+'. Extract the entire ZIP.');
    const file=join(dir,receipt);
    if(fs.existsSync(file))requireIt(fs.readFileSync(file,'utf8')===JSON.stringify(manifest),'Unexpected installation receipt.');
    else {requireIt(!checkReceipt,'Missing installation receipt.');fs.writeFileSync(file,JSON.stringify(manifest),{flag:'wx'})}
}
function install(){
    report(0,'Checking the offline kit');
    const list=JSON.parse(fs.readFileSync(join(setup,'v601.json'),'utf8'));
    if(fs.existsSync(live)){
        // A repeat click must never modify a used app, even after interrupted setup.
        requireIt(!fs.existsSync(src),'A Cat Cursor folder already exists here. Extract the ZIP to a new folder.');
        plain(live,true);
        requireIt(fs.existsSync(join(live,'Cat Cursor with dot.exe'))&&fs.existsSync(join(live,'App','CatCursorCompact.exe'))&&fs.readFileSync(join(live,receipt),'utf8')===JSON.stringify(list),'Use a new folder to make another copy.');
    } else {
        requireIt(fs.existsSync(src),'Missing Setup/runtime. Extract the complete ZIP to a new folder.');
        verify(src,list,false);
        report(98,'Placing Cat Cursor beside the installer');
        fs.renameSync(src,live);
        // Only the interactive installer owns a final path here. In-app updates
        // stage in a temporary directory and register after the verified swap.
        if(process.argv[2]==='--interactive-install'){
            report(99,'Checking the Start menu shortcut');
            const app=join(live,'App');
            const child=require('node:child_process').spawnSync(join(app,'CatCursorCompact.exe'),['--register-start'],
                {cwd:app,windowsHide:true,timeout:12000,stdio:'ignore'});
            if(child.status!==0)report(99,'Could not register the Start menu shortcut. Try the Windows tab in Cat Cursor.');
        }
    }
    report(100,'Ready to use');
}
try{install()}catch(error){
 const s=({EACCES:'Choose a folder you can write to.',EPERM:'Close any open copy and retry in a writable folder.',ENOSPC:'Free up space on the drive holding this folder.',ENOENT:'Files missing. Extract the entire ZIP and retry.',ENAMETOOLONG:'Extract to a shorter folder path.'})[error.code] || error.message;
 report(0,'Error: '+s);process.exitCode=1;
}
