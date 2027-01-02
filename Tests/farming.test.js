'use strict';
const test=require('node:test');
const assert=require('node:assert/strict');
const {harvest}=require('../Tools/helper/harvest');
const {quick}=require('../Tools/helper/quick');
const {validate}=require('../Tools/server/validate');
const {hints}=require('../Tools/helper/intent');

const first='Can you mark some berries around my base for harvesting?';
const next='Also mark the healroot near my base for harvest please';
const asked={scope:'A',tick:10,revision:20,firstLine:2,lastLine:2,now:'running',readOnly:false,messages:[first]};
test('explicit berry and healroot orders each use one scoped, verified game request',async()=>{
  for (const [message,find,count] of [[first,'berries',10],[next,'healroot',100]]) {
    const calls=[];
    const result=await harvest({...asked,messages:[message]},async q=>{
      calls.push(q);
      return JSON.stringify({ok:true,result:{checked:'verified',ordered:3,near:'12,34',expect:{fruit:36}}});
    },{});
    assert.match(result.answer,/Verified 3/);
    assert.equal(calls.length,1);
    assert.equal(calls[0].scope,'A');
    assert.deepEqual(calls[0].args,{nearBase:true,find,count,radius:50,requestId:'harvest-20-2'});
  }
});
test('no automatic orders for conditional, ambiguous, unscoped, interrupted or read-only requests',async()=>{
  let sent=0;
  for (const patch of [{readOnly:true},{scope:''},{trouble:['Fire']},{lastLine:3},{messages:[first,next]},
    {messages:['Do not '+first]},{messages:[first+' Only if safe']},{messages:['How do I mark berries near base for harvest?']}])
    await harvest({...asked,...patch},()=>sent++,{});
  assert.equal(sent,0);
});
test('timeout and missing verification do not repeat an order',async()=>{
  for (const reply of [undefined,'{"ok":true,"result":{"ordered":1}}']) {
    let sent=0;
    const r=await harvest(asked,async()=>{sent++;if (!reply) throw Error('timeout');return reply;},{failures:0});
    assert.match(r.answer,/\/orders/);
    assert.equal(sent,1);
  }
});
test('crop questions prefetch a single scoped read and keep exact zone geometry',async()=>{
  for (const message of ['Lets start growing potatoes on the fertile area near us. Set it to not sow and not clear though',
    'The fertile land by base lets plant potatoes on. Enough to feed our person until they regrow again at a minimum']) {
    const calls=[];
    const result=await quick({...asked,messages:[message]},async q=>{
      calls.push(q);
      return JSON.stringify({ok:true,result:{minimumCells:2,zoneArgs:{rects:[[1,2,2,2]]}}});
    });
    assert.equal(calls.length,1);
    assert.equal(calls[0].cmd,'crop-plan');
    assert.ok(calls[0].lookOnly);
    assert.equal(calls[0].args.plant,'Plant_Potato');
    assert.deepEqual(result.data['crop-plan'].zoneArgs.rects,[[1,2,2,2]]);
    assert.doesNotMatch(hints(message,{},[],{building:'design guide',farming:'farm'},result.context).text,/design guide/);
  }
});
test('definition lookup and explicit false flags survive validation',()=>{
  assert.deepEqual(validate({cmd:'def',args:{thing:'Plant_Potato'}},true).args,{def:'Plant_Potato'});
  const args={type:'grow',sow:false,cut:false,plant:'Plant_Potato',rects:[[1,2,3,4]]};
  assert.deepEqual(validate({cmd:'zone-create',args},false).args,args);
  assert.throws(()=>validate({cmd:'zone-create',args:{...args,preview:true}},false),/crop-plan/);
  assert.throws(()=>validate({cmd:'zone-create',args:{...args,cut:'false'}},false),/boolean/);
});
test('full chat loop handles both harvest orders and a stale crop read without starting the model',async t=>{
  const fs=require('node:fs'), os=require('node:os'), path=require('node:path');
  const folder=fs.mkdtempSync(path.join(os.tmpdir(),'harvest-'));
  t.after(()=>fs.rmSync(folder,{recursive:true,force:true}));
  const done=Promise.withResolvers(), messages=[first,next,'Plant potatoes on the fertile land near base'];
  let turn=0,models=0;
  const orders=[], replies=[];
  const ok=result=>JSON.stringify({ok:true,result});
  const send=async q=>{
    if (q.cmd==='listen') {
      if (!messages.length) {done.resolve();return new Promise(()=>{});}
      return ok({...asked,messages:[messages.shift()],revision:++turn,nearBaseHarvest:true,multiplayer:true,to:'ChatGPT'});
    }
    if (q.cmd==='say') replies.push(q);
    if (q.cmd==='harvest-nearest') {
      orders.push(q);
      return ok({ordered:3,near:'12,34',checked:'verified'});
    }
    if (q.cmd==='crop-plan') return JSON.stringify({ok:false,error:'the colony or map changed; get fresh context before continuing'});
    return ok({});
  };
  require.cache[require.resolve('../Tools/server/link')]={loaded:true,exports:{folder,send}};
  const ask=async()=>{models++;return 'unexpected';};
  require.cache[require.resolve('../Tools/helper/assistants')]={loaded:true,exports:{codex:{ask},claude:{ask}}};
  require('../Tools/helper/chat');
  await done.promise;
  assert.equal(models,0);
  assert.deepEqual(orders.map(x=>x.args.find),['berries','healroot']);
  assert.match(replies.at(-1).args.text,/Map changed/);
  assert.equal(replies.at(-1).scope,undefined);
  const usage=JSON.parse(fs.readFileSync(path.join(folder,'chat','usage.json'),'utf8'));
  assert.deepEqual(usage.map(x=>x.calls),[0,0,0]);
});
