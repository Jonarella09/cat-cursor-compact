'use strict';
// Build each atlas offline in a separate invocation. No rendering library is
// shipped with the Windows app. Use the same local rig and renderer as atlas.cjs.
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
try { os.setPriority(0, os.constants.priority.PRIORITY_BELOW_NORMAL); } catch {}
const { createCanvas } = require('../reference/node_modules/@napi-rs/canvas');
require('../reference/core.js');

const [coat='black']=process.argv.slice(2);
if(!['orange','black'].includes(coat))throw Error('Use black or orange');
const bank='carry', stem=coat==='orange'?'OrangeCarry':'Carry';
const local = ext => path.join(__dirname, stem + ext);
const N=180, R=240, X=120, Y=156, scale=1.16;
const canvas=createCanvas(R,R),ctx=canvas.getContext('2d');
const clips=CatClips.clips;
const sheet=createCanvas(8*N,4*N),preview=sheet.getContext('2d');
preview.fillStyle='#e8e9ed';preview.fillRect(0,0,8*N,4*N);
const headerCount=64*28;
const frequencies=new Map(), frames=[];
const raw=new Uint32Array(N*N), runs=Buffer.allocUnsafe(8+6*N*N);
let maxW=0,maxH=0,largest=0,minDX=N,minDY=N,maxDX=-N,maxDY=-N;
const start=performance.now();

// CAT2 stores a single frequency-ordered BGRA palette. Keep each image as a
// lightweight run list until all color frequencies are known, then stream out.
function sample(pose, heading, phase) {
  ctx.clearRect(0,0,R,R);
  CatRig.draw(ctx,pose,{x:X,y:Y,scale,coat});
  const data=canvas.data();
  const pixels=new Uint32Array(data.buffer,data.byteOffset,R*R);
  let x0=R,x1=-1,y0=R,y1=-1;
  for(let y=0,i=0;y<R;y++)for(let x=0;x<R;x++,i++){
    if(!pixels[i])continue;
    if(x<x0)x0=x;if(x>x1)x1=x;if(y<y0)y0=y;if(y>y1)y1=y;
  }
  const w=x1-x0+1,h=y1-y0+1;
  if(x0<1||x1>=R-1||y0<1||y1>=R-1||w<=0||h<=0||w>N||h>N)
    throw Error(JSON.stringify({heading,phase,x0,x1,y0,y1,w,h}));
  const left=Math.max(x1-N+1,Math.min(x0,(R-N)/2));
  const top=Math.max(y1-N+1,Math.min(y0,(R-N)/2));
  const dx=left+N/2-X,dy=top+N/2-Y;
  maxW=Math.max(maxW,w); maxH=Math.max(maxH,h);
  minDX=Math.min(minDX,dx);minDY=Math.min(minDY,dy);
  maxDX=Math.max(maxDX,dx);maxDY=Math.max(maxDY,dy);
  runs.writeInt16LE(dx,0);runs.writeInt16LE(dy,2);
  runs[4]=x0-left;runs[5]=y0-top;runs[6]=w;runs[7]=h;
  for(let y=0;y<N;y++){
    const offset=(y+top)*R+left;
    raw.set(pixels.subarray(offset,offset+N),y*N);
  }
  let bytes=8;
  for(let p=0;p<raw.length;){
    const start=p, rgba=raw[p++];
    while(p<raw.length&&raw[p]===rgba)p++;
    const bgra=((rgba&0xff00ff00)|((rgba&255)<<16)|((rgba>>16)&255))>>>0;
    frequencies.set(bgra,(frequencies.get(bgra)||0)+p-start);
    runs.writeUInt32LE(bgra,bytes);
    runs.writeUInt16LE(p-start,bytes+4);bytes+=6;
  }
  frames.push(Buffer.from(runs.subarray(0,bytes)));
}


function renderCarry(){
 const {TUNE}=CatController;
 TUNE.faceAfter=TUNE.sitAfter=TUNE.sleepAfter=TUNE.soft.lenMin=Infinity;
 for(let d=0;d<64;++d){
   const yaw=d*2*Math.PI/64;
   const grab=CatController.create({x:400,y:300,heading:yaw,scale});
   grab.pointerMove(400,300,0);grab.grab({height:2,dy:0});
   let base,t=0;
   while(t<440-.001){const dt=Math.min(1000/60,440-t);t+=dt;base=grab.update(dt/1000,t).pose}
   const row=d===16?0:d===7?1:d===43?2:d===0?3:-1;
   for(let k=0;k<28;k++){
     const u=k/20,walk=clips.walk.pose(u,yaw),p=structuredClone(base);
     if(k<20){
       // Walk in the rear, maintain both paws at the authored grip point.
       const wave=Math.sin(u*Math.PI*2),bounce=-Math.cos(u*Math.PI*4);
       for(let leg of ['legBL','legBR']){
         p[leg]={...walk[leg]};p[leg].z=-21.7+.89*(walk[leg].z+17);
       }
       p.pelvis.x+=walk.pelvis.x*.8; p.pelvis.y+=.94*bounce;
       p.pelvis.roll+=walk.pelvis.roll*.86;
       p.chest.x+=walk.chest.x*.4;p.chest.y+=.6*bounce;
       p.chest.roll+=walk.chest.roll*.55;
       p.head.x+=walk.head.x*.55; p.head.y+=.7*Math.sin((u-.18)*Math.PI*4);
       p.head.roll+=.055*wave; p.earL.pitch+=.05*wave;p.earR.pitch-=.05*wave;
       p.tail.side+=.083*wave;p.tail.curlSide+=.18*Math.sin((u-.12)*Math.PI*2);
       p.tail.curlUp+=.06*Math.sin((u-.15)*Math.PI*4);
       sample(p,d,k);
     }else{
       const idle=clips.idle.pose(0,yaw);idle.root.yaw+=yaw;
       const x=(k-19)/9;
       const interp=CatPose.lerp(idle,p,x);
       interp.head=CatPose.lerp(idle,p,x*(.86+.14*x)).head;
       interp.tail=CatPose.lerp(idle,p,x*(.70+.3*x)).tail;
       sample(interp,d,k);
     }
     if(row>=0&&[0,3,6,8,11,15,17,19].includes(k)){
       const col=[0,3,6,8,11,15,17,19].indexOf(k);
       preview.drawImage(canvas,30,30,N,N,col*N,row*N,N,N);
     }
   }
   if(d%16===15)progress();
 }
}
function progress(){
  console.log({stem,count:frames.length,colors:frequencies.size,maxW,maxH,seconds:+((performance.now()-start)/1000).toFixed(2)});
}

function write(){
  if(frames.length!==headerCount)throw Error('Pose count mismatch');
  const palette=[...frequencies].sort((a,b)=>b[1]-a[1]||a[0]-b[0]).map(e=>e[0]);
  if(palette.length>32768)throw Error('Palette exceeds CAT2 limit, count '+palette.length);
  const keys=new Map(palette.map((c,i)=>[c,i]));
  const header=Buffer.alloc(16+(frames.length+1+palette.length)*4);
  header.write('CAT2');header.writeUInt32LE(N,4);
  header.writeUInt32LE(frames.length,8);header.writeUInt32LE(palette.length,12);
  palette.forEach((c,i)=>header.writeUInt32LE(c,16+(frames.length+1+i)*4));
  const fd=fs.openSync(local('.frames'),'w'), block=Buffer.alloc(N*N*2+8);
  let pos=fs.writeSync(fd,header);
  try {
    for(const [idx,frame] of frames.entries()){
      header.writeUInt32LE(pos,16+idx*4);
      frame.copy(block,0,0,8);
      let j=8;
      for(let i=8;i<frame.length;i+=6){
        const k=keys.get(frame.readUInt32LE(i));
        let n=frame.readUInt16LE(i+4);
        while(n>0){
          const chunk=k<128?Math.min(257,n):1;n-=chunk;
          block.writeUInt16LE(chunk===1?k:0x8000|(k<<8)|(chunk-2),j);j+=2;
        }
      }
      largest=Math.max(largest,j);pos+=fs.writeSync(fd,block,0,j);
    }
    header.writeUInt32LE(pos,16+frames.length*4);
    fs.writeSync(fd,header,0,header.length,0);
  }finally{fs.closeSync(fd);}
  const result={stem,coat,bank,count:frames.length,palette:palette.length,bytes:pos,largest,maxW,maxH,minDX,maxDX,minDY,maxDY};
  fs.writeFileSync(local('.json'),JSON.stringify(result,null,2)+'\n');
  console.log(result);
}
if(require.main===module){
  renderCarry();
  fs.writeFileSync(local('.png'),sheet.toBuffer('image/png'));
  write();
}




