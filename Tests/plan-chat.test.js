'use strict';
const test=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs'), os=require('node:os'), path=require('node:path');

test('six-turn planner replay, one model turn per proposal and none for approvals or monitoring',async t=>{
  const folder=fs.mkdtempSync(path.join(os.tmpdir(),'plans-'));
  t.after(()=>fs.rmSync(folder,{recursive:true,force:true}));
  const done=Promise.withResolvers(), prompts=[], replies=[], orders=[], reads=[];
  const messages=['I just landed lets get the base setup','Approved','implement stage 2','Approved',
    'Lets make a plan on how to get a freezer setup including power','Yes',null,null,null,'/progress','/untrack','Yes'];
  const ok=(result,receipt)=>JSON.stringify({ok:true,result,receipt});
  let line=0,revision=0;
  const send=async req=>{
    if (req.cmd==='listen') {
      if (!messages.length) { done.resolve(); return new Promise(()=>{}); }
      const msg=messages.shift();
      if (msg) line++;
      return ok({messages:msg?[msg]:[],colony:'test',scope:'A:1:1',mapId:1,firstLine:line,lastLine:line,
        to:'ChatGPT',now:'running',tick:100+revision,revision:++revision,readOnly:false});
    }
    if (req.cmd==='say') { replies.push(req.args.text); return ok({shown:true,line:++line}); }
    if (req.cmd==='help' || req.cmd==='usage-report') return ok({});
    if (req.cmd==='execute-plan') {
      orders.push(req);
      return ok({plan:req.args.plan,state:'accepted',summary:'1/1 orders accepted. Work completion unverified.',
        steps:[{state:'accepted',summary:'build wall'}]},{id:'testreceipt',state:'submitted'});
    }
    reads.push(req);
    return ok({tick:100+revision,grids:revision>=9?1:0,priorities:['sample']});
  };
  require.cache[require.resolve('../Tools/server/link')]={loaded:true,exports:{folder,send}};
  const metrics=require('../Tools/server/metrics');
  const ask=async(prompt,state)=>{
    prompts.push(prompt);
    state.used={calls:2,fresh:10,reread:20,out:3};
    metrics.record(state.metrics,'colony_look',{cmd:'propose-plan'},ok({
      plan:String(prompts.length).repeat(32),summary:'build wall',expiresTick:200}));
    return 'Check the preview.';
  };
  require.cache[require.resolve('../Tools/helper/assistants')]={loaded:true,exports:{codex:{ask},claude:{ask}}};
  require('../Tools/helper/chat');
  await done.promise;
  assert.equal(prompts.length,3);
  assert.deepEqual(reads.slice(0,3).map(q=>q.cmd),['starter-base-plan','stage-plan','freezer-plan']);
  assert.ok(prompts.every(p=>p.includes('sample') && p.length<5000));
  assert.deepEqual(orders.map(q=>q.args.plan),['1','2','3'].map(n=>n.repeat(32)));
  assert.ok(orders.every(q=>q.scope==='A:1:1' && q.args.approved===true));
  assert.equal(replies.filter(x=>x.includes('Game preview')).length,3);
  assert.equal(replies.filter(x=>x.includes('testreceipt')).length,3);
  assert.equal(replies.filter(x=>x.startsWith('Progress (')).length,2);
  assert.ok(reads.slice(3).every(q=>q.lookOnly && q.args.progressOnly));
  assert.match(replies.at(-1),/No orders sent/);
  const usage=JSON.parse(fs.readFileSync(path.join(folder,'chat','usage.json'),'utf8'));
  assert.deepEqual(usage.slice(0,6).map(x=>x.calls),[2,0,2,0,2,0]);
  assert.ok(usage.filter(x=>x.category==='approval').every(x=>x.fresh===0 && x.reread===0 && x.out===0));
  for (const file of ['state','usage'])
    assert.ok(!fs.readFileSync(path.join(folder,'chat',file+'.json'),'utf8').includes('1'.repeat(32)));
});
