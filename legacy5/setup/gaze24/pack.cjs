'use strict'
const fs=require('fs'),path=require('path'),os=require('os')
try {os.setPriority(0,os.constants.priority.PRIORITY_BELOW_NORMAL)} catch{}
const coat=process.argv[2]==='orange'?'Orange':'', out=path.join(__dirname,coat+'Gaze')
const parts=[0,1046,2091],n=3136
function loop(callback){
 let key=0
 for(const i of parts){
  const buf=fs.readFileSync(out+'-'+i+'.raw')
  if(key!==i)throw Error('Part did not fit')
  for(let p=0;p<buf.length;){
   const poses=[]
   for(let j=0;j<12;j++){
      const end=p+buf.readUInt32LE(p)
      poses.push(buf.subarray(p+4,end))
      p=end
   }
   const skip=buf[p]|(buf[p+1]<<6)
   const meta=buf.subarray(p+8,p+12);p+=12
   callback(key,poses,skip,meta)
   key++
  }
 }
 if(key!==n)throw Error('bad key count '+key)
}
const frequencies=new Map()
let maxW=0,maxH=0,omitted=0,skipped=0
const sizes=[]
loop((key,poses,skip,meta)=>{
 if(meta[2]>171||meta[3]>149){omitted++;return}
 maxW=Math.max(maxW,meta[2]);maxH=Math.max(maxH,meta[3])
 for(const [i,pose] of poses.entries()){
  if(skip&(1<<i)){skipped++;continue;}
  sizes.push(pose.length/6)
  for(let j=0;j<pose.length;j+=6){
     const color=pose.readUInt32LE(j+2)
     frequencies.set(color,(frequencies.get(color)||0)+1)
  }
 }
})
const palette=[...frequencies].sort((a,b)=>b[1]-a[1]||a[0]-b[0]).map(row=>row[0])
const map=new Map(palette.map((c,i)=>[c,i]))
if(palette.length>65536)throw Error('palette '+palette.length)
const head=Buffer.alloc(16+(12*n+1)*4+n*6+palette.length*4), masksOffset=16+(12*n+1)*4
head.write('GZE1');head.writeUInt32LE(n,4);head.writeUInt32LE(12,8);head.writeUInt32LE(palette.length,12)
palette.forEach((c,i)=>head.writeUInt32LE(c,masksOffset+n*6+i*4))
const buffer=Buffer.alloc(180*180*5),file=fs.openSync(out+'.frames','w')
let at=fs.writeSync(file,head),max=0
loop((key,poses,skip,meta)=>{
 if(meta[2]>171||meta[3]>149)skip=4095
 const m=masksOffset+key*6
 head.writeUInt16LE(skip,m);meta.copy(head,m+2)
 for(let i=0;i<12;i++){
  head.writeUInt32LE(at,16+(12*key+i)*4)
  if(skip&(1<<i))continue
  const pose=poses[i]
  let p=0,q=0
  for(let j=0;j<pose.length;){
    const offset=pose.readUInt16LE(j),color=pose.readUInt32LE(j+2)
    const delta=offset-q
    if(delta>0){
      if(delta<=26)buffer[p++]=223+delta
      else if(delta<=255){buffer[p++]=250;buffer[p++]=delta}
      else{buffer[p++]=251;buffer.writeUInt16LE(delta,p);p+=2}
    }
    q=offset+1;j+=6
    const index=map.get(color)
    let run=1
    if(index<4){
       while(j<pose.length&&run<255&&pose.readUInt16LE(j)===q&&pose.readUInt32LE(j+2)===color){run++;q++;j+=6}
    }
    if(run>1){buffer[p++]=252+index;buffer[p++]=run}
    else if(index<192)buffer[p++]=index
    else if(index<7936){buffer[p++]=192+(index>>8);buffer[p++]=index&255}
    else {buffer[p++]=223;buffer.writeUInt16LE(index,p);p+=2}
  }
  at+=fs.writeSync(file,buffer,0,p);max=Math.max(max,p)
 }
})
head.writeUInt32LE(at,masksOffset-4)
fs.writeSync(file,head,0,head.length,0);fs.closeSync(file)
fs.writeFileSync(out+'.crc',Buffer.concat(parts.map(i=>fs.readFileSync(out+'-'+i+'.crc'))))
sizes.sort((a,b)=>a-b)
const stats={coat:coat||'Black',maxW,maxH,omitted,skipped,records:sizes.length,median:sizes[sizes.length>>1],maxDiff:sizes.at(-1),colors:palette.length,largestBytes:max,bytes:at}
fs.writeFileSync(out+'.json',JSON.stringify(stats,null,2));console.log(stats)
