'use strict';

// Select reports, never jobs. Restrict inferred arguments to a small typed vocabulary.
function objective(q) {
  const stage = /\bstage\s*#?(\d{1,3})\b/.exec(q);
  if (/\b(?:freezer|cold storage|walk.in fridge)\b/.test(q) &&
      /\b(?:plan|build|convert|set\s*up|install|prepare|design|power|need)\b/.test(q))
    return ['freezer-plan', stage ? {stage:+stage[1]} : {}];
  if (stage) return ['stage-plan',{stage:+stage[1]}];
  if (/\b(?:starter base|just (?:landed|crashed)|first (?:day|shelter)|starting base|base setup|set up (?:my |our |the |a )?base)\b/.test(q))
    return ['starter-base-plan',{}];
  const item = /\b(wood|steel|components?|rice|potatoes|corn)\b/.exec(q);
  if (item && /\b(?:shortfall|short|gather|collect|chop|mine|still need|enough|missing|left to gather)\b/.test(q) &&
      !/\b(?:xp|exp|training|experience)\b/.test(q)) {
    const what = {wood:'WoodLog',steel:'Steel',component:'ComponentIndustrial',components:'ComponentIndustrial',
      rice:'RawRice',potatoes:'RawPotatoes',corn:'RawCorn'}[item[1]];
    const need = /\b(?:extra|additional|another) (\d{1,6})\b/.exec(q);
    return ['resource-plan',need ? {what,need:+need[1]} : {what}];
  }
  if (/\bconstruction\b/.test(q) && /\b(?:training|train|level up|level \d+|improve)\b/.test(q)) {
    const level = /\b(?:level |to )(\d{1,2})\b/.exec(q);
    const args = {skill:'Construction'};
    if (level && +level[1]<=20) args.level=+level[1];
    if (/\bwood\b/.test(q)) args.material='WoodLog';
    const who = /\btrain ([a-z'-]+) (?:in |to |for )/.exec(q);
    if (who && !['construction','someone','them','him','her','me'].includes(who[1])) args.id=who[1];
    return ['training-plan',args];
  }
}

const plannerNames = new Set(['stage-plan','starter-base-plan','freezer-plan','resource-plan','training-plan']);
function track(cmd, args, r) {
  if (!plannerNames.has(cmd) || !r || r.candidates) return;
  const pinned = {...args};
  if (cmd==='training-plan') {
    if (!r.id || !Number.isInteger(r.goal)) return;
    Object.assign(pinned,{id:r.id,level:r.goal});
  }
  if (cmd==='stage-plan' && r.name) pinned.name=r.name;
  if (cmd==='freezer-plan' && r.stage != null) pinned.stage=r.stage;
  return {cmd,args:pinned};
}

// Compare milestones, not ticks, fluctuating watts, every item or every XP point.
function progress(cmd,r) {
  const lines=[], flags=[];
  const add=(key,label,value)=>{flags.push([key,value]); lines.push(label);};
  if (r.candidates) return {line:'Choose a stage by name.', key:'ambiguous'};
  if (cmd==='stage-plan' && r.total>0) add('stage',r.name+' '+r.complete+'/'+r.total+' built, '+r.queued+' queued',
    r.complete===r.total?'built':r.queued>0?'working':'no queue');
  if (Number.isInteger(r.roofGaps)) add('roof',r.roofGaps+' roof gaps',r.roofGaps===0);
  if (cmd==='starter-base-plan') {
    if (Number.isFinite(r.foodDays)) add('food',r.foodDays+' food days',r.foodDays<1?'critical':r.foodDays<3?'low':'ok');
    if (Number.isInteger(r.beds)) add('beds',r.beds+' beds for '+r.colonists,r.beds>=r.colonists);
  }
  const goal=r.goal??r.skillNeeded;
  if (Number.isInteger(goal) && Number.isInteger(r.level))
    add('skill',(r.person||'Builder')+' '+(r.skill||'Construction')+' '+r.level+'/'+goal,r.level>=goal?'met':r.level);
  if (Number.isInteger(r.grids)) add('grid',r.grids+' power grids',r.grids>0);
  if (Number.isFinite(r.tempC)) add('cold',r.tempC+' C',r.tempC<=0);
  const budgets = cmd==='resource-plan' ? [[r.item,r]] : Object.entries(r.resources||{});
  for (const [id,b] of budgets) {
    if (!id || !Number.isFinite(b.shortfall) || !Number.isFinite(b.projectedGap)) continue;
    const status=b.shortfall===0?'covered in storage':b.projectedGap===0?'depends on loose stock or pending work':'projected shortage';
    add(id,id+' short '+b.shortfall+' in storage, '+b.projectedGap+' projected gap',status);
  }
  if (!lines.length) return;
  return {key:JSON.stringify(flags),line:lines.join(' · ')};
}

async function refresh(goal,send,scope) {
  const request=goal.request;
  if (!scope || !request || !plannerNames.has(request.cmd)) throw Error('Invalid objective');
  const args={...request.args};
  if (['starter-base-plan','training-plan','freezer-plan'].includes(request.cmd)) args.progressOnly=true;
  const reply=JSON.parse(await send({cmd:request.cmd,args,scope,lookOnly:true,noNews:true},3000));
  if (!reply.ok || !reply.result) throw Error('Report unavailable');
  const report=progress(request.cmd,reply.result);
  if (!report) throw Error('Incomplete report');
  const changed=report.key!==goal.key;
  return {...report,changed,tick:reply.tick??reply.result.tick};
}

module.exports = {objective,track,progress,refresh};
