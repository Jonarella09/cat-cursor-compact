'use strict';
// Bake the same skeleton and renderer as the original stand/sleep animations.
const fs=require('node:fs'), os=require('node:os'), path=require('node:path'), z=require('node:zlib');
const assert=require('node:assert/strict');
try{os.setPriority(0,os.constants.priority.PRIORITY_BELOW_NORMAL);}catch{}
const {createCanvas}=require('../reference/node_modules/@napi-rs/canvas');
require('../reference/core.js');
const [coat='black',mode='sample']=process.argv.slice(2);
if(!['black','orange'].includes(coat))throw Error('bad coat');
const stem=(coat==='orange'?'Orange':'')+'Idle';
const local=ext=>path.join(__dirname,stem+ext);
const N=180,R=240,X=120,Y=156,scale=1.16,canvas=createCanvas(R,R),ctx=canvas.getContext('2d');
const clips=CatClips.clips,stand=240,sleep=72,phases=stand+sleep,D=32;
const raw=new Uint32Array(N*N),before=new Uint32Array(N*N);
const max={width:0,height:0,dx:0,dy:0};
function sample(heading,frame){
  const yaw=heading*2*Math.PI/D;
  const pose=frame<stand?clips.idle.pose(frame/stand,yaw):clips.sleep.pose((frame-stand)/sleep,yaw);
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
  if(x0<1||x1>=R-1||y0<1||y1>=R-1||w<=0||h<=0||w>166||h>144)
    throw Error(JSON.stringify({heading,frame,x0,x1,y0,y1,w,h}));
  const left=Math.max(x1-N+1,Math.min(x0,(R-N)/2));
  const top=Math.max(y1-N+1,Math.min(y0,(R-N)/2));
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
