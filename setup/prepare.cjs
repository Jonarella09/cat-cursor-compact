'use strict';
// All work stays in the extracted kit. The installed app is the 5.0.1 build,
// including its executable, presets, material maps, runtime and launchers.
const fs=require('node:fs'), path=require('node:path'), os=require('node:os');
const {spawn}=require('node:child_process'), crypto=require('node:crypto');
let stabilize,reference,records,jobs,bytes,size;
const root=__dirname, home=path.dirname(root), join=path.join;
const target=join(home,'Cat Cursor Compact'), work=join(root,'work');
const stage=join(work,'stage'), app=join(stage,'App');
const referenceTotal=1544103398;
const required=2600000000, volume=path.parse(home).root;
const drive=/^[A-Z]:/i.test(volume)?volume.slice(0,2):'the setup drive';
let phase='startup', logging=false;
function readKit(){
  phase='manifest';
  const plan=require('./schedule.cjs');
  stabilize=plan.stabilize;
  jobs=plan.schedule();
  reference=JSON.parse(fs.readFileSync(join(root,'v500.json'),'utf8').replace(/^\uFEFF/,''));
  records=Object.keys(reference);
  bytes=records.reduce((sum,item)=>sum+reference[item][0],0);
  size=jobs.reduce((count,job)=>count+job.weight,0);
  check(records.length===392&&bytes===referenceTotal,'Incomplete setup manifest. Extract the entire ZIP again.');
}
const live=new Set(), started=Date.now();
const logfile=join(root,'setup.log'), clock=()=>((Date.now()-started)/1000).toFixed(1);
function log(message){
  if(!logging)return;
  try{fs.appendFileSync(logfile,clock()+"s  "+String(message).replaceAll(home,'<kit>')+"\n")}
  catch{logging=false} // Never turn a logging failure into a misleading setup error.
}
function begin(name){
  phase=name;log('phase='+name);
}
function checkPaths(){
  // Allow for the whole installed tree, including notices, and the longest
  // scratch names. Support conventional Windows paths without registry changes.
  const paths=[join(root,'reference/node_modules/@napi-rs/canvas-win32-x64-msvc/skia.win32-x64-msvc.node'),
    join(app,'CoatMap.bin.'+'0'.repeat(32)+'.tmp')];
  for(const file of records)paths.push(join(target,file),join(stage,file));
  for(const job of jobs)for(const file of job.files)paths.push(join(work,file));
  const longest=Math.max(...paths.map(p=>p.length));
  const directory=Math.max(...paths.map(p=>path.dirname(p).length));
  const limit=home.length+Math.min(259-longest,248-directory);
  log('kitChars='+home.length+' maxKitChars='+limit+' longestFileChars='+longest+' longestDirChars='+directory);
  check(home.length<=limit,'Folder path too long ('+home.length+' characters, max '+limit+'). Move the whole kit to a shorter path, then retry.');
}
function available(){
  const free=fs.statfsSync(root,{bigint:true});
  return Number(free.bavail*free.bsize);
}
function checkSpace(){
  const free=available();
  let credit=0;
  log('drive='+drive+' availableBytes='+free+' requiredBytes='+required);
  if(free<required&&fs.existsSync(join(work,'kit-version'))){
    phase='resume';
    for(const j of jobs)for(const f of j.files){
      const item=key(f);
      if(matches(join(work,f),item)||matches(join(stage,item),item))credit+=reference[item][0];
    }
    for(const item of records)if(!/\.(?:rig|frames)$/.test(item)&&matches(join(stage,item),item))credit+=reference[item][0];
    for(const pre of ['','Orange'])for(const a of [0,1046,2091]){
      const raw=join(work,'gaze24',pre+'Gaze-'+a+'.raw');
      if(regular(raw))credit+=Math.min(155000000,fs.statSync(raw).size);
    }
  }
  phase='space';
  const needed=Math.max(0,required-credit);
  log('resumeCreditBytes='+credit+' requiredFreeBytes='+needed+' shortfallBytes='+Math.max(0,needed-free));
  check(free>=needed,drive+' has '+Math.floor(free/1e6)+' MB free. Setup needs '+Math.ceil(needed/1e6)+' MB. Free at least '+Math.ceil((needed-free)/1e6)+' MB and retry.');
}
let value=0;
function update(percent,message){
  value=Math.max(value,Math.min(100,Math.floor(percent)));
  process.stdout.write(value+"|"+message.replace(/[\r\n|]/g," ")+"\n");
}
function check(condition,text){if(!condition)throw Error(text);}
function regular(p){
  const st=fs.lstatSync(p,{throwIfNoEntry:false});
  if(!st)return false;
  check(!st.isSymbolicLink()&&st.isFile()&&st.nlink===1,'Unexpected file type '+p);
  return true;
}
function mkdir(p){
  if(!fs.existsSync(p))fs.mkdirSync(p);
  const st=fs.lstatSync(p);check(!st.isSymbolicLink()&&st.isDirectory(),'Expected a folder '+p);
}
function matches(p,item){
  const [length,digest]=reference[item];
  return regular(p)&&fs.statSync(p).size===length&&crypto.createHash('sha256').update(fs.readFileSync(p)).digest('hex')===digest;
}
function verify(p,item){
  if(!matches(p,item))throw Error('Could not reproduce '+path.basename(item)+'. See setup.log.');
}
function run(exe,args,folder,tag){
  return new Promise((ok,fail)=>{
    const t=Date.now();
    let out='ignore',child;
    if(logging)try{out=fs.openSync(logfile,'a')}catch{logging=false}
    try{child=spawn(exe,args,{cwd:folder,windowsHide:true,stdio:['ignore',out,out]})}
    finally{if(out!=='ignore')fs.closeSync(out)}
    live.add(child);
    child.once('error',e=>{live.delete(child);fail(e)});
    child.once('close',code=>{
      live.delete(child);
      log(tag+' returned '+code+' after '+(Date.now()-t)+' ms');
      if(code===0)ok();else fail(Error('Failed during '+tag+'. See setup.log.'));
    });
  });
}
function node(script,args,tag){return run(process.execPath,[join(work,script),...args],work,tag)}
function assemble(){
  if(!fs.existsSync(work)){
    fs.mkdirSync(work);
    fs.writeFileSync(join(work,'kit-version'),'5.0.1-1',{flag:'wx'});
  }
  mkdir(work);
  check(regular(join(work,'kit-version'))&&fs.readFileSync(join(work,'kit-version'),'utf8')==='5.0.1-1','Please extract to a fresh folder.');
  mkdir(stage);mkdir(app);
  // Copy only the recipes. Generated data stays separate from the source kit.
  const dirs=['action-art','brake-art','drag26','extra-art','gait-art','gaze24','idle-art','reading24','stretch27','sit26','rc32','rc34','reference'];
  for(const dir of dirs){
    mkdir(join(work,dir));
    for(const name of fs.readdirSync(join(root,dir)).filter(n=>/\.(cjs|js)$/.test(n))){
      const dst=join(work,dir,name);regular(dst);
      let code=fs.readFileSync(join(root,dir,name),'utf8');
      // The packaged canvas module lives with the source kit.
      code=code.replaceAll("require('../reference/node_modules/@napi-rs/canvas')","require('../../reference/node_modules/@napi-rs/canvas')");
      fs.writeFileSync(dst,code);
    }
  }
  regular(join(work,'build-rig.cjs'));
  fs.copyFileSync(join(root,'build-rig.cjs'),join(work,'build-rig.cjs'));
  mkdir(join(work,'rc34','stage'));mkdir(join(work,'rc34','stage','App'));
  // Only known 5.0.1 runtime files can enter the final folder.
  for(const item of records){
    if(/\.(rig|bin|frames)$/.test(item))continue;
    const src=join(root,'runtime',item),dst=join(stage,item);
    verify(src,item);
    let dir=stage;
    for(const part of item.split('/').slice(0,-1)){dir=join(dir,part);mkdir(dir)}
    regular(dst);fs.copyFileSync(src,dst);
  }
}
function key(file){return 'App/'+path.basename(file)}
const done=new Set();
let completed=0;
function finish(j,info){
  completed+=j.weight;done.add(j.tag);
  log(j.tag+' '+info);
  update(4+80*completed/size,'Building the animation library  ('+done.size+' of '+jobs.length+')');
}
function ready(j){
  return j.files.length&&j.files.every(file=>matches(join(stage,key(file)),key(file))||matches(join(work,file),key(file)));
}
function verifyJob(j){
  for(const file of j.files){
    const p=join(work,file),item=key(file);
    if(matches(join(stage,item),item))continue;
    if(!matches(p,item)){stabilize(p);verify(p,item)}
  }
}
async function bake(){
  const pending=[];
  for(const j of jobs){
    // Completing the packed gaze bank makes the temporary segments obsolete.
    if(j.files.length?ready(j):ready(jobs.find(k=>k.tag===j.tag.split('-')[0]+'-eyes'))){
      finish(j,'resumed');continue;
    }
    pending.push(j);
  }
  const max=Math.max(1,Math.min(8,Math.floor(os.availableParallelism()/2),
      Math.floor(Math.max(1,os.freemem()/1048576-512)/380)));
  log(max+' parallel jobs on '+os.availableParallelism()+' threads');
  let failure;
  async function worker(){
    while(pending.length&&!failure){
      const i=pending.findIndex(j=>j.after.every(k=>done.has(k)));
      if(i===-1)return;
      const j=pending.splice(i,1)[0];
      try{
        for(const file of j.files){
          const p=join(work,file);
          if(regular(p)&&p.endsWith('.rig'))fs.unlinkSync(p);
        }
        await node(j.script,j.args,j.tag);
        verifyJob(j);finish(j,'ok');
      }catch(e){failure??=e;for(const proc of live)proc.kill()}
    }
  }
  await Promise.all(Array.from({length:max},worker));
  if(failure)throw failure;
  check(done.size===jobs.length,'Unfinished animation dependencies.');
  for(const j of jobs)for(const file of j.files){
    const p=join(work,file),dst=join(stage,key(file));
    if(!matches(dst,key(file)))fs.renameSync(p,dst);
  }
}
async function maps(){
  update(85,'Connecting the paint surfaces');
  const origin='App/CoatOrigins.bin';
  if(!matches(join(stage,origin),origin)){
    await node('rc34/coords.cjs',[],'coat origins');verify(join(stage,origin),origin);
  }
  const names=['App/CoatMap.bin','App/FineMap.bin'];
  const tools=['FastGenerator.exe','FastGenerator.dll','FastGenerator.deps.json','FastGenerator.runtimeconfig.json'];
  // Cancellation can interrupt a map write or the tool cleanup itself.
  for(const f of fs.readdirSync(app)){
    if((tools.includes(f)||/^(?:CoatMap|FineMap)\.bin\.[0-9a-f]{32}\.tmp$/i.test(f))&&regular(join(app,f)))fs.unlinkSync(join(app,f));
  }
  if(names.every(name=>matches(join(stage,name),name)))return;
  for(const f of tools){regular(join(app,f));fs.copyFileSync(join(root,'tools',f),join(app,f))}
  try{
    update(87,'Building coat maps for painting');
    await run(join(app,tools[0]),[],app,'coat maps');
  }finally{
    for(const f of tools)if(regular(join(app,f)))fs.unlinkSync(join(app,f));
  }
  for(const name of names)verify(join(stage,name),name);
}
function exactContents(dir){
  const all=fs.readdirSync(dir,{recursive:true,withFileTypes:true});
  check(all.every(e=>!e.isSymbolicLink()),'Unexpected link in staging folder.');
  check(all.filter(e=>e.isFile()).length===records.length,'Unexpected files in staging. Extract a fresh copy of the kit.');
  let i=0;
  for(const item of records){
    verify(join(dir,item),item);
    if(++i%15===0)update(92+6*i/records.length,'Checking all '+records.length+' original files');
  }
}
async function main(){
  try{regular(logfile);logging=true}catch{}
  log('5.0.1 setup 2 started '+new Date().toISOString()+' '+process.platform+' '+os.release()+' '+process.arch+' '+process.version+' drive='+drive+' kitChars='+home.length);
  process.chdir(root);
  delete process.env.NODE_PATH;delete process.env.NODE_OPTIONS;
  delete process.env.NAPI_RS_NATIVE_LIBRARY_PATH;delete process.env.NAPI_RS_FORCE_WASI;
  process.env.DISABLE_SYSTEM_FONTS_LOAD='1';
  process.env.DOTNET_CLI_TELEMETRY_OPTOUT='1';
  process.env.DOTNET_MULTILEVEL_LOOKUP='0';
  try{os.setPriority(0,os.constants.priority.PRIORITY_BELOW_NORMAL)}catch{}
  check(process.platform==='win32'&&process.arch==='x64'&&process.version==='v22.20.0','Use the included Windows setup program.');
  check(!fs.existsSync(target),'Cat Cursor Compact already exists. Use a new folder.');
  readKit();
  begin('paths');checkPaths();
  begin('space');checkSpace();
  begin('assemble');
  update(1,'Checking the offline setup files');
  assemble();
  update(4,'Preparing movement and 3D geometry');
  begin('animations');await bake();
  begin('paint');await maps();
  update(92,'Verifying the complete 5.0.1 build');
  begin('verification');exactContents(stage);
  begin('launcher');
  update(99,'Testing the launcher without touching your cursor');
  await run(join(stage,'Cat Cursor with dot.exe'),['--check'],stage,'launcher test');
  check(!fs.existsSync(target),'The destination is already in use.');
  begin('finish');fs.renameSync(stage,target);
  try{fs.writeFileSync(join(target,'Installed files.json'),JSON.stringify(reference),{flag:'wx'})}
  catch(e){log('Could not save the cleanup inventory. Old program files will be kept. '+e.message)}
  // Reclaim only intermediate files this installer generated.
  for(const color of ['','Orange'])for(const i of [0,1046,2091]){
    const temp=join(work,'gaze24',color+'Gaze-'+i+'.raw');
    try{if(regular(temp))fs.unlinkSync(temp)}catch{}
  }
  log('SUCCESS. All '+records.length+' files matched the 5.0.1 build manifest.');
  update(100,'Cat Cursor Compact is ready');
}
main().catch(e=>{
  for(const proc of live)proc.kill();
  let message=e.message;
  if(e.code==='ENOSPC')message='Out of space on '+drive+'. Free space on that drive and retry.';
  else if(e.code==='ENAMETOOLONG')message='Move the whole kit to a shorter path, then retry.';
  else if(e.code==='EACCES'||e.code==='EPERM'||e.code==='EROFS')message='Access denied. Move the whole kit to a writable folder and retry.';
  else if(e.code==='EBUSY')message='A setup file is in use. Close any open copy and retry.';
  else if(phase==='manifest'||e.code==='ENOENT'||e.code==='MODULE_NOT_FOUND')message='Missing or damaged setup files. Extract the entire ZIP to a new folder.';
  else if(e.code&&phase==='space')message='Could not check free space on '+drive+'. Move the kit to a local drive and retry.';
  else if(e.code)message='Setup failed during '+phase+' ('+e.code+'). Check the extracted kit.';
  else if(message.includes(home))message='Unexpected file in the kit. Extract the ZIP to a fresh folder.';
  log('FAILED phase='+phase+' code='+(e.code||'CHECK')+' operation='+(e.syscall||'check')+' '+message);
  log(e.stack||String(e));
  if(phase!=='paths'&&phase!=='manifest'&&phase!=='startup')try{log('remainingBytes='+available())}catch{}
  update(value,'Error: '+message);
  process.exitCode=1;
});
