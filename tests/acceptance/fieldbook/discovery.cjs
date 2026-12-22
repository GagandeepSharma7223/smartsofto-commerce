// Browser checks share the fieldbook runner, its network policy and disposable contexts.
const {fixture,login,hydrated}=require('./accounts.cjs')
const {published}=require('./basket-data.cjs')
const cases={},hosted=[]
function register(id,test,live=false,width=390){
  cases[id]=[[{width,height:844}],test]
  if(live)hosted.push(id)
}
register('QA-05-010',async(p,t)=>{
  const id=require('./impact.cjs').fixtures(require('./pilot-config.cjs').directory).id(5)
  await t.open('/product/'+id)
  const img=p.locator('#product-gallery img').first()
  await t.visible(img,'Selected product photo')
  t.check(/Fresh Paneer/i.test(await img.getAttribute('alt')||'')&&/Fresh Paneer/i.test(await p.locator('main h1').innerText()),'Image alternative identifies the selected family')
},true)
register('QA-23-018',async(p,t)=>{
  await t.open('/')
  await p.keyboard.press('Tab')
  t.check(await p.locator('a.skip-link:focus').count()===1,'Skip link receives keyboard focus')
  await p.keyboard.press('Enter')
  await t.path('/#main-content')
  await p.keyboard.press('Tab')
  t.check(await p.locator('#main-content :focus').count()===1,'Keyboard reaches main content')
},true,1440)
for(const n of [4,5,20])register('QA-20-'+String(n).padStart(3,'0'),async(p,t)=>{
  let sends=0
  await p.route('**/api/**',r=>{
    if(r.request().method()==='POST')sends++
    return r.abort()
  })
  await t.open('/contact')
  await hydrated(p,'#enquiry textarea')
  const email=p.locator('#enquiry input[name=email]'),message=p.locator('#enquiry textarea')
  const text='Fictional fieldbook enquiry'
  await email.fill(n===4?'':n===5?'wrong':'guest@example.invalid')
  await message.fill(text)
  await p.locator('#enquiry button').last().click()
  if(n===20){
    await t.visible(p.locator('#enquiry [role=alert]'),'Offline error visible')
    t.check(sends===1&&await message.inputValue()===text,'Unsent message preserved')
  }else t.check(!sends&&await email.evaluate((e,empty)=>!!e.validationMessage&&(empty?e.validity.valueMissing:e.validity.typeMismatch),n===4),'Invalid email prevents submission')
})
register('QA-20-007',async(p,t)=>{
  await t.open('/account-support')
  await t.visible(p.locator('#login-email').or(p.locator('main a[href="/login"]')).first(),'Signed-out support gate')
  t.check(!await p.locator('main textarea').count(),'Guest cannot access private tickets')
},true)

async function checkout(p,t,key){
  const state=await fixture(p)
  const second={...state.addresses[0],id:2,label:'Office',addressLine1:'Fixture Park',postalCode:'122002',phone:'9000000002'}
  if(['3-1','9-3','9-10','7-22'].includes(key)) state.addresses.push(second)
  if(key==='9-7')state.addresses=[]
  const lines=key==='9-6'?[]:[{id:'101',qty:2}]
  if(key==='9-20')lines.push({id:'104',qty:1})
  let starts=0,quotes=0
  await p.route('**/api/Products',r=>r.fulfill({json:published}))
  await p.route('**/api/checkout/razorpay/**',r=>{
    if(r.request().method()==='GET')return r.fulfill({json:[]})
    starts++
    return r.abort()
  })
  await p.route('**/api/Orders/price',r=>{
    const request=r.request().postDataJSON()
    const items=request.items.map(({productId,quantity})=>{
      const product=published.find(x=>x.id===productId)
      return {productId,quantity,unitPrice:product.price,lineTotal:quantity*product.price,productName:product.name}
    })
    const subtotal=items.reduce((s,x)=>s+x.lineTotal,0)
    const other=request.shippingAddressId===2,fee=key==='9-16'?0:other?35:20
    const ready=key!=='9-17'&&!(other&&key==='9-3')
    quotes++
    if(key==='7-25')return r.abort()
    return r.fulfill({json:{items:key==='9-23'?[]:items,subtotal,total:subtotal+fee,taxes:0,deliveryCharge:fee,
      delivery:{pinCode:other?'122002':'122001',serviceable:key==='9-17'||ready,canCheckout:ready,deliveryCharge:fee,minimumOrderShortfall:ready?0:10,minimumOrder:ready?0:90}}})
  })
  await t.open('/login')
  await hydrated(p,'#login-email')
  await p.evaluate(lines=>localStorage.cart=JSON.stringify(lines),lines)
  if(key!=='9-4'){
    await login(p,state)
    await p.waitForURL('**/products')
  }
  await t.open('/checkout')
  if(key==='9-4'){
    await t.visible(p.locator('#login-email').or(p.locator('main a[href="/login"]')).first(),'Checkout login gate')
    return t.check(!starts&&!await p.locator('[form=checkoutForm]').count(),'No guest payment')
  }
  const pay=p.locator('button[form=checkoutForm]'),phone=p.locator('#checkout-phone')
  await t.visible(pay,'Review payment control')
  if(key==='9-6')return t.check(await pay.isDisabled()&&!starts,'Empty basket cannot pay')
  if(key==='9-7')return t.visible(p.locator('#checkout-line1, input[autocomplete="address-line1"]').first(),'New address entry offered')
  await p.waitForFunction(()=>document.querySelector('#checkout-phone')?.value.length===10)
  const amount=async total=>{
    await t.visible(pay.filter({hasText:new RegExp('Pay.*'+total+'(?:[.]00)?$')}),'Reviewed total '+total)
    t.check(await pay.isEnabled(),'Valid quote enables review')
  }
  if(['9-17','9-23','7-25'].includes(key)){
    await t.visible(p.getByRole('button',{name:'Try again'}).or(p.getByText(/minimum|more to/i)).first(),'Ineligible quote feedback')
    return t.check(quotes>0&&await pay.isDisabled()&&!starts,'Payment remains unavailable')
  }
  await amount(key==='9-16'?80:key==='9-20'?155:100)
  if(['3-1','9-3','9-10','7-22'].includes(key)){
    const select=p.getByLabel('Choose a saved address')
    t.check(await phone.inputValue()===state.addresses[0].phone,'Initial saved phone')
    await select.selectOption({index:1})
    await p.waitForFunction(()=>document.querySelector('#checkout-phone').value.endsWith('2'))
    if(key==='9-3'){
      await t.visible(p.getByText(/unavailable|not available|not serviceable|cannot deliver|not supported/i).first(),'Unsupported destination')
      t.check(await pay.isDisabled(),'Old quote discarded')
      await select.selectOption({index:0})
      await amount(100)
    }else{
      await amount(115)
      t.check(await phone.inputValue()===second.phone&&(await p.locator('main').innerText()).includes(second.addressLine1),'Second address and phone')
    }
  }
  if(key==='9-8'||key==='9-9'){
    await phone.fill(key==='9-8'?'':'123')
    await pay.click()
    await t.visible(p.locator('#checkout-phone[aria-invalid=true]'),'Invalid phone stops checkout')
    if(key==='9-9'){
      await phone.fill(state.addresses[0].phone);await phone.blur()
      t.check(await phone.getAttribute('aria-invalid')!=='true','Corrected phone accepted')
    }
  }
  if(key==='9-18'){await t.reload();await amount(100);t.check(await phone.inputValue()===state.addresses[0].phone,'Selection recovered')}
  if(key==='9-19'){await p.goBack();await t.path('/products')}
  if(['9-5','9-20'].includes(key)){
    const summary=await p.locator('[aria-labelledby=checkout-summary-heading]').innerText()
    t.check(summary.includes('Alpha pack')&&summary.includes('2')&&(key!=='9-20'||summary.includes('Alpha reserve')),'Basket lines in review')
    t.check(await p.evaluate(lines=>JSON.stringify(JSON.parse(localStorage.cart))===JSON.stringify(lines),lines),'Basket unchanged')
  }
  t.check(!starts&&!state.writes&&quotes>0,'No payment launch or account writes')
}
for(const [g,ns] of [[3,[1]],[7,[22,25]],[9,[3,4,5,6,7,8,9,10,16,17,18,19,20,23]]]){
  for(const n of ns)register('QA-0'+g+'-'+String(n).padStart(3,'0'),(p,t)=>checkout(p,t,g+'-'+n))
}
module.exports={cases,hosted}
