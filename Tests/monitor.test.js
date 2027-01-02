'use strict';
const test=require('node:test'), assert=require('node:assert/strict');
const fs=require('node:fs'), os=require('node:os'), path=require('node:path');
const {makeReader}=require('../Tools/server/monitor');
test('log reader groups lag, drops private text and respects notification cooldown',t=>{
 const dir=fs.mkdtempSync(path.join(os.tmpdir(),'cl-health-'));
 const file=path.join(dir,'Player.log');
 t.after(()=>{fs.unlinkSync(file);fs.rmdirSync(dir);});
 const line=(s,text)=>'2027-01-01 19:30:'+s+'.000 INFO [UnityDebug] MpServerLog: '+text+'\n';
 const lag='Simulation paused because some players are too far behind: PRIVATE';
 fs.writeFileSync(file,line('01',lag)+line('02',lag));
 const r=makeReader();
 const a=r.poll(file);assert.equal(a.notice,'');assert.match(a.summary,/Lag pause ×1/);
 assert.doesNotMatch(a.summary,/PRIVATE/);
 fs.appendFileSync(file,line('08',lag)+'2027-01-01 19:30:09.030 ERROR [Verse] Exception running QuestNode_Root_Hospitality_Refugee\n');
 const b=r.poll(file,200000);assert.match(b.notice,/Refugee/);assert.match(b.summary,/Lag pause ×2/);
 r.ack(200000);
 fs.appendFileSync(file,line('10','k_EP2PSessionErrorTimeout'));
 assert.equal(r.poll(file,205000).notice,'');
 assert.match(r.poll(file,330000).notice,/Steam connection timeout/);
 fs.writeFileSync(file,'new game\n');
 assert.match(r.poll(file).summary,/No matching/);
});
test('partial lines counted once',t=>{
 const dir=fs.mkdtempSync(path.join(os.tmpdir(),'cl-health-'));
 const file=path.join(dir,'Player.log');
 t.after(()=>{fs.unlinkSync(file);fs.rmdirSync(dir);});
 const r=makeReader(); fs.writeFileSync(file,'2027-01-01 19:30:09.030 ERROR [Verse] GetFloat');
 assert.match(r.poll(file).summary,/No matching/);
 fs.appendFileSync(file,'MenuOptions(Caravan)\n');
 assert.match(r.poll(file).summary,/Caravan menu ×1/);
 assert.match(r.poll(file).summary,/Caravan menu ×1/);
});
test('doctor checks the directory without executing actions',async()=>{
 const {report}=require('../Tools/server/monitor');
 const result=await report('/doctor',async r=>{
   assert.equal(r.lookOnly,true);
   assert.ok(['status','mods','help'].includes(r.cmd));
   const result=r.cmd==='status'?{mod:'1.10.3'}:r.cmd==='mods'?{}:r.args.names?{draft:'order',status:'check'}:{read:'status',act:'draft'};
   return JSON.stringify({ok:true,result});
 });
 assert.match(result,/1 reads, 1 actions listed/);
 assert.match(result,/All listed commands/);
});
