'use strict';

// Only simultaneous, known, immediate map reads share a request. Flush ahead of
// any order, long wait, interactive read or explicit batch. Never replay a write.
const pure = new Set(('pawns pawn things orders stages resource-plan resource-report food power diagnose-power ' +
  'stage-plan freezer-plan training-plan starter-base-plan construction-plan care train-skill mechanics ' +
  'stock rooms zones temperature-report emergency-report diagnose-pawn diagnose-production').split(' '));
function batcher(send) {
  let pending = [];
  async function flush() {
    if (!pending.length) return;
    const group = pending;
    pending = [];
    try {
      if (group.length === 1) return group[0].resolve(await send(group[0].request));
      const raw = await send({lookOnly:true, stopOnError:false, cmds:group.map(({request:{cmd,args}})=>({cmd,args}))});
      const batch = JSON.parse(raw);
      if (batch.results?.length !== group.length || group.some((g,i)=>batch.results[i].cmd !== g.request.cmd))
        throw Error(batch.error || 'Incomplete game batch. Check the map and read again.');
      group.forEach(({resolve},i)=>resolve(JSON.stringify({ ...batch.results[i], news:i===0 ? batch.news : undefined })));
    } catch (error) {
      for (const item of group) item.reject(error);
    }
  }
  return function dispatch(request) {
    if (!request.lookOnly || !pure.has(request.cmd)) {
      flush();
      return send(request);
    }
    return new Promise((resolve,reject)=>{
      pending.push({request,resolve,reject});
      if (pending.length===1) setImmediate(flush);
      if (pending.length===16) flush();
    });
  };
}
module.exports = { batcher };
