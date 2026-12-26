const fs=require('fs'),dir='stage/App/';
const arr=Buffer.alloc((85824+90240)*2);
let k=0;function collect(name){
 const bytes=fs.readFileSync(dir+'Orange'+name+'.frames');
 if(!['CAT2','IDL1'].includes(bytes.toString('utf8',0,4)))throw Error(name);
 for(let j=0;j<bytes.readUInt32LE(8);j++) {
  let pos=bytes.readUInt32LE(16+j*4), x=bytes.readInt16LE(pos),y=bytes.readInt16LE(pos+2);
  arr.writeInt8(x,k*2);arr.writeInt8(y,k*2+1);k++;
 }
}
for(let n of ['','Extra','Brake','Shift','Idle','Action','Purr','Purr2','Spin','Read','Carry','Doze'])collect(n);
if(k!==45632)throw Error(k);
for(let i=0;i<3136*12+1280*2;i++){
 let key=i<3136*12?Math.floor(i/12):1856+Math.floor((i-3136*12)/2);
 arr.writeInt16LE(arr.readInt16LE(key*2),k++*2);
}
for(let n of ['Dream','Tiptoe','Land','Breathe','Sit'])for(let g=0;g<8;g++)collect(n+g);
if(k!==arr.length/2)throw Error(k);
let p={};for(let i=0;i<k;i++){let key=arr.readInt8(2*i)+','+arr.readInt8(2*i+1);p[key]=(p[key]||0)+1}
console.log(Object.keys(p).length,Object.entries(p).sort((a,b)=>b[1]-a[1]).slice(0,6));
fs.writeFileSync(dir+'CoatOrigins.bin',arr);
