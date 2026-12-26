'use strict';
const fs=require('node:fs'), path=require('node:path'), assert=require('node:assert/strict');
for(const stem of ['Read','OrangeRead']){
  const file=path.join(__dirname,stem+'.frames'),b=fs.readFileSync(file);
  let maxW=0,maxH=0;
  for(let d=0;d<32;d++)for(const [start,count] of [[0,24],[24,288]]){
    let l=180,t=180,r=0,bottom=0;
    const frame=i=>b.readUInt32LE(16+4*(d*312+start+i));
    for(let i=0;i<count;i++){
      const at=frame(i);
      assert(b.readInt16LE(at)===(d>=21&&d<=28?10:0)&&b.readInt16LE(at+2)===-36);
      l=Math.min(l,b[at+4]);t=Math.min(t,b[at+5]);
      r=Math.max(r,b[at+4]+b[at+6]);bottom=Math.max(bottom,b[at+5]+b[at+7]);
    }
    const w=r-l,h=bottom-t;
    maxW=Math.max(maxW,w);maxH=Math.max(maxH,h);
    assert(w<=166&&h<=144);
    for(let i=0;i<count;i++){
      const at=frame(i);b[at+4]=l;b[at+5]=t;b[at+6]=w;b[at+7]=h;
    }
  }
  fs.writeFileSync(file,b);
  console.log({stem,maxW,maxH});
}
