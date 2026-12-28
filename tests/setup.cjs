'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict');
const fs=require('node:fs'), path=require('node:path'), os=require('node:os');
const {spawnSync}=require('node:child_process');
const {createHash}=require('node:crypto');
function fixture(t){
    const root=fs.mkdtempSync(path.join(os.tmpdir(),'CatCursor601-'));
    t.after(()=>fs.rmSync(root,{recursive:true,force:true}));
    const setup=path.join(root,'Setup'),runtime=path.join(setup,'runtime'),app=path.join(root,'Cat Cursor Compact');
    fs.mkdirSync(path.join(runtime,'App'),{recursive:true});
    fs.copyFileSync(path.join(__dirname,'../setup/prepare.cjs'),path.join(setup,'prepare.cjs'));
    const files={};
    for(const key of ['App/CatCursorCompact.exe','Cat Cursor with dot.exe']){
        fs.writeFileSync(path.join(runtime,key),'demo');
        files[key]=[4,createHash('sha256').update('demo').digest('hex')];
    }
    fs.writeFileSync(path.join(setup,'v601.json'),JSON.stringify(files));
    const run=()=>spawnSync(process.execPath,[path.join(setup,'prepare.cjs')],{encoding:'utf8'});
    return {run,app,setup,runtime};
}
test('prepare and repeat without changing user data',t=>{
    const {run,app}=fixture(t);
    assert.equal(run().status,0);
    const cat=path.join(app,'App','My cat.json');
    fs.writeFileSync(cat,'art');
    assert.equal(run().status,0);
    assert.equal(fs.readFileSync(cat,'utf8'),'art');
});
for(const problem of ['truncated','wrong hash','missing','extra','existing folder','false receipt']){
    test('refuse '+problem,t=>{
        const {run,app,setup,runtime}=fixture(t);
        const f=path.join(runtime,'App','CatCursorCompact.exe');
        if(problem==='truncated')fs.writeFileSync(f,'x');
        if(problem==='wrong hash')fs.writeFileSync(f,'xxxx');
        if(problem==='missing')fs.unlinkSync(f);
        if(problem==='extra')fs.writeFileSync(path.join(runtime,'App','My cat.json'),'test');
        if(problem==='false receipt')fs.writeFileSync(path.join(runtime,'Installed files.json'),'{}');
        if(problem==='existing folder'){fs.mkdirSync(app);fs.writeFileSync(path.join(app,'private'),'saved')}
        assert.equal(run().status,1);
        assert.match(fs.readFileSync(path.join(setup,'setup.log'),'utf8'),/Error: /);
        assert.ok(!fs.existsSync(path.join(app,'Cat Cursor with dot.exe')));
        if(problem==='existing folder')assert.equal(fs.readFileSync(path.join(app,'private'),'utf8'),'saved');
    });
}

test('only interactive setup registers, after the verified directory move',t=>{
    const {run,app,setup}=fixture(t);
    const probe=path.join(setup,'record.cjs');
    fs.writeFileSync(probe,[
        "const fs=require('node:fs'),path=require('node:path');",
        "require('node:child_process').spawnSync=(exe,args,opts)=>{",
        " if(!fs.existsSync(exe)||!fs.existsSync(path.join(opts.cwd,'..','Installed files.json')))throw Error('Too early');",
        " fs.appendFileSync(path.join(__dirname,'called'),JSON.stringify([exe,args,opts.cwd]));return {status:0};",
        "};"
    ].join('\n'));
    const go=(args=[])=>spawnSync(process.execPath,['--require',probe,path.join(setup,'prepare.cjs'),...args],{encoding:'utf8'});
    const trace=path.join(setup,'called');
    assert.equal(go(['--interactive-install']).status,0);
    assert.equal(go(['--interactive-install']).status,0);
    assert.deepEqual(JSON.parse(fs.readFileSync(trace,'utf8')),[path.join(app,'App','CatCursorCompact.exe'),['--register-start'],path.join(app,'App')]);
    const other=fixture(t);
    assert.equal(spawnSync(process.execPath,['--require',probe,path.join(other.setup,'prepare.cjs')]).status,0);
    assert.equal(JSON.parse(fs.readFileSync(trace,'utf8'))[0],path.join(app,'App','CatCursorCompact.exe'));
});
