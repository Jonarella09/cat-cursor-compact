'use strict';
// Offline conversion for the existing local cat project. Motion sources are the
// same clips and transition builders used by the original CAT2/IDL1 banks.
const fs=require('node:fs'),path=require('node:path');
const work=path.resolve(__dirname,'..');
const {fresh,adapt}=require('../gaze24/study.cjs');
const original=fs.readFileSync(path.join(work,'reference/pretty.js'),'utf8');
new Function(original.replace('draw: YV,',[
 'surface(pose){ const cat=cA(pose); YA(cat,pose,false);',
 'return {cat,Z,kA,PA,Uq,Bq,xq,lV,RV,eV,MV,M,depth:_,sin:B,cos:VA}; },draw: YV,'].join('\n')))();
CatRig.coat='orange';
const clips=CatClips.clips,scale=1.16;
function snippet(file,from,to,ret){
 const source=fs.readFileSync(path.join(work,file+'.cjs'),'utf8');
 const start=source.indexOf(from),end=source.indexOf(to,start);
 if(start<0||end<0)throw Error(file);
 return new Function('clips','scale','sample','progress','preview','canvas',
  'const N=180;'+source.slice(start,end)+'\nreturn '+ret)(clips,scale,emit,()=>{},{drawImage(){}},null);
}
const extra=snippet('extra-art/generate','function curve','function progress','{renderBase,renderExtra}');
const brake=snippet('brake-art/generate','function curve','function renderBrake','easeToStand');
const {walkPhase,shiftPose}=snippet('gait-art/generate','function curve','function renderShift','{walkPhase,shiftPose}');
const read=snippet('reading24/bake','function smooth','function sample','poseAt');
const carry=snippet('drag26/bake','function renderCarry','function progress','renderCarry');
const doze=snippet('sit26/bake','function smooth','function renderDoze','bridge');
const dest=process.argv[2]||path.join(__dirname,'stage/App/Markings.rig');
const out=fs.openSync(dest,'w');
const header=Buffer.alloc(16),size=1408;
header.write('RIG1'); header.writeInt32LE(size,4);
fs.writeSync(out,header);
let count=0;
const buf=Buffer.alloc(size);
const float=new Float32Array(1),bits=new Uint32Array(float.buffer);
function half(x){
 float[0]=x;let b=bits[0],sign=(b>>>16)&32768,exp=((b>>>23)&255)-112;
 if(exp<=0)return sign;
 if(exp>=31)throw Error('invalid '+x);
 return sign|((exp<<10)+(((b&8388607)+4096)>>>13));
}
function dot(a,b){return a[0]*b[0]+a[1]*b[1]+a[2]*b[2]}
function cross(a,b){return [a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0]]}
function normalize(a){let len=Math.hypot(...a);return a.map(x=>x/len)}
function emit(p){
 const {cat:c,Z,kA,PA,Uq,Bq,xq,lV,RV,eV,MV,M,depth,sin,cos}=CatRig.surface(p);
 if(Z!==61)throw Error('rig size '+Z);
 let pos=0;
 function put(x){buf.writeUInt16LE(half(x),pos);pos+=2}
 for(let i=0;i<61;++i){
  put(kA[i]);put(PA[i]);put(Uq[i]);put(Math.sqrt(Bq[i]));put(Math.sqrt(xq[i]));
  put(lV[i]);put(2*RV[i]);put(eV[i]);put(MV[i]);put(M[i]);put(Math.sqrt(depth[i]));
 }
 function project(v){return [v.x,v.z*sin-v.y*cos,v.z*cos+v.y*sin]}
 function axis(v){v.forEach(put)}
 function frame(x,y,z){
  const det=dot(x,cross(y,z));
  for(const v of [cross(y,z),cross(z,x),cross(x,y)])axis(v.map(k=>k/det))
 }
 frame(...['x','y','z'].map(k=>project(c.headAxes[k])));
 const a=project(c.pelvis),b=project(c.chest),forward=b.map((n,i)=>n-a[i]);
 const y=normalize(project(c._.back)),z=normalize(forward),x=normalize(cross(z,y));
 // In projected coordinates the view transform reverses handedness.
 axis(x);axis(y);axis(z.map(n=>n*30/Math.hypot(...forward)));
 axis(a.map((n,i)=>(n+b[i])/2));
 fs.writeSync(out,buf);count++;
}
function group(n,steps,fn){
 for(let h=0;h<n;h++)for(let f=0;f<steps;f++){
  let yaw=h*Math.PI*2/n;
  let pose=fn(f,yaw);pose.root.yaw+=yaw;emit(pose)
 }
}
const log=()=>console.log(count,(count*size/1e6).toFixed(2)+' MB');
extra.renderBase();extra.renderExtra();log();
for(let i=0;i<32;i++)for(let g=0;g<2;g++)for(let j=0;j<8;j++){
 let yaw=i*Math.PI/16,a=(g===0?clips.walk:clips.run).pose(j/8,yaw),b=clips.idle.pose(0,yaw);
 a.root.yaw+=yaw;b.root.yaw+=yaw;
 for(let k=0;k<6;k++)emit(brake(a,b,(k+1)/7));
}
for(let i=0;i<32;i++)for(let j=0;j<8;j++){
 let yaw=i*Math.PI/16,a=clips.walk.pose(walkPhase(j),yaw),b=clips.run.pose(j/8,yaw);
 a.root.yaw+=yaw;b.root.yaw+=yaw;
 for(let k=0;k<5;k++)emit(shiftPose(a,b,(k+1)/6));
}
group(32,312,(f,y)=>f<240?clips.idle.pose(f/240,y):clips.sleep.pose((f-240)/72,y));
group(32,128,(f,y)=>f<32?clips.pawBoth.pose(f/31,y):clips.wake.pose((f-32)/95,y));
group(16,80,(f,y)=>clips.purr360.pose(f/79,y));
group(16,112,(f,y)=>clips.spinFall.pose(f/111,y));
group(32,312,read);log();
carry();group(32,24,doze);log();
header.writeInt32LE(count,8);
const choices=[[.40,0],[.76,.32],[1,.72],[.62,1],[.24,.70],[0,.38]];
for(let key=0;key<3136;key++)for(let i=0;i<12;i++){
 const [h,t]=choices[i%6],sign=i<6?1:-1;emit(adapt(fresh(key),sign*h,sign*t));
}
const legs=['legFL','legFR','legBL','legBR'],mid={};
for(const key of legs){const z=Array.from({length:72},(_,i)=>clips.run.pose(i/72)[key].z);mid[key]=(Math.min(...z)+Math.max(...z))/2}
for(let i=0;i<1280;i++)for(let level of [1,2]){
 const p=fresh(1856+i),cap=1.32+.48*Math.cos(Math.floor(i/20)*Math.PI/32)**4;
 for(let leg of legs)p[leg].z=mid[leg]+(p[leg].z-mid[leg])*(1+(cap-1)*level/2);
 emit(p);
}
log();header.writeInt32LE(count,12);
fs.writeSync(out,header,0,16,0);fs.closeSync(out);

