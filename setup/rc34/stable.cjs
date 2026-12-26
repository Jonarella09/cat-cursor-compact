// Align the support rectangles over a whole stationary clip. Pixel data is unchanged.
const fs=require("fs");
for(const coat of ['','Orange'])for(const clip of ["Breathe","Sit","Dream"])for(let i=0;i<8;i++){
 let file='stage/App/'+coat+clip+i+'.frames',b=fs.readFileSync(file),n=b.readUInt32LE(8);
 for(let h=0;h<4;h++){
  let poses=n/4,lo=h*poses+(clip==="Dream"?428:0),hi=(h+1)*poses;
  let x0=180,x1=0,y0=180,y1=0,idx=[];
  for(let k=lo;k<hi;k++){
    let a=b.readUInt32LE(16+k*4)+4;
    x0=Math.min(x0,b[a]);x1=Math.max(x1,b[a]+b[a+2]);y0=Math.min(y0,b[a+1]);y1=Math.max(y1,b[a+1]+b[a+3]);idx.push(a);
  }
  if(x1-x0>171||y1-y0>149)throw Error(file);
  for(let a of idx)b.set([x0,y0,x1-x0,y1-y0],a);
 }
 fs.writeFileSync(file,b);
}
