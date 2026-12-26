'use strict';
// Exercise the shipped script through the first write. No real disk fills,
// processes, or machine-wide changes. Virtual paths always use Windows rules.
const assert=require('node:assert/strict'),fs=require('node:fs'),vm=require('node:vm');
const path=require('node:path'), win=path.win32, test=require('node:test');
const src=path.join(__dirname,'../setup');
const script=new vm.Script(fs.readFileSync(path.join(src,'prepare.cjs'),'utf8'),{filename:'prepare.cjs'});
const manifest=fs.readFileSync(path.join(src,'v500.json'),'utf8');
const io=code=>Object.assign(Error(code),{code,syscall:'test'});
async function attempt({chars=150,free=2600000000,existing=false,badManifest=false,
  logDenied=false,statError=false,resume=false,writeError='EACCES'}={}){
  const kit='D:\\'+'x'.repeat(chars-3),root=win.join(kit,'Setup');
  let log='',output='',writes=0,probes=0;
  const process={platform:'win32',arch:'x64',version:'v22.20.0',env:{},
    chdir:p=>assert.equal(p,root),stdout:{write:s=>output+=s}};
  const disk={
    appendFileSync:(p,s)=>{
      assert.equal(p,win.join(root,'setup.log'));
      if(logDenied)throw io('EACCES');
      log+=s;
    },
    readFileSync:p=>{
      assert.equal(p,win.join(root,'v500.json'));
      if(badManifest)throw io('ENOENT');
      return manifest;
    },
    existsSync:p=>existing&&p===win.join(kit,'Cat Cursor Compact')||resume&&p.endsWith('\\kit-version'),
    lstatSync:p=>resume&&p.endsWith('\\gaze24\\Gaze-0.raw')?
      {isSymbolicLink:()=>false,isFile:()=>true,nlink:1}:undefined,
    statSync:()=>({size:100000000}),
    statfsSync:p=>{
      probes++;assert.equal(p,root);if(statError)throw io('EIO');
      return {bavail:BigInt(free),bsize:1n};
    },
    mkdirSync:p=>{writes++;assert.equal(p,win.join(root,'work'));throw io(writeError)}
  };
  const modules={'node:fs':disk,'node:path':win,'node:os':{release:()=> 'test'},
    'node:child_process':{},'node:crypto':{},'./schedule.cjs':require('../setup/schedule.cjs')};
  await script.runInNewContext({__dirname:root,process,require:key=>modules[key]});
  assert.equal(process.exitCode,1);
  assert.match(output,/\d+\|Error: /);
  assert.ok(!log.includes(kit));
  return {log,output,writes,probes};
}
test('the reported 150-character location passes on the exact space threshold',async()=>{
  const r=await attempt();
  assert.equal(r.writes,1);
  assert.match(r.log,/kitChars=150 maxKitChars=170 longestFileChars=239/);
  assert.match(r.output,/Access denied/);
  assert.match(r.log,/FAILED phase=assemble code=EACCES operation=test/);
});
test('last safe location accepted, one character beyond stops before disk probing',async()=>{
  assert.equal((await attempt({chars:170})).writes,1);
  const r=await attempt({chars:171});
  assert.equal(r.writes+r.probes,0);assert.match(r.output,/171 characters, max 170/);
  assert.doesNotMatch(r.output,/free|space/i);assert.match(r.log,/FAILED phase=paths/);
});
test('space error includes the destination drive and exact deficit',async()=>{
  const r=await attempt({free:1900000000});
  assert.equal(r.writes,0);
  assert.match(r.output,/D: has 1900 MB free.*2600 MB.*700 MB/);
  assert.match(r.log,/availableBytes=1900000000 requiredBytes=2600000000/);
  assert.match(r.log,/shortfallBytes=700000000/);
  assert.match((await attempt({free:2599999999})).output,/at least 1 MB/);
});
test('existing temporary work reduces the additional space needed',async()=>{
  const r=await attempt({free:2500000000,resume:true});
  assert.match(r.log,/resumeCreditBytes=100000000 requiredFreeBytes=2500000000/);
  assert.equal(r.writes,1);
});
test('a failed space query is distinct from a full drive',async()=>{
  const r=await attempt({statError:true});
  assert.equal(r.writes,0);assert.match(r.output,/Could not check free space on D:/);
  assert.match(r.log,/FAILED phase=space code=EIO/);
});
test('initialization failures are logged before disk checks',async()=>{
  const r=await attempt({badManifest:true});
  assert.equal(r.probes,0);assert.match(r.log,/FAILED phase=manifest code=ENOENT/);
  assert.match(r.output,/Missing or damaged setup files/);
});
test('logging failure preserves the actual error',async()=>{
  const r=await attempt({writeError:'ENOSPC',logDenied:true});
  assert.equal(r.log,'');assert.match(r.output,/Out of space on D:/);
});
test('a previous installation stays untouched',async()=>{
  const r=await attempt({existing:true});
  assert.equal(r.writes+r.probes,0);assert.match(r.output,/already exists/);
});
