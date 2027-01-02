'use strict';

// Only explicit nearby requests. Never infer an order from a mention or a previous turn.
const pattern=/^(?:(?:can you|please|also) )?mark (some |the )?(berries|healroot) (?:near|around) (?:my |our |the )?base for harvest(?:ing)?(?: please)?[?.!]?$/i;
async function harvest(asked,send,stats) {
  if (!asked.scope || asked.messages.length!==1 || !Number.isInteger(asked.firstLine) ||
      asked.firstLine!==asked.lastLine || !Number.isInteger(asked.revision) || !(asked.tick>=0)) return;
  const match=pattern.exec(asked.messages[0].trim().replace(/\s+/g,' '));
  if (!match) return;
  if (asked.readOnly!==false || asked.trouble?.length)
    return {answer:'No harvest order sent. Check permissions and pending alerts first.'};
  const find=match[2].toLowerCase();
  const args={find,nearBase:true,count:match[1]?.toLowerCase()==='some '?10:100,radius:50,
    requestId:'harvest-'+asked.revision+'-'+asked.firstLine};
  try {
    const reply=JSON.parse(await send({cmd:'harvest-nearest',scope:asked.scope,noNews:true,args}));
    if (reply.error?.includes('colony or map changed')) stats.stale=true;
    const r=reply.result;
    if (reply.receipt) stats.receipts=[{id:reply.receipt.id,state:reply.receipt.state}];
    if (!reply.ok || !r?.checked || !(r.ordered>0) || r.preview)
      throw Error(reply.error || 'Missing harvest verification');
    stats.orders=1;
    const estimate=Object.entries(r.expect || {}).map(([k,v])=>v+' '+k).join(', ');
    return {answer:'Verified '+r.ordered+' new '+find+' harvest marks within 50 tiles of beds at '+r.near+'.'+
      (r.alreadyOrdered?' Already marked in search: '+r.alreadyOrdered+'.':'')+
      (estimate?' Estimated yield: '+estimate+'.':'')+(r.workers?' Plant cutting: '+r.workers+'.':'')};
  } catch(e) {
    stats.failures++;
    return {answer:'Harvest could not be confirmed. '+e.message+' Check /orders before retrying.'};
  }
}
module.exports={harvest};
