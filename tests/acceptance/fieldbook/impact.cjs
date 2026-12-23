// Reviewed storefront delta and catalogue. Unknown deployments require fresh evidence.
const {version,groups}=require('./grocery.cjs')
const previous='7adb7c6b853ef6d24a902a1e1b5ba50e93ecfaef'
const catalogueRelease='99fe5822b6699f51d6b319cdfb7df628d7fcdc3d'
const phase7='9a93ebdb9ad9475960c6a6077914967cf10527fa'
const phase8='b016f5acbf7c44d1408f7190c458edfd00db0c11'
const deployed='53e49bdc9d7ba866779ddaf0ed6927a8605b41ad'
const phase9Changes = new Set([
  'QA-01-004','QA-01-005','QA-01-007','QA-01-011','QA-01-012',
  'QA-04-001','QA-04-004','QA-04-005','QA-04-007','QA-04-014','QA-04-015','QA-04-016',
  'QA-05-003','QA-05-004','QA-05-005','QA-05-006',
  'QA-23-017','FM-JY-001','FM-JY-003','FM-JY-007','FM-JY-011','FM-JY-012','FM-JY-043','FM-JY-044'
])
const changed=new Set(['FM-JY-001','FM-JY-003','QA-04-016','QA-05-003','QA-23-017','QA-23-006','QA-04-004','QA-05-005'])
const plan={}
function include(prefix,numbers,scope,reason){
  for(const n of numbers)plan[prefix+'-'+String(n).padStart(3,'0')]={scope,reason}
}
include('QA-01',[4,5,7,11,12],'catalogue','Featured product destinations and category navigation changed')
include('FM-JY',[1,3,7],'catalogue','Hero, ranked families, category visibility and photos')
include('QA-04',[1,4,5,7,14,15,16],'catalogue','Hosted search, stock and pack grouping with similar products')
include('FM-JY',[11,12],'catalogue','Sort by pack prices within a real category')
include('QA-05',[3,4,5,6],'catalogue','Real media, fallback and variant availability, price and basket')
include('QA-06',[2,3,7,8,11,12,13,17,18,19,20,24],'cart','Changed quantity controls, stock bounds, totals and persisted state')
plan['QA-06-017'].reason='Previous P2 failure, rapid clicks during hosted repricing'
include('QA-23',[8,19],'cart','Cart viewport and keyboard focus after repricing')
include('QA-06',[22,23],'isolated','Simulated price drift and unavailable line following cart change')
include('QA-02',[1,3],'account','Previously inconclusive hosted session, orders, profile, isolation and logout')
include('QA-23',[6,17],'catalogue','Mobile drawer and search keyboard dismissal')
include('QA-01',[1,3,6,8,9,10,13],'catalogue','Header, drawer, delivery, footer and account destinations')
include('FM-JY',[2,6,26,27,43,44],'catalogue','Sticky controls, business identity, live search and public delivery terms')
include('FM-JY',[40,41,42],'isolated','Expiry, failure injection, pack limits and coupon-sensitive delivery')
const phase8Changes=new Set(["QA-01-001","QA-01-003","QA-01-004","QA-01-005","QA-01-006","QA-01-007","QA-01-008","QA-01-009","QA-01-010","QA-01-011","QA-01-012","QA-01-013","QA-02-001","QA-02-003","QA-04-004","QA-04-014","QA-04-015","QA-04-016","QA-05-003","QA-05-005","QA-06-017","QA-23-006","QA-23-017","FM-JY-001","FM-JY-002","FM-JY-003","FM-JY-006","FM-JY-007","FM-JY-026","FM-JY-027","FM-JY-043","FM-JY-044"])
const authenticated=id=>plan[id]?.scope==='account'
const live=id=>!!plan[id]&&plan[id].scope!=='isolated'
function selection(pilot,failed,scope='all',id,ids){
  if(ids!==undefined&&(!Array.isArray(ids)||!ids.length||ids.some(key=>!pilot.includes(key))))throw Error('Invalid affected selection')
  const picked=pilot.filter(key=>(!ids||ids.includes(key))&&(!id||key===id)&&(
    scope==='all'?plan[key]||failed.includes(key):
    scope==='failed'?failed.includes(key):plan[key]&&plan[key].scope===scope))
  if(!picked.length)throw Error('No reviewed dependency matches')
  return picked
}
function fixtures(directory){
  const receipt=JSON.parse(require('node:fs').readFileSync(require('node:path').join(directory,version+'.json')))
  const id=(group,pack=1)=>{
    const value=receipt[groups[group-1].packs[pack-1].sku]
    if(!Number.isSafeInteger(value)||value<=0)throw Error('Missing QA receipt')
    return value
  }
  const packs=[[5,1],[5,2],[5,3],[2,1]].map(([n,k])=>({
    ...groups[n-1].packs[k-1],id:id(n,k),name:groups[n-1].displayName
  }))
  return {id,packs}
}
function stale(record,revision,suiteHash){
  if(record.target==='hosted-qa'){
    if(revision==='unverified')return true
    if(record.revision!==revision){
      // Reviewed deltas only. Carry evidence forward without skipping suite or fixture checks.
      if(revision!==deployed || phase9Changes.has(record.id))return true
      if(record.revision!==phase8 && phase8Changes.has(record.id))return true
      if(record.revision!==phase8 && record.revision!==phase7) {
        if(changed.has(record.id))return true
        if(record.revision!==catalogueRelease && !(record.revision===previous&&!plan[record.id]))return true
      }
    }
    if(live(record.id)&&record.fixtureVersion!==version)return true
  }
  if(record.suiteHash===suiteHash)return false
  // First hosted pass. Only the pack click, logout and image failure diagnostics changed.
  if(record.suiteHash==='4d3e2d7a2dfe0824be66c2ec692b0a8d9d1f4c45cd77f2d7c50ca61783a52afd')
    return ['QA-04-001','QA-02-003','FM-JY-003','QA-04-016'].includes(record.id)
  if(record.suiteHash==='8373bb8c7d2b7e46cd0518a4a6e31422f0871c3daebcfceec0b98974e5192cde')
    return record.target==='hosted-qa' ? live(record.id) : ['cart','isolated'].includes(plan[record.id]?.scope)
  return true
}
module.exports={plan,phase7,phase8,version,deployed,authenticated,live,selection,fixtures,stale}
