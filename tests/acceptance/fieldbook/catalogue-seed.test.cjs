const {test}=require('node:test')
const assert=require('node:assert/strict')
const {seed}=require('./catalogue-seed.cjs')
test('isolated seed, resumed writes, media, consumed stock and ownership',async()=>{
  const db={'storefront-categories':[{id:7,tenantId:1,slug:'qa-fixtures'}],'storefront-product-groups':[],Products:[{id:2,tenantId:1,sku:'QA-SAMPLE',quantity:19}]}
  let seq=10,changes=0
  const call=async(url,body,method)=>{
    const [type,id,op]=url.split('?')[0].split('/').filter(s=>s&&s!=='admin'&&s!=='api')
    const table=db[type],item=table.find(x=>x.id===Number(id))
    if(!body&&!method)return item||table
    changes++
    if(op==='archive'){item.isActive=false;return}
    if(op==='images'){item.primaryImageUrl='local';return item.images=[{id:++seq}]}
    const row={tenantId:1,id:++seq,isActive:true,...body}
    table.push(row);return row
  }
  const receipt={}
  const run=(mode,map=receipt)=>seed(call,mode,map,()=>{},i=>i===0?{pic:{},bytes:Buffer.from('test')}:null)
  await run('preview');assert.equal(changes,0)
  const initial=await run('apply')
  assert.equal(initial.groups,24);assert.equal(initial.variants,50)
  const writes=changes
  assert.equal((await run('apply')).operations,0)
  assert.equal(changes,writes)
  assert.equal(db.Products[0].quantity,19)
  await assert.rejects(run('preview',{}),/Ownership/)
  const hidden=db.Products.find(p=>p.sku==='FM45-V1-HIDDEN')
  hidden.isActive=true
  await assert.rejects(run('preview'),/Manual changes/)
  hidden.isActive=false
  const first=db.Products[1]
  first.quantity--
  assert.equal((await run('apply')).quantityDifferences,1)
  assert.equal(changes,writes)
  await assert.rejects(run('archive'),/Stock changed/)
  first.quantity++;first.price++
  await assert.rejects(run('preview'),/Manual changes/)
  first.price--;await run('archive')
  assert.ok(db.Products.slice(1).every(x=>!x.isActive))
  assert.equal(db.Products[0].isActive,undefined)
})
