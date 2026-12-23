const assert=require('node:assert/strict')
const {pages,extras,pilot,catalogue,selectCases,coverage}=require('./pilot-config.cjs')
const status=require('./journey.js')
assert.equal(pages.length,37)
assert.equal(new Set(pages.flatMap(p=>p.ids)).size,catalogue.cases.length+extras.length)
assert.equal(extras.length,44)
for(const id of pilot.filter(id=>id.startsWith('QA-')))assert.match(coverage.cases.find(c=>c.id===id).disposition,/Eligible|Partially|Already|Hybrid|Exclusively manual/)
for(const p of pages){
  assert.equal(new Set(p.ids).size,p.ids.length)
  const requested={module:p.step,environment:'qa',mode:'page'}
  const ids=pilot.filter(id=>p.ids.includes(id))
  if(!ids.length){assert.throws(()=>selectCases(requested));continue}
  assert.deepEqual(selectCases(requested),ids)
  assert.deepEqual(selectCases({...requested,mode:'page-failed'},[ids[0],'fake']),[ids[0]])
  assert.throws(()=>selectCases({...requested,environment:'production'}))
}
const affected={environment:'qa',mode:'affected'}
const keys=selectCases(affected)
// 41 prior dependencies and 16 additions for Phase 8.
assert.equal(keys.length,57)
assert.equal(new Set(keys).size,57)
const focus=['QA-23-006','QA-23-017']
assert.deepEqual(selectCases({...affected,ids:focus}).sort(),focus)
const impact=require('./impact.cjs')
const previousShop = {target:'hosted-qa',revision:impact.phase8,suiteHash:'same',fixtureVersion:impact.version}
assert.equal(impact.stale({...previousShop,id:'QA-04-001'},impact.deployed,'same'),true)
assert.equal(impact.stale({...previousShop,id:'QA-06-017'},impact.deployed,'same'),false)
assert.equal(impact.stale({...previousShop,id:'QA-06-017',fixtureVersion:'unknown'},impact.deployed,'same'),true)
const prior={target:'hosted-qa',revision:'99fe5822b6699f51d6b319cdfb7df628d7fcdc3d',suiteHash:'same',fixtureVersion:impact.version}
for(const id of [...focus,'FM-JY-001','FM-JY-003','QA-04-016'])
  assert.equal(impact.stale({...prior,id},impact.deployed,'same'),true)
assert.equal(impact.stale({...prior,id:'QA-06-017'},impact.deployed,'same'),true)
assert.equal(impact.stale({...prior,id:'QA-06-020'},impact.deployed,'same'),false)
assert.equal(impact.stale({...prior,id:'QA-06-017',fixtureVersion:'unknown'},impact.deployed,'same'),true)
assert.equal(impact.stale({...prior,id:'QA-06-017'},'other','same'),true)
assert.deepEqual(selectCases({...affected,scope:'failed'},['QA-04-001']),['QA-04-001'])
assert.deepEqual(selectCases({...affected,ids:['QA-06-017']}),['QA-06-017'])
for(const invalid of [{environment:'production'},{ids:[]},{ids:['QA-99-999']},{scope:'unknown'}])assert.throws(()=>selectCases({...affected,...invalid}))
const id='QA-01-001',page={ids:[id]}
const state={pilot,latest:{[id]:{status:'passed',timestamp:'2026',target:'hosted-qa',revision:'one'}},revision:'one'}
const review={live:true,business:true,visual:true,accepted:true}
assert.equal(status(page,state,()=>0).status,'Hosted verification pending')
assert.equal(status(page,state,()=>0,review).status,'Accepted')
assert.equal(status(page,state,()=>3,review).status,'Failures to investigate')
assert.equal(status(page,state,()=>0,{...review,invalidated:'2027'}).status,'Retest required')
assert.equal(status(page,{...state,revision:'two'},()=>0,review).status,'Retest required')
assert.equal(status(page,state,()=>0,{...review,accepted:false}).status,'Ready for acceptance')

const partial={...state,coverage:{[id]:{complete:false,partial:true,disposition:'Eligible for full automation'}},latest:{[id]:{...state.latest[id],partial:true}}}
assert.equal(status(page,partial,()=>0,review).passes.length,0)
assert.equal(status(page,partial,()=>0,review).status,'Coverage incomplete')
