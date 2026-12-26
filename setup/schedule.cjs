'use strict';
const path=require('node:path'), fs=require('node:fs');
const {join}=path;
const detail=['Dream','Tiptoe','Land','Breathe','Sit'];
function schedule(){
  const list=[];
  function add(tag,command,files,weight,after=[]){
    const [script,...args]=command.split(' ');
    list.push({tag,script,args,files,weight,after});
  }
  const coats=['black','orange'];
  const prefix=c=>c==='black'?'':'Orange';
  for(const c of coats)add(c+'-base','extra-art/generate.cjs '+c+' base',['extra-art/'+(prefix(c)||'Cat')+'.frames'],8);
  for(const n of ['Markings','Fine'])add(n,'build-rig.cjs '+n+' rc34/stage/App',['rc34/stage/App/'+n+'.rig'],1);
  // Long tasks are spread across workers. Bake the eyes early, as their
  // palette pass needs all three motion segments to be available.
  for(let i=0;i<8;i++){
    for(const c of coats){
      if(i<3){
        const [a,b]=[[0,1046],[1046,2091],[2091,3136]][i];
        add(c+'-gaze'+a,'gaze24/generate.cjs '+c+' '+a+' '+b,[],13,[c+'-base']);
      }
      add(c+'-detail'+i,'rc34/part.cjs '+c+' '+i,detail.map(k=>'rc34/stage/App/'+prefix(c)+k+i+'.frames'),12);
    }
  }
  for(const c of coats){
    const pre=prefix(c);
    add(c+'-eyes','gaze24/pack.cjs '+c,['gaze24/'+pre+'Gaze.frames'],1,[0,1046,2091].map(a=>c+'-gaze'+a));
    for(const [id,script,arg,weight,names] of [
      ['extra','extra-art/generate','extra',4,['Extra']],['brake','brake-art/generate','',3,['Brake']],
      ['shift','gait-art/generate','',1,['Shift']],['actions','action-art/split','action',4,['Action']],
      ['tricks','action-art/split','trick',3,c==='black'?['Purr','Spin']:['Purr','Purr2','Spin']],
      ['read','reading24/bake','render',10,['Read']],['idle','idle-art/bake','render',10,['Idle']],
      ['carry','drag26/bake','',2,['Carry']],['doze','sit26/bake','',1,['Doze']]]){
      add(c+'-'+id,script+'.cjs '+c+(arg?' '+arg:''),names.map(n=>path.dirname(script)+'/'+pre+n+'.frames'),weight);
    }
  }
  add('reach','stretch27/encode.cjs',['stretch27/Reach.frames','stretch27/OrangeReach.frames'],5,['black-base','orange-base']);
  return list;
}
// Freeze support rectangles throughout each stationary clip. These ranges
// come from the same post-processing step used for the shipped RC9 banks.
function stabilize(file){
  let name=path.basename(file).replace(/^Orange/,'').replace(/\d?\.frames$/,'');
  if(!['Dream','Breathe','Sit','Read','Idle'].includes(name))return;
  const b=fs.readFileSync(file);
  const ranges={Dream:[[428,520]],Breathe:[[0,576]],Sit:[[0,576]],Read:[[0,24],[24,288]],Idle:[[0,240],[240,72]]}[name];
  const headings=['Read','Idle'].includes(name)?32:4;
  const phases=b.readUInt32LE(8)/headings;
  if(b.toString('ascii',0,4)!=='IDL1'||phases!==ranges.at(-1)[0]+ranges.at(-1)[1])throw Error('Unexpected stationary clip '+file);
  for(let h=0;h<headings;h++)for(const [start,n] of ranges){
    let x=180,y=180,r=0,bottom=0,offsets=[];
    for(let i=0;i<n;i++){
      const p=b.readUInt32LE(16+4*(h*phases+start+i))+4;
      if(p+4>b.length)throw Error('Truncated clip '+file);
      offsets.push(p);
      x=Math.min(x,b[p]);y=Math.min(y,b[p+1]);r=Math.max(r,b[p]+b[p+2]);bottom=Math.max(bottom,b[p+1]+b[p+3]);
    }
    if(r-x>171||bottom-y>149)throw Error('Unrecognized bounds '+file);
    for(const p of offsets)b.set([x,y,r-x,bottom-y],p);
  }
  fs.writeFileSync(file,b);
}
module.exports={schedule,stabilize};
