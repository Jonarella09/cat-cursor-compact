const {fresh,draw,N,R,X,Y}=require('../gaze24/study.cjs'),fs=require('fs'),path=require('path')
const legs=['legFL','legFR','legBL','legBR'],mid={}
for(const key of legs){const z=Array.from({length:72},(_,i)=>CatClips.clips.run.pose(i/72)[key].z);mid[key]=(Math.min(...z)+Math.max(...z))/2}
for(const coat of ['black','orange']){
const base=fs.readFileSync(path.join(__dirname,'../extra-art',coat=='black'?'Cat.frames':'Orange.frames')),start=(base.readUInt32LE(8)+1)*4+16
const colors=new Uint32Array(base.buffer,base.byteOffset+start,base.readUInt32LE(12)),src=new Uint32Array(N*N),prev=new Uint32Array(N*N)
const palette=new Map(),arr=[],table=[],ranges=[[],[],[]],levels=[[],[]],n=1280*2
let changed=0,clipped=0,largest=0,maxw=0,maxh=0
for(let id=0;id<1280;id++){
 const key=id+1856,z=base.readUInt32LE(16+key*4),end=base.readUInt32LE(20+key*4)
 let j=0;for(let i=z+8;i<end;i+=2){const c=base.readUInt16LE(i);if(c<32768)src[j++]=colors[c];else{let length=(c&255)+2;src.fill(colors[(c>>8)&127],j,j+length);j+=length}}
 const x0=base.readInt16LE(z)+X-N/2,y0=base.readInt16LE(z+2)+Y-N/2
 const cap=1.32+.48*Math.cos(Math.floor(id/20)*Math.PI/32)**4
 for(let level=0;level<=2;level++){
  const pose=fresh(key)
  for(let leg of legs)pose[leg].z=mid[leg]+(pose[leg].z-mid[leg])*(1+(cap-1)*level/2)
  if(Math.floor(id/20)==16)ranges[level].push(pose.legFL.z)
  const data=draw(pose,coat)
  let xL=N,xR=0,yL=N,yR=0,s=0
  for(let y=0;y<R;y++)if(data[y*R+x0-1]||data[y*R+x0+N])clipped++
  for(let x=0;x<R;x++)if(data[(y0-1)*R+x]||data[(y0+N)*R+x])clipped++
  let bytes=Buffer.allocUnsafe(4*N*N+4),at=4
  for(let y=0,k=0;y<N;y++)for(let i=0;i<N;i++,k++){
   let rgba=data[(y+y0)*R+i+x0],bgra=((rgba&0xff00ff00)|((rgba&255)<<16)|((rgba>>16)&255))>>>0
   if(level>0)s+=Math.abs((bgra>>>24)-(prev[k]>>>24))
   prev[k]=bgra
   if(src[k]===bgra)continue
   if(level===0)throw Error(JSON.stringify({key,k,bgra,orig:src[k]}))
   if(!palette.has(bgra))palette.set(bgra,palette.size)
   bytes.writeUInt16LE(k,at);bytes.writeUInt16LE(palette.get(bgra),at+2);at+=4
   xL=Math.min(xL,i);xR=Math.max(xR,i);yL=Math.min(yL,y);yR=Math.max(yR,y)
  }
  if(level===0)continue
  const w=xR-xL+1,h=yR-yL+1
  bytes[0]=xL;bytes[1]=yL;bytes[2]=w;bytes[3]=h
  maxw=Math.max(maxw,w);maxh=Math.max(maxh,h);largest=Math.max(largest,at)
  changed+=(at-4)/4
  levels[level-1].push(s/255)
  table.push(Buffer.from(bytes.subarray(0,at)))
 }
}
function stats(a){a.sort((x,y)=>x-y);return [.5,.95,1].map(p=>+a[Math.floor((a.length-1)*p)].toFixed(1))}
const header=Buffer.alloc(12+(n+1+palette.size)*4)
header.write('RCH1');header.writeUInt32LE(n,4);header.writeUInt32LE(palette.size,8)
for(const [color,id] of palette)header.writeUInt32LE(color,12+4*(n+1+id))
let at=header.length;for(let i=0;i<table.length;i++){header.writeUInt32LE(at,12+i*4);at+=table[i].length}
header.writeUInt32LE(at,12+n*4)
const name=coat=='black'?'Reach':'OrangeReach'
console.log(JSON.stringify({name,n,bytes:at,clipped,maxw,maxh,largest,changed,colors:palette.size,seams:levels.map(stats),ranges:ranges.map(a=>Math.max(...a)-Math.min(...a))}))
if(clipped||at>12e6)throw Error("inspect clipping/size")
fs.writeFileSync(path.join(__dirname,name+'.frames'),Buffer.concat([header,...table]))
}

