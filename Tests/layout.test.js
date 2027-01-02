'use strict';
const test=require('node:test');
const assert=require('node:assert/strict');
const {parse,layout}=require('../Tools/helper/layout');
const {validate}=require('../Tools/server/validate');
const first='Lay me out a 5x6 bedroom and a 5x6 storeroom attached to the right of it sharing walls. Lets build a bed in the bedroom and storage in the storage room';
const second='Place a 5x6 bedroom with a 5x6 storeroom attached to it with a cooler. Place a 5x6 research room across a 1 wide hallway and another 5x6 in the last corner. Build two wind turbines facing eachother overlapping clearance zones';
const recipe={kind:'quad',w:5,h:6,wind:true,x:119,z:111};
const offer={layout:recipe,expected:'signature',count:114,scope:'test',tick:100,expiresTick:30100,name:'ChatGPT',line:2,revision:1};
const approval={scope:'test',firstLine:3,lastLine:3,revision:2,tick:101,messages:['/build-layout'],readOnly:false};
const ok=result=>JSON.stringify({ok:true,result});
const preview={layout:recipe,expected:'signature',count:114,tick:100,cost:{Steel:300},size:'15x15',drawing:'##',windOverlap:42};
test('both room requests use the generator, extra or inconsistent constraints fall back',()=>{
  assert.deepEqual(parse(first),parse('/layout pair 5x6'));
  assert.deepEqual(parse(second),parse('/layout quad 5x6 wind'));
  assert.deepEqual(parse('/layout quad 5x6 wind 119 111'),recipe);
  assert.equal(parse(first+' but no bed'),undefined);
  assert.equal(parse(second.replace('5x6 research','6x6 research')),undefined);
  assert.equal(parse('/layout quad 11x5'),undefined);
  assert.throws(()=>validate({cmd:'layout-plan',args:{kind:'pair',wind:true}},true));
  assert.throws(()=>validate({cmd:'build',args:{layout:recipe,def:'Wall',x:1,z:2}},false),/player/);
});
test('unapproved, expired, read-only, interrupted and cross-map build requests fail closed',async()=>{
  const calls=[];
  const send=q=>calls.push(q);
  for (const changes of [{scope:'elsewhere'},{tick:99},{tick:30101},{revision:0},{readOnly:true},{firstLine:5},
    {lastLine:4},{trouble:['fire']},{messages:['/build-layout','wait']}]) {
    const r=await layout({...approval,...changes},offer,'ChatGPT',send,send,{});
    assert.match(r.answer,/No orders/);
  }
  await layout(approval,offer,'Claude',send,send,{});
  await layout(approval,undefined,'ChatGPT',send,send,{});
  const r=await layout({...approval,messages:[first],readOnly:true},undefined,'ChatGPT',()=>ok(preview),send,{});
  assert.equal(r.ticket,undefined);
  assert.equal(calls.length,0);
});
test('incomplete placements and timeouts are never retried',async()=>{
  for (const response of [ok({ordered:114,verified:113,state:'partial'}),undefined]) {
    let sent=0;
    const r=await layout(approval,offer,'ChatGPT',null,async()=>{sent++;return response;},{failures:0});
    assert.equal(sent,1);
    assert.match(r.answer,/Check \/orders/);
  }
});
test('chat arms only a delivered preview, consumes it once and passes a compact scoped build',async t=>{
  const fs=require('node:fs'), os=require('node:os'), path=require('node:path');
  const folder=fs.mkdtempSync(path.join(os.tmpdir(),'layout-'));
  t.after(()=>fs.rmSync(folder,{recursive:true,force:true}));
  const done=Promise.withResolvers(),messages=[second,'/build-layout','/build-layout',first,'/cancel','/build-layout',second,'/build-layout'];
  const orders=[],reads=[],replies=[];
  let turn=0,line=0,models=0;
  const send=async q=>{
    if(q.cmd==='listen') {
      if(!messages.length) {done.resolve();return new Promise(()=>{});}
      line++;
      return ok({...approval,messages:[messages.shift()],revision:++turn,firstLine:line,lastLine:line,
        tick:99+turn,multiplayer:true,to:'ChatGPT',mapId:3,now:'running'});
    }
    if(q.cmd==='say') {replies.push(q.args.text);return ok({shown:turn!==7,line:++line});}
    if(q.cmd==='layout-plan') {
      reads.push(q);
      return ok({...preview,tick:99+turn,layout:{...q.args,x:119,z:111}});
    }
    if(q.cmd==='build') {orders.push(q);return ok({ordered:114,verified:114,state:'accepted'});}
    return ok({});
  };
  require.cache[require.resolve('../Tools/server/link')]={loaded:true,exports:{folder,send}};
  const ask=async()=>{models++;return 'unexpected';};
  require.cache[require.resolve('../Tools/helper/assistants')]={loaded:true,exports:{codex:{ask},claude:{ask}}};
  require('../Tools/helper/chat');
  await done.promise;
  assert.equal(models,0);
  assert.equal(reads.length,3);
  assert.ok(reads.every(r=>r.scope==='test' && r.lookOnly));
  assert.equal(orders.length,1);
  assert.equal(orders[0].scope,'test');
  assert.deepEqual(orders[0].args.layout,recipe);
  assert.equal(orders[0].args.expected,'signature');
  assert.equal(orders[0].args.items,undefined);
  assert.match(replies[0],/42 clear wind cells/);
  assert.match(replies[1],/Verified 114/);
  assert.match(replies.at(-1),/No orders/);
  assert.ok(!fs.readFileSync(path.join(folder,'chat','state.json'),'utf8').includes('signature'));
});
