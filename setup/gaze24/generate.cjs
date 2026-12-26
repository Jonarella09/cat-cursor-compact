'use strict'
const {fresh,draw,adapt,N,R,X,Y,scale,canvas}=require('./study.cjs')
const fs=require('fs'),path=require('path'),os=require('os')
const [coat,startText,endText]=process.argv.slice(2),start=+startText,end=+endText
const prefix=coat==='black'?'':'Orange'
const stem=path.join(__dirname,prefix+'Gaze-'+start)
const base=fs.readFileSync(path.join(__dirname,'../extra-art',prefix?'Orange.frames':'Cat.frames'))
function header(key){return base.readUInt32LE(16+key*4)}
const colors=base.readUInt32LE(12),offset=16+4*(base.readUInt32LE(8)+1)
const palette=new Uint32Array(base.buffer,base.byteOffset+offset,colors)
const original=new Uint32Array(N*N),hits=new Uint8Array(N*N)
const stage=Buffer.allocUnsafe(20*N*N),words=Buffer.allocUnsafe(4),mask=Buffer.alloc(8)
let minDx=100,maxDx=0,clipped=0,collisions=0,maxW=0,maxH=0,changed=0
const fd=fs.openSync(stem+'.raw','w')
const crc=new Uint32Array((end-start)*12)
const choices=[[.40,0],[.76,.32],[1,.72],[.62,1],[.24,.70],[0,.38]]
const begin=performance.now()
function read(key){
 const a=header(key),b=header(key+1)
 let cursor=0
 for(let j=a+8;j<b;j+=2){
    let n=base.readUInt16LE(j)
    if(n<32768)original[cursor++]=palette[n]
    else{let count=(n&255)+2;original.fill(palette[n>>8&127],cursor,cursor+count);cursor+=count}
 }
 if(cursor!==N*N)throw Error('bad CAT2')
 return [base.readInt16LE(a),base.readInt16LE(a+2),base[a+4],base[a+5],base[a+6],base[a+7]]
}
const raw=new Uint32Array(N*N)
const {crc32}=require('node:zlib')
const crcBytes=Buffer.from(raw.buffer)
for(let k=start;k<end;k++){
 const [dx,dy,bx,by,bw,bh]=read(k)
 hits.fill(0);mask.fill(0)
 const x0=dx+X-N/2,y0=dy+Y-N/2
 let lowX=bx,lowY=by,highX=bx+bw-1,highY=by+bh-1
 for(let id=-1;id<12;id++){
    if(id<0&&(k%32!==0))continue
    const sign=id<6?1:-1
    const [h,t]=id<0?[0,0]:choices[id%6]
    const frame=draw(adapt(fresh(k),sign*h,sign*t),coat)
    let p=0,s=4
    for(let y=0;y<N;y++)for(let x=0,q=(y+y0)*R+x0;x<N;x++,q++,p++){
       let rgba=frame[q]
       const bgra=((rgba&0xff00ff00)|((rgba&255)<<16)|((rgba>>16)&255))>>>0
       raw[p]=bgra
       if(bgra===original[p])continue
       if(id<0)throw Error(JSON.stringify({k,p,orig:original[p],bgra}))
       lowX=Math.min(x,lowX);highX=Math.max(x,highX);lowY=Math.min(y,lowY);highY=Math.max(y,highY)
       stage.writeUInt16LE(p,s);stage.writeUInt32LE(bgra,s+2);s+=6
    }
    if(id<0)continue
    let crop=false
    for(let y=0;y<R;y++)if(frame[y*R+x0-1]||frame[y*R+x0+N])crop=true
    for(let x=0;x<R;x++)if(frame[(y0-1)*R+x]||frame[(y0+N)*R+x])crop=true
    if(crop){
        mask[Math.floor(id/6)]|=1<<(id%6);clipped++
    }
    crc[(k-start)*12+id]=crc32(crcBytes)
    changed+=(s-4)/6
    stage.writeUInt32LE(s,0);fs.writeSync(fd,stage,0,s)
 }
 if(mask.subarray(0,6).some(x=>x))collisions++
 maxW=Math.max(maxW,highX+1-lowX);maxH=Math.max(maxH,highY+1-lowY)
 stage[0]=lowX;stage[1]=lowY;stage[2]=highX+1-lowX;stage[3]=highY+1-lowY
 fs.writeSync(fd,mask);fs.writeSync(fd,stage,0,4)
 if((k-start)%160===0)console.log({coat,start,k,seconds:(performance.now()-begin)/1000,maxW,maxH,collisions,clipped})
}
fs.closeSync(fd)
fs.writeFileSync(stem+'.crc',Buffer.from(crc.buffer))
console.log({coat,start,end,maxW,maxH,clipped,collisions,changed,seconds:(performance.now()-begin)/1000})

