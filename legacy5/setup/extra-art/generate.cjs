'use strict';
// Build each atlas offline in a separate invocation. No rendering library is
// shipped with the Windows app. Use the same local rig and renderer as atlas.cjs.
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
try { os.setPriority(0, os.constants.priority.PRIORITY_BELOW_NORMAL); } catch {}
const { createCanvas } = require('../reference/node_modules/@napi-rs/canvas');
require('../reference/core.js');

const [coat = 'black', bank = 'extra'] = process.argv.slice(2);
if (!['black', 'orange'].includes(coat) || !['base','extra'].includes(bank))
  throw Error('Usage: node generate.cjs black|orange base|extra');
const stem = (coat==='orange'?'Orange':'') + (bank==='extra'?'Extra':coat==='orange'?'':'Cat');
const local = ext => path.join(__dirname, stem + ext);
const N=180, R=240, X=120, Y=156, scale=1.16;
const canvas=createCanvas(R,R),ctx=canvas.getContext('2d');
const clips=CatClips.clips;
const phases=[0,5,10,17,22,31,36,41,46,51,57,66,74,79,88,95,96,98,100,102,107,113,118,124];
const sheet=createCanvas(6*N,4*N), preview=sheet.getContext('2d');
preview.fillStyle='#e8e9ed';preview.fillRect(0,0,6*N,4*N);
const headerCount=bank==='extra'?4096:7488;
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
  const at=bank==='extra'?(heading===3?phases.indexOf(phase):-1):
    (phase<0?-1:[0,9,16,39].indexOf(heading)*6+phase);
  if(at>=0)
    preview.drawImage(canvas,left,top,N,N,(at%6)*N,Math.floor(at/6)*N,N,N);
}

function curve(t){t=Math.max(0,Math.min(1,t));return t*t*(3-2*t);}
function extra(phase,yaw){
  if(phase<32)return clips.idle.pose(phase/32,yaw);
  if(phase<80)return clips.lieDown.pose((phase-32)/47,yaw);
  if(phase<96)return clips.sleep.pose((phase-80)/16,yaw);
  if(phase>=102)return clips.roll.pose((phase-102)/26,yaw);
  // Six in-between frames compress the body first, then draw the tail in.
  // Reverse these exact poses to let the tail unfurl on landing.
  const a=clips.idle.pose(0,yaw), b=clips.roll.pose(0,yaw), t=(phase-95)/7;
  const pose=CatPose.lerp(a,b,curve(t));
  pose.tail=CatPose.lerp(a,b,curve((t-0.09)/0.91)).tail;
  return pose;
}
function renderExtra(){
  for(let d=0;d<32;d++){
    const yaw=d*2*Math.PI/32;
    for(let f=0;f<128;f++){
      const pose=extra(f,yaw);pose.root.yaw+=yaw;
      sample(pose,d,f);
    }
    if((d+1)%8===0)progress();
  }
}
function renderBase(){
  const groups=[['idle',1],['walk',28],['run',20],['pawLeft',26],['pawRight',26],['drag',16]];
  const {TUNE}=CatController;
  TUNE.faceAfter=TUNE.sitAfter=TUNE.sleepAfter=TUNE.soft.lenMin=Infinity;
  for(const [group,[name,steps]] of groups.entries()){
    const clip=clips[name];
    for(let d=0;d<64;d++){
      const yaw=d*2*Math.PI/64;
      let grab=null,t=0;
      if(name==='drag'){
        grab=CatController.create({x:400,y:300,heading:yaw,scale});
        grab.pointerMove(400,300,0);grab.grab({height:2,dy:0});
      }
      for(let f=0;f<steps;f++){
        let pose;
        if(grab){
          const target=(.44+2.8*f/steps)*1000;
          while(t<target-.001){
            const dt=Math.min(1000/60,target-t);t+=dt;
            pose=grab.update(dt/1000,t).pose;
          }
        }else{
          pose=clip.pose(f/(clip.loop?steps:steps-1),yaw);pose.root.yaw+=yaw;
        }
        sample(pose,d,f===(group===3||group===4?10:Math.floor(steps*.3))?group:-1);
      }
    }
    progress();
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
if(bank==='extra')renderExtra();else renderBase();
fs.writeFileSync(local('.png'),sheet.toBuffer('image/png'));
write();
