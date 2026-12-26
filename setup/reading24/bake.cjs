'use strict';
// Sitting and busy clips share the website's rig. No new runtime drawing path.
const fs=require('node:fs'), os=require('node:os'), path=require('node:path'), z=require('node:zlib');
const assert=require('node:assert/strict');
try{os.setPriority(0,os.constants.priority.PRIORITY_BELOW_NORMAL);}catch{}
const {createCanvas}=require('../reference/node_modules/@napi-rs/canvas');
require('../reference/core.js');
const [coat='black',mode='sample']=process.argv.slice(2);
if(!['black','orange'].includes(coat))throw Error('bad coat');
const stem=(coat==='orange'?'Orange':'')+'Read';
const local=ext=>path.join(__dirname,stem+ext);
const N=180,R=240,X=120,Y=156,scale=1.16,canvas=createCanvas(R,R),ctx=canvas.getContext('2d');
const clips=CatClips.clips,phases=312,D=32;
const raw=new Uint32Array(N*N),before=new Uint32Array(N*N);
const max={width:0,height:0,dx:0,dy:0};
const union=Array.from({length:D},()=>[R,R,0,0]);
function smooth(x){x=Math.min(1,Math.max(0,x));return x*x*(3-2*x);}
function poseAt(frame,yaw){
  if(frame<24){
    if(frame===0)return clips.idle.pose(0,yaw);
    if(frame===23)return clips.sit.pose(0,yaw);
    const t=frame/23;
    // Keep the original lead, then resolve its slightly lowered head and
    // tail follow-through onto the loop's blipping phase zero.
    return CatPose.lerp(clips.lieDown.pose(.32*t,yaw),clips.sit.pose(0,yaw),smooth((t-.65)/.35));
  }
  if(frame<184)return clips.sit.pose((frame-24)/160,yaw);
  if(frame<216){
    const t=(frame-184)/31;
    if(t===0)return clips.sit.pose(0,yaw);
    if(t===1)return clips.loading.pose(0,yaw);
    const p=CatPose.lerp(clips.sit.pose(0,yaw),clips.loading.pose(0,yaw),smooth(t));
    p.spinner.phase=.75-.4375*(1-t);return p;
  }
  return clips.loading.pose((frame-216)/96,yaw);
}
function sample(heading,frame){
  const yaw=heading*2*Math.PI/D;
  const pose=poseAt(frame,yaw);
  pose.root.yaw+=yaw;
  ctx.clearRect(0,0,R,R);
  CatRig.draw(ctx,pose,{x:X,y:Y,scale,coat});
  const data=canvas.data(),pixels=new Uint32Array(data.buffer,data.byteOffset,R*R);
  let x0=R,x1=-1,y0=R,y1=-1;
  for(let y=0,i=0;y<R;y++)for(let x=0;x<R;x++,i++){
    if(!pixels[i])continue;
    if(x<x0)x0=x;if(x>x1)x1=x;if(y<y0)y0=y;if(y>y1)y1=y;
  }
  const w=x1-x0+1,h=y1-y0+1;
  const u=union[heading];u[0]=Math.min(u[0],x0);u[1]=Math.min(u[1],y0);
  u[2]=Math.max(u[2],x1);u[3]=Math.max(u[3],y1);
  if(x0<1||x1>=R-1||y0<1||y1>=R-1||w<=0||h<=0||w>166||h>144)
    throw Error(JSON.stringify({heading,frame,x0,x1,y0,y1,w,h}));
  const left=heading>=21&&heading<=28?40:30;
  const top=30;
  assert(x0>=left&&x1<left+N&&y0>=top&&y1<top+N,JSON.stringify({heading,frame,x0,x1,y0,y1,w,h}));
  const dx=left+N/2-X,dy=top+N/2-Y;
  max.width=Math.max(max.width,w);max.height=Math.max(max.height,h);
  max.dx=Math.max(max.dx,Math.abs(dx));max.dy=Math.max(max.dy,Math.abs(dy));
  for(let y=0;y<N;y++){
    let off=(y+top)*R+left,d=y*N;
    for(let i=0;i<N;i++){
      const value=pixels[off+i];
      raw[d+i]=(value&0xff00ff00)|((value&255)<<16)|((value>>16)&255);
    }
  }
  return [dx,dy,x0-left,y0-top,w,h];
}
// Each patch begins with framing, followed by zero or more absolute spans of pixels.
const scratch=Buffer.alloc(4*2*N*N+16);
function patch(bounds,algo,bridge){
  const [dx,dy,l,t,w,h]=bounds;
  scratch.writeInt16LE(dx,0);scratch.writeInt16LE(dy,2);
  scratch[4]=l;scratch[5]=t;scratch[6]=w;scratch[7]=h;
  let bytes=12;
  const hi=raw.length;
  for(let p=0;p<hi;){
    while(p<hi&&before[p]===raw[p])p++;
    if(p===hi)break;
    const start=p;
    do{
      while(p<hi&&before[p]!==raw[p])p++;
      if(bridge==0||p>=hi)break;
      let j=1;
      while(j<=bridge&&p+j<hi&&before[p+j]===raw[p+j])j++;
      if(j>bridge||p+j>=hi)break;
      p+=j;
    }while(p<hi);
    scratch.writeUInt16LE(start,bytes);scratch.writeUInt16LE(p-start,bytes+2);bytes+=4;
    for(let j=start;j<p;j++){
      const v=raw[j],b=before[j];
      const word=algo==='xor'?v^b:algo==='diff'?v-b:v;
      scratch.writeUInt32LE(word>>>0,bytes);bytes+=4;
    }
  }
  scratch.writeUInt32LE(bytes,8);
  return Buffer.from(scratch.subarray(0,bytes));
}
if(mode==='sample'){
  const frames=[0,6,11,16,21,24,55,85,111,139,184,194,203,215,235,254,284,304];
  const sheet=createCanvas(6*N,6*N),g=sheet.getContext('2d');
  g.fillStyle='#cfdfdb';g.fillRect(0,0,6*N,6*N);
  for(let d=0;d<D;d++)for(const [index,frame] of frames.entries()){
    const [dx,dy]=sample(d,frame);
    if(d===0||d===12){
      g.drawImage(canvas,30+dx,30+36+dy,N,N,index%6*N,(Math.floor(index/6)+(d===12?3:0))*N,N,N);
    }
  }
  console.log(max,union.map(([l,t,r,b])=>[l,t,r,b,r-l+1,b-t+1]));
  fs.writeFileSync(local('.png'),sheet.toBuffer('image/png'));
}
if(mode==='render'){
  const frequencies=new Map(), patches=[];
  const crc=Buffer.alloc(D*phases*4); for(let h=0;h<D;h++)for(let f=0;f<phases;f++){
    if(f%12===0)before.fill(0);
    const box=sample(h,f);
    const p=patch(box,'copy',0);
    patches.push(p);crc.writeUInt32LE(z.crc32(Buffer.from(raw.buffer)),4*(h*phases+f));
    if(f===phases-1&&h%4===3)console.log({coat,completed:h+1,colors:frequencies.size});
    for(let i=12;i<p.length;){
      const count=p.readUInt16LE(i+2);i+=4;
      for(let j=0;j<count;j++,i+=4){
        const k=p.readUInt32LE(i);
        frequencies.set(k,(frequencies.get(k)||0)+1);
      }
    }
    before.set(raw);
  }
  const palette=[...frequencies].sort((a,b)=>b[1]-a[1]);
  assert(palette.length<65536);
  const keys=new Map(palette.map(([c],i)=>[c,i]));
  const hist=new Array(6).fill(0);
  const items=[];
  for(const p of patches){
    p.copy(scratch,0,0,8);
    let cursor=0,j=8;
    for(let i=12;i<p.length;){
      const pos=p.readUInt16LE(i),count=p.readUInt16LE(i+2);i+=4;
      const skip=pos-cursor;cursor=pos+count;
      if(skip<1){}else if(skip<=16){scratch[j++]=231+skip;hist[0]++;}
      else if(skip<256){scratch[j++]=248;scratch[j++]=skip;hist[1]++;}
      else{scratch[j++]=249;scratch.writeUInt16LE(skip,j);j+=2;hist[2]++;}
      for(let t=0;t<count;t++,i+=4){
        const k=keys.get(p.readUInt32LE(i));
        if(k<5&&t<count-2){
          let n=1;
          while(n<255&&t+n<count&&p.readUInt32LE(i+4*n)===p.readUInt32LE(i))n++;
          if(n>=3){scratch[j++]=251+k;scratch[j++]=n;i+=4*(n-1);t+=n-1;continue;}
        }
        if(k<200){scratch[j++]=k;hist[3]++;}
        else if(k<8192){scratch[j++]=200+(k>>8);scratch[j++]=k;hist[4]++;}
        else {scratch[j++]=250;scratch.writeUInt16LE(k,j);j+=2;hist[5]++;}
      }
    }
    items.push(Buffer.from(scratch.subarray(0,j)));
  }

  const header=Buffer.alloc(16+4*(items.length+1+keys.size));
  header.write('IDL1');header.writeUInt32LE(N,4);
  header.writeUInt32LE(items.length,8);header.writeUInt32LE(keys.size,12);
  palette.forEach(([color],i)=>header.writeUInt32LE(color,16+4*(items.length+1+i)));
  let size=header.length,largest=0;
  items.forEach((data,i)=>{header.writeUInt32LE(size,16+4*i);size+=data.length;});
  header.writeUInt32LE(size,16+items.length*4);
  for(let i=0;i<items.length;i+=12)largest=Math.max(largest,header.readUInt32LE(16+4*(i+12))-header.readUInt32LE(16+4*i));
  const result={coat,stem,count:items.length,colors:keys.size,size,largest,max,hist};
  console.log(result);
  assert(largest<=65536);
  fs.writeFileSync(local('.frames'),Buffer.concat([header,...items]));
  fs.writeFileSync(local('.crc'),crc);
  fs.writeFileSync(local('.json'),JSON.stringify(result,null,2)+'\n');
}
