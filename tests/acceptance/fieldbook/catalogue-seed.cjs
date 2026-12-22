// Explicit operator invocation. No arbitrary URLs, SQL writes, credential arguments or automatic startup.
const {groups,categories,version}=require('./grocery.cjs')
const {api,directory}=require('./pilot-config.cjs')
const fs=require('node:fs'),path=require('node:path')
const {createHash}=require('node:crypto')
const C='/api/admin/storefront-categories',G='/api/admin/storefront-product-groups',P='/api/Products'
function assert(ok,why){if(!ok)throw Error(why)}
const archive='99fe5822b6699f51d6b319cdfb7df628d7fcdc3d'
async function admin(write){
  assert(api==='https://qa-api.smartsofto.com','Unexpected target')
  let token
  async function call(url,body,method=body?'POST':'GET'){
    const media=body instanceof FormData
    const res=await fetch(api+url,{redirect:'error',signal:AbortSignal.timeout(25000),method,
      headers:{...(token?{Authorization:'Bearer '+token}:{}),...(!media&&body?{'Content-Type':'application/json'}:{})},
      body:media?body:JSON.stringify(body)})
    assert(res.ok,method+' '+url+' returned '+res.status)
    return res.headers.get('content-type')?.includes('json')?res.json():null
  }
  const login=await call('/api/Auth/login',{username:'admin',password:require('./qa-access.cjs').credential('Admin',write?archive:null)})
  token=login.token
  assert(login.user.role==='Admin'&&Number(JSON.parse(Buffer.from(token.split('.')[1],'base64url')).tenant_id)===1,'Wrong QA principal')
  return call
}
async function planPhoto(i){
  const pic=require('./grocery-media.json')[i]
  if(!pic)return null
  const file=path.join(directory,'photo'+pic.i+'.jpg')
  if(!fs.existsSync(file)){
    const source=new URL(pic.photo)
    assert(['https://thumb.wikimedia.org','https://upload.wikimedia.org'].includes(source.origin),'Unapproved media source')
    const response=await fetch(source,{redirect:'error',signal:AbortSignal.timeout(20000)})
    assert(response.ok&&response.headers.get('content-type')?.startsWith('image/jpeg'),'Media source unavailable')
    const downloaded=Buffer.from(await response.arrayBuffer())
    assert(createHash('sha256').update(downloaded).digest('hex')===pic.hash,'Source thumbnail changed')
    fs.writeFileSync(file,downloaded,{flag:'wx'})
  }
  const bytes=fs.readFileSync(file)
  assert(createHash('sha256').update(bytes).digest('hex')===pic.hash,'Media changed')
  return {pic,bytes}
}
async function seed(call,mode,receipt,save,photo=planPhoto){
  assert(['preview','apply','validate','archive'].includes(mode),'Unknown mode')
  const apply=mode==='apply',missing=[],changed=[],inventory=[]
  const list=await call(C),families=await call(G),items=[...await call(P+'?includeInactive=true')]
  assert(items.some(p=>p.sku==='QA-SAMPLE'&&p.id===2)&&list.some(c=>c.slug==='qa-fixtures'&&c.id===7),'QA sentinels missing')
  assert([...items,...list,...families].every(x=>x.tenantId===1),'Tenant mismatch')
  const owned=[],expectedSkus=new Set(groups.flatMap(g=>g.packs.map(p=>p.sku)))
  assert(!items.some(p=>p.sku.startsWith('FM45-')&&!expectedSkus.has(p.sku)),'Unknown fixture SKU')
  function compare(record,body,key){
    for(const [field,value] of Object.entries(body)){
      if(field==='quantity'&&record.quantity!==value){inventory.push(key);continue}
      if((record[field]??null)!==value)changed.push(key+'.'+field)
    }
  }
  async function ensure(route,key,records,match,body){
    const matches=records.filter(match)
    assert(matches.length<=1,'Duplicate '+key)
    let item=matches[0]
    if(item){
      assert(receipt[key]===item.id,'Ownership conflict '+key)
      compare(item,body,key)
      return item.id
    }
    assert(!receipt[key],'Missing owned record '+key)
    missing.push(key)
    if(!apply)return -missing.length
    assert(!changed.length,'Manual edit detected')
    item=await call(route,body)
    assert(Number.isSafeInteger(item.id)&&item.id>0,'Uncertain creation '+key)
    receipt[key]=item.id;save()
    return item.id
  }
  const ids=[]
  for(const category of categories)ids.push(await ensure(C,category.slug,list,c=>c.slug===category.slug,category))
  let images=0
  for(const [i,g] of groups.entries()){
    const key='group-'+i,storefrontCategoryId=ids[g.category],asset=await photo(i)
    const credit=asset?.pic.terms?' Photo: '+asset.pic.author+' · '+asset.pic.license+' · '+asset.pic.terms+' · '+asset.pic.src:''
    const body={displayName:g.displayName,description:g.description+credit,storefrontCategoryId,featuredRank:g.featuredRank}
    const groupId=await ensure(G,key,families,x=>x.id===receipt[key]||x.storefrontCategoryId===storefrontCategoryId&&x.displayName===g.displayName,body)
    for(const pack of g.packs){
      const id=await ensure(P,pack.sku,items,p=>p.sku.toUpperCase()===pack.sku,{...pack,storefrontProductGroupId:groupId})
      const existing=items.find(x=>x.id===id)
      if(existing)owned.push(existing)
      if(!pack.isOnlineApproved){
        if(existing?.isActive===true)changed.push(pack.sku+'.isActive')
        if(!existing){
          missing.push('archive '+pack.sku)
          if(apply){
            await call(P+'/'+id+'/archive',undefined,'PUT')
          }
        }
        continue
      }
      if(existing&&!existing.isActive)changed.push(pack.sku+'.isActive')
      const imageKey='image-'+pack.sku
      if(asset){
        images++
        if(existing?.primaryImageUrl){
          const detail=await call(P+'/'+id)
          assert(detail.images.length===1&&detail.images[0].id===receipt[imageKey],'Media conflict '+pack.sku)
        }else{
          assert(!receipt[imageKey],'Removed media '+pack.sku)
          missing.push(imageKey)
          if(apply){
            const data=new FormData()
            data.append('files',new Blob([asset.bytes],{type:'image/jpeg'}),pack.sku+'.jpg')
            const uploaded=await call(P+'/'+id+'/images',data)
            assert(uploaded.length===1&&uploaded[0].id,'Uncertain upload')
            receipt[imageKey]=uploaded[0].id;save()
          }
        }
      }else if(existing?.primaryImageUrl)changed.push(imageKey)
    }
  }
  assert(!families.some(f=>ids.includes(f.storefrontCategoryId)&&!groups.some((_,i)=>receipt['group-'+i]===f.id)),'Foreign group')
  assert(!items.some(p=>p.storefrontProductGroupId!=null&&groups.some((_,i)=>receipt['group-'+i]===p.storefrontProductGroupId)&&!expectedSkus.has(p.sku)),'Foreign pack')
  assert(!changed.length,'Manual changes: '+changed.join(','))
  if(mode==='validate')assert(!missing.length,'Missing: '+missing.join(','))
  if(mode==='archive'){
    assert(!inventory.length,'Stock changed, stop for review')
    for(const p of owned)if(p.isActive)await call(P+'/'+p.id+'/archive',undefined,'PUT')
  }
  return {version,mode,categories:ids.length,groups:groups.length,variants:expectedSkus.size,images,operations:missing.length,quantityDifferences:inventory.length}
}
async function main(mode){
  assert(['preview','apply','validate','archive'].includes(mode),'Choose preview, apply, validate or archive')
  fs.mkdirSync(directory,{recursive:true})
  const file=path.join(directory,version+'.json'),lock=file+'.lock'
  const fd=fs.openSync(lock,'wx')
  try{
    const receipt=fs.existsSync(file)?JSON.parse(fs.readFileSync(file)):{}
    const save=()=>{fs.writeFileSync(file+'.tmp',JSON.stringify(receipt),{flag:'wx'});fs.renameSync(file+'.tmp',file)}
    const call=await admin(['apply','archive'].includes(mode))
    if(mode==='apply'||mode==='archive')console.log(await seed(call,'preview',receipt,save))
    console.log(await seed(call,mode,receipt,save))
    if(mode==='apply')console.log(await seed(call,'validate',receipt,save))
  }finally{fs.closeSync(fd);fs.unlinkSync(lock)}
}
if(require.main===module)main(process.argv[2]).catch(error=>{console.error(error.message.slice(0,200));process.exitCode=1})
module.exports={seed}
