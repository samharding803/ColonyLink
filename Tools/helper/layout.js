'use strict';

const usage='Use /layout pair 5x6 or /layout quad 5x6 wind. Optional final x z numbers pin the southwest corner. Interior sizes 4–9 each.';
function parse(text) {
  const q=text.toLowerCase().trim().replace(/[×]/g,'x').replace(/(\d) *x *(\d)/g,'$1x$2')
    .replace(/\s+/g,' ').replace(/[.!?]$/,'');
  const cmd=/^\/layout (pair|quad)(?: ([4-9])x([4-9]))?( wind)?(?: (\d{1,4})[ ,](\d{1,4}))?$/.exec(q);
  if (cmd) {
    if (cmd[1]==='pair' && cmd[4]) return;
    return {kind:cmd[1],w:+cmd[2]||5,h:+cmd[3]||6,wind:!!cmd[4],...(cmd[5]?{x:+cmd[5],z:+cmd[6]}:{})};
  }
  // Only route complete supported descriptions. Extra constraints belong with the assistant.
  const rooms=/^(?:lay me out|place|plan|build|design) a ([4-9])x([4-9]) bedroom (?:and |with )?a \1x\2 (?:storeroom|storage room) (.*)$/.exec(q);
  if (!rooms) return;
  const w=+rooms[1], h=+rooms[2];
  if (/^attached to the right of it sharing walls(?:\. let'?s build a bed in the bedroom and storage in the storage room)?$/.test(rooms[3]))
    return {kind:'pair',w,h,wind:false};
  const quad=/^attached to it with a cooler\. place a (\d)x(\d) research room across a (?:1|one)[ -]wide hallway and another \1x\2 in the last corner(\. build (?:two|2) wind turbines facing each ?other (?:with )?overlapping clearance zones)?$/.exec(rooms[3]);
  if (quad && +quad[1]===w && +quad[2]===h) return {kind:'quad',w,h,wind:!!quad[3]};
}

const counts=o=>Object.entries(o||{}).map(([k,v])=>k+' '+v).join(', ');
function describe(r) {
  const a=r.layout;
  return ['Layout preview only. North is up. Southwest '+a.x+','+a.z+'. '+r.size+' shell. '+a.w+'x'+a.h+' interiors.',
    a.kind==='quad'?'North: research and bedroom. South: spare and store. One-cell hall. Cooler vents east.':
      'Bedroom left, store right. Shared wall and separate south entrances.',
    r.drawing,'# wall, + door, B bed, S shelf'+(a.kind==='quad'?', R bench, C cooler':'')+(a.wind?', T turbine, | conduit':''),
    r.count+' placements. '+counts(r.cost)+'.',r.shortages && 'Storage shortages: '+counts(r.shortages),r.builders,
    a.wind?'Facing turbines share '+r.windOverlap+' clear wind cells. Wind output varies. Recheck connections after construction.':
      a.kind==='quad'?'Cooler needs a separate power supply.':'',
    'No flooring or roof orders.'+(a.kind==='quad'?' Check roof and cooler setting after building.':'')].filter(Boolean).join('\n');
}

async function layout(asked,offer,name,read,send,stats) {
  const text=asked.messages.join('\n').trim();
  const single=asked.messages.length===1 && Number.isInteger(asked.firstLine) && asked.firstLine===asked.lastLine;
  if (asked.messages.some(m=>/^\/build-layout\b/i.test(m.trim()))) {
    stats.category='layout';
    if (!single || text.toLowerCase()!=='/build-layout' || !offer?.layout || !asked.scope ||
        offer.scope!==asked.scope || offer.name!==name || asked.firstLine!==offer.line+1 ||
        !(asked.revision>offer.revision && asked.tick>=offer.tick && asked.tick<=offer.expiresTick) ||
        asked.readOnly!==false || asked.trouble?.length)
      return {answer:'No current layout approval. No orders sent. Request a fresh /layout preview.'};
    try {
      const response=JSON.parse(await send({scope:asked.scope,noNews:true,cmd:'build',args:{
        layout:offer.layout,expected:offer.expected,issued:offer.tick,requestId:'layout-'+offer.revision+'-'+offer.line}}));
      const r=response.result;
      if (response.receipt) stats.receipts=[{id:response.receipt.id,state:response.receipt.state}];
      if (!response.ok || r?.state!=='accepted' || r.ordered!==offer.count || r.verified!==offer.count)
        throw Error(response.error || 'Verified '+(r?.verified??'unknown')+' of '+offer.count+' placements.');
      stats.orders=1;
      return {answer:'Verified '+r.verified+' layout placements. Construction pending.'+
        (response.receipt?.id?' Receipt '+response.receipt.id:'')};
    } catch(e) {
      stats.failures++;
      return {answer:'Could not confirm the entire layout. '+e.message+' Check /orders and the map before retrying.'};
    }
  }
  const args=parse(text);
  if (!args) return /^\/layout\b/i.test(text)?{answer:usage}:undefined;
  stats.category='layout';
  if (!asked.scope || !single) return {answer:'Send the layout request alone on a loaded map.'};
  try {
    const reply=JSON.parse(await read({cmd:'layout-plan',args,scope:asked.scope,lookOnly:true,noNews:true}));
    const r=reply.result;
    if (!reply.ok || !r?.layout || !r.expected || !Number.isInteger(r.tick) ||
        !Number.isInteger(r.count) || r.count<1 || r.count>300 || !r.drawing || !r.cost)
      throw Error(reply.error || 'Incomplete preview');
    const answer=describe(r);
    if (asked.readOnly!==false || asked.trouble?.length || answer.length>3300)
      return {answer:answer.slice(0,3300)+'\nPreview only. No approval available.'};
    return {answer:answer+'\nSend /build-layout next to order this layout, or /cancel.',
      ticket:{layout:r.layout,expected:r.expected,count:r.count,tick:r.tick,expiresTick:r.tick+30000}};
  } catch(e) {
    return {answer:'Nothing ordered. '+e.message+' '+usage};
  }
}
module.exports={parse,layout};
