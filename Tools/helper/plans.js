'use strict';

function notice(p) {
  if (!/^[a-f0-9]{32}$/.test(p?.plan) || !Number.isInteger(p.expiresTick) ||
      typeof p.summary!=='string' || !p.summary.trim() || p.summary.length>1600) return;
  return 'Game preview only\n'+p.summary+
    '\nReply Yes or Approved next to order exactly these steps, or /cancel. Expires at tick '+p.expiresTick+'.';
}

async function decide(offer,name,asked,send,stats) {
  const input=asked.messages.join('\n').trim();
  if (/^\/cancel$/i.test(input) || (offer && /^(no|cancel|stop)[.!]?$/i.test(input)))
    return {answer:offer?'Preview cancelled.':'No preview pending.'};
  const yes=/^(yes|approved?|confirm|do it|go ahead|\/approve)[.!]?$/i;
  if (!yes.test(input) && !asked.messages.some(m=>yes.test(m.trim())) &&
      !(offer && /^(yes|approved?|confirm|do it|go ahead|\/approve)\b/i.test(input))) return;
  stats.category='approval';
  if (!yes.test(input) || !notice(offer) || !Number.isInteger(asked.tick) || !Number.isInteger(asked.revision) || !asked.scope || offer.scope!==asked.scope ||
      offer.name!==name || asked.readOnly || asked.trouble?.length || asked.messages.length!==1 ||
      asked.firstLine!==offer.line+1 || asked.lastLine!==asked.firstLine ||
      !(asked.tick>=offer.tick && asked.tick<=offer.expiresTick && asked.revision>offer.revision))
    return {answer:'No single current preview to approve here. No orders sent. Ask for a fresh preview or describe the next step.'};
  try {
    const reply=JSON.parse(await send({cmd:'execute-plan',scope:asked.scope,noNews:true,
      args:{plan:offer.plan,approved:true}}));
    if (reply.receipt) stats.receipts=[{id:reply.receipt.id,state:reply.receipt.state}];
    const r=reply.result;
    if (!reply.ok || r?.plan!==offer.plan || !['partial','accepted'].includes(r.state) || !r.steps?.length)
      throw Error(reply.error || 'Missing verification');
    if (r.state==='partial') stats.failures++;
    stats.orders=r.steps.filter(s=>s.state==='accepted').length;
    const budget=r.targets?.[0];
    const goal=offer.goal || (budget && {cmd:'resource-plan',args:{what:budget.what,need:budget.need}});
    return {answer:[r.summary,...r.steps.map(s=>s.state+' · '+s.summary),
      reply.receipt?.id && 'Receipt '+reply.receipt.id].filter(Boolean).join('\n'),watch:stats.orders?goal:undefined};
  } catch(e) {
    stats.failures++;
    return {answer:'Could not verify orders. '+e.message+' Check /orders before retrying. No automatic retry.'};
  }
}
module.exports={notice,decide};
