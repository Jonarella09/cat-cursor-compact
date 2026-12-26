'use strict';
// Reuse the local studio's existing rig, poses and exact palette/delta encoder.
const fs=require('fs'),path=require('path'),os=require('os');
const work=path.resolve(__dirname,'..');
const output=path.join(__dirname,'stage/App');
const coat=process.argv[2]||'orange';
const isRig=coat==='rig';
const from=(file,a,b)=>{let s=fs.readFileSync(path.join(work,file),'utf8'),i=s.indexOf(a),j=b?s.indexOf(b,i):-1;
 if(i<0||b&&j<0)throw Error(file+' '+a);return s.slice(i,b?j:undefined);};
try{os.setPriority(0,os.constants.priority.PRIORITY_BELOW_NORMAL);}catch{}
const rig=from('rc32/rig.cjs','const {fresh','const dest=').replace("require('../gaze24/study.cjs')","{}");
const encode=from('idle-art/bake.cjs','const raw=',null)
 .replace(/  const yaw=heading[^]*?ctx.clearRect/,'  const pose=at(heading,frame); ctx.clearRect')
 .replace('w>166||h>144','w>171||h>149')
 .replace(/if\(f===phases-1[^\n]+/,'')
 .replace("console.log(result);","console.log(stem,items.length,keys.size,size,largest,Math.round(performance.now()));assert(keys.size<=65536);")
 .replace('assert(largest<=65536);','assert(largest<=131072);');
const geometry=from('rc32/rig.cjs','const out=','function group');
const main=String.raw`
const z=require('node:zlib'),assert=require('node:assert/strict');
const {createCanvas}=require('../reference/node_modules/@napi-rs/canvas');
const N=180,R=240,X=120,Y=156,mode="render";
const canvas=createCanvas(R,R),ctx=canvas.getContext('2d');
const dest=path.join(output,'Fine.rig');
function bake(name,D,phases,fn){ D/=8;const group=+process.argv[3];
 const stem=(coat==='orange'?'Orange':'')+name+group;
 const local=ext=>path.join(ext==='.frames'?output:path.dirname(path.dirname(output)),stem+ext);
 function at(h,k){
    let yaw=(h+D*group)*Math.PI*2/(D*8);
    let p=fn(k,yaw);
    p.root.yaw+=yaw;
    return p;
 }
 if(isRig){for(let h=0;h<D;h++)for(let k=0;k<phases;k++)emit(at(h,k));return;}
 ENCODE
}
bake('Dream',32,948,(i,y)=>i<60?read(i*23/59,y):i<124?doze((i-60)*23/63,y):i<428?clips.lieDown.pose((i-124)/303,y):clips.sleep.pose((i-428)/520,y));
bake('Tiptoe',64,168,(i,y)=>clips.walk.pose(i/168,y));
bake('Land',32,384,(i,y)=>{
 const j=Math.floor(i/24);
 const a=(j<8?clips.walk:clips.run).pose((j%8)/8,y),b=clips.idle.pose(0,y);
 return brake(a,b,(24-i%24)/25);
});
bake('Breathe',32,576,(i,y)=>clips.idle.pose(i/576,y));
bake('Sit',32,576,(i,y)=>clips.sit.pose(i/576,y));
if(isRig){
 header.writeInt32LE(count,8);header.writeInt32LE(count,12);
 fs.writeSync(out,header,0,16,0);fs.closeSync(out);console.log('rig',count);
}
`;
new Function('require','fs','path','work','coat','output','isRig',rig+main.replace('ENCODE',()=>encode).replace('function bake',()=> (isRig?geometry:'function emit(){}')+'\nfunction bake'))(require,fs,path,work,coat,output,isRig);

