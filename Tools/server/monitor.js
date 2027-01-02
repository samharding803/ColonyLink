'use strict';
// Only fixed labels and counts leave this reader. Game text, player names and paths stay local.
const fs = require('node:fs');
const path = require('node:path');
const { folder, send } = require('./link');
const patterns = [
  [/k_EP2PSessionErrorTimeout/, 'Steam connection timeout'],
  [/Desynced after last valid tick/i, 'Desync'],
  [/Simulation paused because some players are too far behind/i, 'Lag pause'],
  [/Inconsistent player .* map\./, 'Map transition mismatch'],
  [/Exception running QuestNode_Root_Hospitality/, 'Refugee generation'],
  [/Exception running QuestNode_/, 'Quest generation'],
  [/Grammar unresolvable.*quest|variable "gameCondition/, 'Quest text or variables'],
  [/GetFloatMenuOptions.*Caravan/, 'Caravan menu'],
  [/Removing haul destination/, 'Hauling registry'],
  [/Deep-saving destroyed thing/, 'Destroyed object during serialization'],
  [/Could not resolve reference.*Battle_/, 'Missing battle reference'],
  [/CutPlant target=null/, 'Missing plant target'],
  [/Independent Colonies.*Failed to load/, 'Independent Colonies patch failure'],
  [/Colony Link.*Orders cannot be shared/, 'Order synchronization unavailable'],
  [/Configs match: False/, 'Settings mismatch'],
  [/Files match: False|RW version match: False/, 'Mod or game mismatch'],
  [/HarmonyException|Failed to patch/, 'Patch error'],
  [/\bFATAL\b/, 'Fatal error'],
  [/\bERROR\b|MpServerLog Error:/, 'Other error'],
  [/\bWARN\b/, 'Other warning']
];
function makeReader() {
  let pos=0, partial='', identity='', groups=new Map(), baseline=false, notices=new Set(), lastNotice=0, limited=false;
  function poll(file, now=Date.now()) {
    const stat=fs.statSync(file);
    const id=[file,stat.ino,stat.birthtimeMs].join('|');
    if(id!==identity || stat.size<pos){
      identity=id; pos=0; partial=''; groups.clear(); notices.clear(); baseline=false; limited=false; lastNotice=0;
    }
    const limit=4*1024*1024;
    if(stat.size-pos>limit){pos=stat.size-limit; partial=''; limited=true;}
    if(stat.size>pos){
      const fd=fs.openSync(file,'r');
      try {
        const buf=Buffer.alloc(stat.size-pos);
        const n=fs.readSync(fd,buf,0,buf.length,pos);
        pos+=n;
        const lines=(partial+buf.toString('utf8')).split(/\r?\n/);
        partial=lines.pop().slice(0,4096);
        for(const line of lines){
          const stamp=/^(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3})\s+(INFO|WARN|ERROR|FATAL)\b/.exec(line);
          if(!stamp)continue;
          const label=patterns.find(([re])=>re.test(line.slice(0,1400)))?.[1];
          if(!label)continue;
          const time=Date.parse(stamp[1].replace(' ','T'));
          const row=groups.get(label)||{count:0,at:0};
          // The server logs a pause on every update. Group bursts, not frames.
          const newEvent=label!=='Lag pause'||time-row.at>3000;
          if(newEvent)row.count++;
          row.at=time; row.last=stamp[1].slice(11,19); groups.set(label,row);
          if(baseline && newEvent && (stamp[2]==='ERROR'||stamp[2]==='FATAL'||
             ['Desync','Lag pause','Map transition mismatch','Steam connection timeout','Order synchronization unavailable'].includes(label)))notices.add(label);
        }
      } finally {fs.closeSync(fd);}
    }
    baseline=true;
    const rows=[...groups].sort((a,b)=>b[1].at-a[1].at);
    const summary=(limited?'Partial log. ':'')+(rows.length?rows.map(([label,row])=>row.last+' '+label+' ×'+row.count).join('\n'):'No matching warnings or errors in the game log.');
    return {summary, notice:now-lastNotice>=120000 && notices.size?[...notices].join(', '):''};
  }
  return {poll, ack(now=Date.now()){lastNotice=now;notices.clear();}};
}
const reader=makeReader();
function scan(){
  const file=JSON.parse(fs.readFileSync(path.join(folder,'log.json'),'utf8')).log;
  if(typeof file!=='string'||!/^player\.log$/i.test(path.basename(file)))throw Error('Game log unavailable');
  return reader.poll(file);
}
async function doctor(read){
  const get=async(cmd,args={})=>{
    const r=JSON.parse(await read({cmd,args,lookOnly:true,noNews:true},5000));
    if(!r.ok||!r.result)throw Error(cmd);
    return r.result;
  };
  try{
    const status=await get('status'), h=await get('help');
    const names=k=>String(h[k]||'').trim().split(/\s+/).filter(Boolean);
    const reads=names('read'), actions=names('act'), all=[...reads,...actions];
    if(!reads.length||!actions.length)throw Error('empty command list');
    const missing=[];
    for(let i=0;i<all.length;i+=24){
      const batch=all.slice(i,i+24), result=await get('help',{names:batch});
      for(const name of batch)if(!result[name])missing.push(name);
    }
    const mods=await get('mods',{details:true});
    return ['Colony Link '+status.mod+' connected.',reads.length+' reads, '+actions.length+' actions listed.',
      missing.length?'Missing help: '+missing.join(', '):'All listed commands have help. No orders executed.',
      mods.access,...(mods.problems||[])].filter(Boolean).join('\n');
  }catch(e){return 'Command check incomplete. Check the game connection and /bugs. No orders executed.';}
}
async function report(command,read=send){
  if(command==='/doctor')return doctor(read);
  let summary;
  try { summary=scan().summary; } catch { summary='Game log unavailable.'; }
  if(command==='/bugs')return summary;
  try {
    const r=JSON.parse(await read({cmd:'mods',args:{details:true},lookOnly:true,noNews:true},3500));
    if(!r.ok)throw Error();
    const x=r.result;
    const lines=['Mods in load order',...(x.versions||x.running),...(x.problems||[])];
    if(x.access) lines.push(x.access);
    if(command==='/mods')return lines.join('\n');
    return lines.join('\n')+'\n'+summary;
  } catch {return 'Live mod list unavailable.\n'+summary;}
}
module.exports={makeReader,scan,report,ack:reader.ack};
