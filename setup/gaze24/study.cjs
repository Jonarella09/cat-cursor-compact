'use strict'
const {createCanvas}=require('../reference/node_modules/@napi-rs/canvas')
require('../reference/core.js')
const fs=require('fs'),path=require('path'),os=require('os')
try {os.setPriority(0,os.constants.priority.PRIORITY_BELOW_NORMAL)} catch{}
const N=180,R=240,X=120,Y=156,scale=1.16
const canvas=createCanvas(R,R),ctx=canvas.getContext('2d')
function fresh(key) {
    const group=key<64?'idle':key<1856?'walk':'run'
    const steps=group==='idle'?1:group==='walk'?28:20
    const local=key-(group==='idle'?0:group==='walk'?64:1856)
    const yaw=2*Math.PI*(Math.floor(local/steps))/64
    const pose=CatClips.clips[group].pose((local%steps)/steps,yaw)
    pose.root.yaw+=yaw;return pose
}
function adapt(p,h,t){
    if(h){
        p.eyes.lookX=h*.78;
        p.head.yaw+=h*.09;
        p.head.roll-=h*.026;
        const near=h>0?p.earL:p.earR,far=h>0?p.earR:p.earL;
        near.pitch+=.12*Math.abs(h);near.splay+=.14*Math.abs(h)
        far.pitch-=.04*Math.abs(h);far.splay-=.03*Math.abs(h)
    }
    if(t){
        p.tail.side+=.115*t;p.tail.curlSide+=.24*t
    }
    return p
}
function draw(pose,coat){
    ctx.clearRect(0,0,R,R);CatRig.draw(ctx,pose,{x:X,y:Y,scale,coat});
    const raw=canvas.data()
    return new Uint32Array(raw.buffer,raw.byteOffset,R*R)
}
if(require.main===module){
 for(const coat of ['black','orange']){
  const start=performance.now(),n=50
  const hist=Array.from({length:3},()=>({diff:0,groups:0,changed:0,cols:new Map()}))
  for(let i=0;i<n;i++){
    const key=(i*541)%3136, base=draw(fresh(key),coat).slice()
    for(const [what,[h,t]] of [[1,0],[0,-1],[1,-1]].entries()){
      const arr=draw(adapt(fresh(key),h,t),coat)
      let group=false;const r=hist[what]
      for(let j=0;j<arr.length;j++){
        if(arr[j]!==base[j]){
          r.diff++;if(!group)r.groups++;group=true
          r.cols.set(arr[j],(r.cols.get(arr[j])||0)+1)
        }else group=false
      }
    }
  }
  console.log(coat,(performance.now()-start)/(n*4),hist.map(({diff,groups,cols})=>({diff:diff/n,groups:groups/n,n:cols.size,top:[...cols.values()].sort((a,b)=>b-a).slice(0,200).reduce((a,b)=>a+b,0)/diff})))
 }
}
module.exports={fresh,draw,adapt,N,R,X,Y,scale,canvas}

