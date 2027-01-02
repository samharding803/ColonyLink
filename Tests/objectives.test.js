'use strict';
const test=require('node:test');
const assert=require('node:assert/strict');
const {decide,notice}=require('../Tools/helper/plans');
const {objective,progress,track,refresh}=require('../Tools/helper/objectives');
const {batcher}=require('../Tools/server/batch');
process.env.COLONYLINK_COMMANDS='pawns zones resource-report resource-plan propose-plan|execute-plan harvest-nearest';
const {validate}=require('../Tools/server/validate');
const offer={plan:'a'.repeat(32),summary:'Harvest',expiresTick:200,tick:100,revision:1,scope:'A',line:3,name:'Claude'};
const question={messages:['Approved'],tick:105,scope:'A',firstLine:4,lastLine:4,revision:2};
test('an ambiguous, stale, interrupted or read-only proposal cannot execute',async()=>{
  let calls=0;
  for (const patch of [{tick:201},{tick:99},{revision:1},{readOnly:true},{firstLine:5},{lastLine:6},
    {scope:'B'},{trouble:['fire']},{messages:['Yes','wait']},{messages:['Yes but change it']}]) {
    const r=await decide(offer,'Claude',{...question,...patch},()=>calls++,{});
    assert.match(r.answer,/No orders sent/);
  }
  await decide(offer,'ChatGPT',question,()=>calls++,{});
  await decide(undefined,'Claude',question,()=>calls++,{});
  assert.equal(calls,0);
  assert.equal(notice({...offer,summary:'x'.repeat(1601)}),undefined);
});
test('no repeat on timeout, partial work is reported',async()=>{
  let calls=0;
  const r=await decide(offer,'Claude',question,()=>{calls++;throw Error('timeout');},{failures:0});
  assert.equal(calls,1);
  assert.match(r.answer,/check \/orders/i);
  const partial=await decide(offer,'Claude',question,()=>JSON.stringify({ok:true,result:{
    plan:offer.plan,state:'partial',steps:[{state:'unverified',summary:'stopped'}]}}),{failures:0});
  assert.match(partial.answer,/unverified/);
  assert.equal(partial.watch,undefined);
});
test('registered types, safe aliases and approval boundaries',()=>{
  assert.deepEqual(validate({cmd:'colonists'},true),{cmd:'pawns',args:{who:'colonists'},lookOnly:true});
  assert.equal(validate({cmd:'people'},true).cmd,'pawns');
  assert.throws(()=>validate({cmd:'grow'},true),/zones/);
  assert.throws(()=>validate({cmd:'resource-report'},true),/what/);
  assert.throws(()=>validate({cmd:'harvest-nearest',args:{preview:true}},true),/colony_order/);
  assert.throws(()=>validate({cmds:[{cmd:'execute-plan'}]},false),/player/);
  assert.throws(()=>validate({cmd:'propose-plan',args:{steps:[{cmd:'draft',args:{}}]}},true),/Invalid/);
});
test('concurrent independent reads share one request and keep individual errors',async()=>{
  const sent=[];
  const dispatch=batcher(async body=>{
    sent.push(body);
    return JSON.stringify({results:body.cmds.map(({cmd},i)=>({cmd,ok:!i}))});
  });
  const rows=await Promise.all(['pawns','zones'].map(cmd=>dispatch({cmd,args:{},lookOnly:true})));
  assert.equal(sent.length,1);
  assert.deepEqual(rows.map(r=>JSON.parse(r).ok),[true,false]);
  assert.equal(sent[0].stopOnError,false);
});
test('tracking pins identities and compares milestones, never raw ticks',async()=>{
  assert.deepEqual(objective('collect another 25 steel'),['resource-plan',{what:'Steel',need:25}]);
  assert.equal(objective('train lee in construction to level 4')[0],'training-plan');
  assert.equal(track('stage-plan',{stage:2},{candidates:['a','b']}),undefined);
  const request=track('training-plan',{},{id:'p1',goal:4});
  const key=progress(request.cmd,{level:3,goal:4}).key;
  const read=level=>async body=>{
    assert.deepEqual(body.args,{id:'p1',level:4,progressOnly:true});
    return JSON.stringify({ok:true,result:{level,goal:4,tick:123}});
  };
  assert.equal((await refresh({request,key},read(3),'A')).changed,false);
  assert.equal((await refresh({request,key},read(4),'A')).changed,true);
});
