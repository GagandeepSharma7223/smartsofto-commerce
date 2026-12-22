// Preserve the audited catalogue. Only explicit bindings can promote a case.
const {catalogue,coverage,pilot,pages}=require('./pilot-config.cjs')
const checks=require('./checks.json')
const bindings=new Map()
for(const [method,check] of Object.entries(checks)){
  for(const id of [...check.full,...check.partial]){
    if(bindings.has(id)||pilot.includes(id))throw Error('Overlapping assertion '+id)
    bindings.set(id,{method,partial:check.partial.includes(id),postgres:check.pg})
  }
}
const blockers={
  2:'Session expiration must be injected between profile load and save.',
  3:'The browser address double lacks deletion, per-owner persistence or live PIN revalidation.',
  4:'A real software keyboard is needed to verify occlusion.',
  5:'No approved matching package specification or label in the fictional catalogue.',
  7:'Requires persisted PIN and independently delayed serviceability responses.',
  8:'Requires a supported pricing mode, eligible-product restriction or controllable reservation clock.',
  9:'Needs a controlled review transition and assertion that no provider launch can escape the browser.',
  10:'The fake gateway needs an independent response sequence for this interruption or retry.',
  11:'Requires an owned order in the indicated state and the corresponding rendered history or PDF.',
  12:'Needs an isolated Admin session with the indicated grant and a before/after permission check.',
  13:'Needs a disposable Admin editor with persisted SKU readback and storefront comparison.',
  14:'The current inventory fixture tracks SKU balances and movement notes, not an independently traceable lot lifecycle.',
  15:'Needs the specific packing dataset or a rendered Admin action with readback of the handover audit.',
  16:'Needs a second delivery or draft interaction with retained attempt history and customer readback.',
  17:'Requires the indicated cancellation state, competing writer or persistence fault and an independent readback.',
  18:'Needs a dedicated concurrent refund, restart, review or accounting allocation fixture.',
  19:'Needs line-specific complaint and disposition data plus an independent issue or stock readback.',
  20:'Needs a private support thread or lead transition with separate party readback.',
  21:'Needs controlled clock, delivery fault or approved message content with delivery disabled.',
  23:'Requires the specified device, accessibility interaction or narrow protected Admin page.',
  24:'Requires a scoped fault or recovery simulation with isolated before/after evidence.'
}
// These browser scenarios exercise a client boundary only.
const limited={
  'QA-09-015':'The basket retains the requested larger SKU. Verify switching directly from the product selector.',
  'QA-12-005':'The browser recovers from a simulated denial. Check actual wrong-password rejection by the staff identity service.'
}
const audit=new Map(coverage.cases.map(row=>[row.id,row]))
const rows=Object.fromEntries(catalogue.cases.map(c=>{
  const a=audit.get(c.id),binding=bindings.get(c.id)
  const eligible=/Eligible|Partially|Already/.test(a.disposition)
  const complete=eligible&&!limited[c.id]&&(binding?!binding.partial:pilot.includes(c.id))
  const partial=!complete&&(!!binding||pilot.includes(c.id))
  const reviewer=a.disposition==='Business sign-off'?(c.g===22?'Accountant':'Business owner'):
    a.disposition==='External provider approval'?'Provider and operator':/manual|Hybrid/.test(a.disposition)?'Human tester':'QA engineer'
  const reason=complete?'':limited[c.id]|| (partial?('Evidence limited to '+(binding?.method||'browser content')+'. '+(eligible?blockers[c.g]||'Confirm remaining criteria.':a.humanVerification)):
    eligible?blockers[c.g]||a.dependencies:a.humanVerification)
  return [c.id,{disposition:a.disposition,priority:a.priority,reviewer,...binding,complete,partial,eligible,
    remaining:complete?'':reason+' '+c.steps+' / '+c.expected,
    criteria:c.expected,route:c.route,steps:pages.filter(p=>p.ids.includes(c.id)).map(p=>p.step)}]
}))
if(Object.keys(rows).length!==610||Object.values(rows).filter(x=>x.eligible).length!==511)throw Error('Fieldbook denominator changed')
module.exports=rows
