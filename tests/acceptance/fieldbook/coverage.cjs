// Preserve the audited catalogue. Only explicit bindings can promote a case.
const {catalogue,coverage,pilot,pages}=require('./pilot-config.cjs')
const checks=require('./checks.json')
const bindings=new Map()
for(const [method,check] of Object.entries(checks)){
  for(const id of [...check.full,...check.partial]){
    if(bindings.has(id)||pilot.includes(id))throw Error('Overlapping assertion '+id)
    bindings.set(id,{method,partial:check.partial.includes(id),postgres:check.pg,also:check.also})
  }
}
const blockers={
  2:'Verify the actual customer-facing message and the resulting account state together.',
  3:'Verify the corresponding address flow end to end with independent owner and checkout readback.',
  4:'A real software keyboard is needed to verify occlusion.',
  5:'No approved matching package specification or label in the fictional catalogue.',
  7:'Verify the rendered delivery decision against persisted PIN and cart totals, including threshold changes.',
  8:'Requires a supported pricing mode, eligible-product restriction or controllable reservation clock.',
  9:'Needs a controlled review transition and assertion that no provider launch can escape the browser.',
  10:'Check the complete retry path and independently reconcile attempt, order, invoice, receipt and inventory after this sequence.',
  11:'Requires an owned order in the indicated state and the corresponding rendered history or PDF.',
  12:'Needs an isolated Admin session with the indicated grant and a before/after permission check.',
  13:'Needs a disposable Admin editor with persisted SKU readback and storefront comparison.',
  14:'The current inventory fixture tracks SKU balances and movement notes, not an independently traceable lot lifecycle.',
  15:'Needs the specific packing dataset or a rendered Admin action with readback of the handover audit.',
  16:'Needs a second delivery or draft interaction with retained attempt history and customer readback.',
  17:'Check the decision in both customer and staff views and reconcile the resulting financial and stock records.',
  18:'Needs a dedicated concurrent refund, restart, review or accounting allocation fixture.',
  19:'Needs line-specific complaint and disposition data plus an independent issue or stock readback.',
  20:'Needs a private support thread or lead transition with separate party readback.',
  21:'Needs controlled clock, delivery fault or approved message content with delivery disabled.',
  23:'Requires the specified device, accessibility interaction or narrow protected Admin page.',
  24:'Requires a scoped fault or recovery simulation with isolated before/after evidence.'
}
// Keep missing mechanisms and unavailable approval criteria in the original target.
const lot='The inventory ledger has SKU quantities and notes. It lacks an independent lot balance and origin link for this check.'
const expiry='No independently expiring delivery quote in this workflow. A changed-price rejection cannot establish an expiry rule.'
const resolution='Refund review can be rechecked against provider evidence. No operator resolution with a recorded decision and evidence is exposed.'
const gaps={
  '04-020':'A desktop viewport cannot reproduce native mobile keyboard occlusion. Use a physical phone.',
  '05-014':'Requires an approved physical packaging label and marketer identity for the selected fictional SKU.',
  '08-009':'The implemented storefront uses inclusive pricing. No exclusive price mode to exercise.',
  '08-019':'No configured product-level coupon exclusion to exercise independently of the order-wide promotion.',
  '08-026':'The checkout fixture has no independent pre-checkout reservation expiry clock or approved timeout.',
  '10-026':expiry,
  '11-017':'Multi-line clipping needs rendered PDF page inspection. PDF generation and extracted rows alone cannot prove visibility.',
  '12-011':'No approved packing-only access profile and permitted field list for comparison.',
  '14-001':lot,'14-016':lot,'14-017':lot,'14-018':lot,'14-019':lot,'14-020':lot,'14-021':lot,'14-027':lot,
  '14-024':'No approved eligible non-perishable return and lot-specific restocking path. A manual adjustment is insufficient.',
  '15-005':'Admin order list filters by status. No order reference search control to exercise.',
  '16-005':'The direct delivery action has no confirmation dialog to cancel.',
  '16-006':'No per-dispatch proof attachment facility. Delivery issue notes are a separate operation.',
  '18-025':resolution,'18-026':resolution,
  '18-027':'Awaiting an accountant-approved mixed-tax partial reversal example and expected allocation.',
  '19-015':'Deferred by D5. V1 handles replacements manually without persisted draft orders.',
  '24-003':'Requires operator confirmation of private host identity, outbound settings and memory alarms. No infrastructure access in this run.',
  '24-018':expiry
}
const limited={
  'QA-03-015':'The saved number survives a fresh service read. Verify that the next browser checkout fills this edited number.',
  'QA-11-002':'The API returns distinct PDF documents for the same order with matching stored amounts. Inspect printed totals and legibility in the rendered files.',
  'QA-11-016':'Receipt and invoice allocation agree in storage. Check the visible reference against the Admin display.',
  'QA-15-002':'Verify physical packing usability with the store owner, including pack readability and aggregate picking quantities.',
  'QA-16-001':'Staff and customer states are checked separately from the fictional proof and handover procedure. Review the latter with the owner.',
  'QA-17-023':'The customer cancellation service distinguishes approval from settlement. Confirm that distinction in the rendered timeline.',
  'QA-20-019':'A private marker stays hidden after assignment to one operator. Verify reassignment between two staff identities.',
  'QA-07-013':'Threshold logic is exercised. Verify the exact shortfall in the rendered cart below minimum.',
  'QA-07-015':'Check the displayed eligibility and quote after the final increment in a persisted cart.',
  'QA-07-016':'Verify the rendered checkout blocks progress after removing a unit from the persisted basket.',
  'QA-08-027':'Reservation concurrency is covered. Check final redemption and all billed line amounts after settlement.',
  'QA-09-015':'The basket retains the requested larger SKU. Verify switching directly from the product selector.',
  'QA-10-003':'The recovery service exposes the stock hold and prevents order creation. Verify the rendered staff exception queue.',
  'QA-10-023':'Duplicate charge prevention is exercised. Confirm the complete ambiguous creation, lookup and recovery sequence.',
  'QA-11-014':'Customer order service still reports dispatched. Confirm no successful delivery claim in the rendered order history.',
  'QA-12-005':'The browser recovers from a simulated denial. Check actual wrong-password rejection by the staff identity service.',
  'QA-12-009':'Customer access is denied. A separately approved read-only staff profile is needed for this inventory check.',
  'QA-12-010':'Customer access is denied. Verify with a staff profile that lacks payment review rights.',
  'QA-13-011':'New product title appears in the public response. Verify storefront search results against the same edited dataset.',
  'QA-13-014':'The public group moves categories. Verify an individual SKU can move independently of sibling packs.',
  'QA-13-020':'The public API reflects changes to featured rank. Verify homepage selection against the same edited dataset.',
  'QA-14-023':'Verified no second deduction after disposal. '+lot,
  'QA-15-015':'Admin renders the supplied destination. Compare the accepted checkout snapshot and staff readback in a single flow.',
  'QA-16-018':'Both packing dates checked. A separate planned-delivery report is unavailable.',
  'QA-19-018':'Zero stock rejected. '+lot,
  'QA-19-019':'SKU issuance and complaint trace checked. '+lot,
  'QA-19-023':'Returned dispatch stays outside stock. Confirm an independent inspection queue when available.',
  'QA-23-024':'The narrow packing sheet includes both lines and totals. Check heading clarity and real-device reachability.'
}
// Approved overlay. The original wording, classifications and observations stay intact.
const decisions={
  'QA-07-003':'D1 / Discounted merchandise at or above the original zone threshold qualifies. Delivery and delivery GST are excluded.',
  'QA-13-009':'D2 / FM-PRICE-001 / Reject excess selling price precision before persistence, including on edit.',
  'QA-15-020':'D3 / Require a method, staff name or provider as applicable. Audit reassignment. Never show internal cost to customers.',
  'QA-17-020':'D4 / Preview historical terms. Require explicit full cancellation for the last product. Reconcile only the remaining balance. Statutory posting pending accountant approval.',
  'QA-19-016':'D5 / Staff may authorize fewer units than affected. Record actual issue once with reason and complaint link. No photos.',
  'QA-13-006':'D6 / FM-SKU-001 / Stable generated or custom SKU, unique per tenant across case, surrounding spaces and archives.'
}
const audit=new Map(coverage.cases.map(row=>[row.id,row]))
const rows=Object.fromEntries(catalogue.cases.map(c=>{
  const a=audit.get(c.id),binding=bindings.get(c.id)
  const originalTarget=/Eligible|Partially|Already/.test(a.disposition)
  const rule=decisions[c.id]
  const eligible=originalTarget||!!rule
  const complete=eligible&&!limited[c.id]&&(binding?!binding.partial:pilot.includes(c.id))
  const partial=!complete&&(!!binding||pilot.includes(c.id))
  const reviewer=a.disposition==='Business sign-off'?(c.g===22?'Accountant':'Business owner'):
    a.disposition==='External provider approval'?'Provider and operator':/manual|Hybrid/.test(a.disposition)?'Human tester':
    a.disposition==='Blocked or ambiguous'?'Business owner and QA engineer':'QA engineer'
  const reason=complete?'':limited[c.id]|| (partial?('Evidence limited to '+(binding?.method||'browser content')+'. '+(eligible?blockers[c.g]||'Confirm remaining criteria.':a.humanVerification)):
    eligible?gaps[c.id.slice(3)]:a.humanVerification)
  if(!complete&&!reason)throw Error('Missing review requirement for '+c.id)
  return [c.id,{originalTarget,rule,originalDisposition:a.disposition,
    disposition:rule?'Eligible after V1 decision':a.disposition,priority:a.priority,reviewer,...binding,complete,partial,eligible,
    outcome:complete?'Implemented':partial?'Partial':eligible?'Blocked':a.disposition,
    remaining:complete?'':reason+' '+c.steps+' / '+c.expected,
    criteria:rule||c.expected,originalCriteria:c.expected,route:c.route,steps:pages.filter(p=>p.ids.includes(c.id)).map(p=>p.step)}]
}))
if(Object.keys(rows).length!==610||Object.values(rows).filter(x=>x.originalTarget).length!==511||Object.values(rows).filter(x=>x.eligible).length!==516)throw Error('Fieldbook denominator changed')
module.exports=rows
