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
  if(['7-24','3-1','9-3','9-10','7-22'].includes(key)) state.addresses.push(second)
  if(key==='9-7')state.addresses=[]
  const lines=key==='9-6'?[]:[{id:'101',qty:key==='9-1'?1:2}]
  if(key==='9-15')lines.push({id:'102',qty:1})
  if(key==='9-20'||key==='9-14')lines.push({id:'104',qty:1})
  let starts=0,quotes=0,release,finish
  const held=new Promise(resolve=>{release=resolve}),finished=new Promise(resolve=>{finish=resolve})
  await p.route('**/api/Products',r=>r.fulfill({json:published}))
  await p.route('**/api/checkout/razorpay/**',r=>{
    if(r.request().method()==='GET')return r.fulfill({json:[]})
    starts++
    return r.abort()
  })
  await p.route('**/api/Orders/price',async r=>{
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
    if(key==='7-24'&&other)await Promise.race([held,new Promise(resolve=>setTimeout(resolve,12000).unref())])
    return r.fulfill({json:{items:key==='9-23'?[]:items,subtotal,total:subtotal+fee,taxes:0,deliveryCharge:fee,
      delivery:{pinCode:other?'122002':'122001',serviceable:key==='9-17'||ready,canCheckout:ready,deliveryCharge:fee,minimumOrderShortfall:ready?0:10,minimumOrder:ready?0:90}}}).finally(()=>{if(key==='7-24'&&other)finish()})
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
  await amount(key==='9-1'?60:key==='9-16'?80:key==='9-15'?175:key==='9-20'||key==='9-14'?155:100)
  if(key==='9-2'||key==='9-14'||key==='9-15'){
    await t.open('/cart')
    const remove=name=>p.getByRole('button',{name:'Remove '+name,exact:true})
    if(key==='9-2')await p.getByRole('button',{name:/Increase quantity for Alpha pack/}).first().click()
    else if(key==='9-14')await remove('Alpha reserve').click()
    else await remove('Alpha pack').first().click()
    await p.waitForFunction(key=>{
      const cart=JSON.parse(localStorage.cart)
      return cart.length===1&&(key==='9-2'?cart[0].qty===3:key==='9-14'?String(cart[0].id)==='101':String(cart[0].id)==='102')
    },key)
    const before=quotes
    await t.open('/checkout')
    await amount(key==='9-2'?140:key==='9-14'?100:95)
    const summary=await p.locator('[aria-labelledby=checkout-summary-heading]').innerText()
    t.check(quotes>before&&!summary.includes('Alpha reserve')&&summary.includes(key==='9-2'?'Qty 3':key==='9-14'?'100 g':'200 g'),'New quote matches retained basket')
  }
  if(key==='9-24'){
    await p.evaluate(()=>{localStorage.removeItem('auth_token');localStorage.removeItem('auth_user');window.dispatchEvent(new Event('auth:changed'))})
    await t.visible(p.locator('main a[href="/login"]').or(p.locator('#login-email')).first(),'Reauthentication required')
    t.check(!await pay.count(),'No payment action after invalidation')
  }
  if(key==='7-24'){
    const select=p.getByLabel('Choose a saved address')
    const pending=p.waitForRequest(r=>r.url().endsWith('/Orders/price')&&r.postDataJSON().shippingAddressId===2)
    await select.selectOption({index:1})
    await pending
    await select.selectOption({index:0})
    await amount(100)
    release()
    await finished
    await p.evaluate(()=>new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(()=>r(true)))))
    await amount(100)
    t.check(await phone.inputValue()===state.addresses[0].phone,'Previous quote cannot win')
  }
  if(key==='9-1'){
    const text=await p.locator('[aria-labelledby=checkout-summary-heading]').innerText()
    t.check(['Alpha pack','100 g','Qty 1','40.00','20.00','60.00','Prices include applicable GST'].every(x=>text.includes(x)),'Pack, fee, included taxes and total agree')
    t.check(published.find(x=>x.id===101).quantity===4,'Opening stock four')
  }
  if(key==='9-11'){
    await phone.fill(second.phone)
    await t.reload()
    await amount(100)
    t.check(await phone.inputValue()===state.addresses[0].phone,'Unsaved override discarded')
  }
  if(key==='9-12'||key==='9-13'){
    const path=key==='9-12'?'/shipping-and-delivery-policy':'/cancellation-and-refund-policy'
    const link=p.locator('a[href="'+path+'"]').first()
    await link.click()
    await t.path(path)
    await p.goBack()
    await amount(100)
  }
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
  if(['9-8','9-9','23-16'].includes(key)){
    await phone.fill(key==='9-8'?'':'123')
    await pay.click()
    await t.visible(p.locator('#checkout-phone[aria-invalid=true]'),'Invalid phone stops checkout')
    if(key==='23-16')t.check(await phone.evaluate(e=>e.getAttribute('aria-describedby')?.split(' ').some(id=>document.getElementById(id)?.innerText.trim())),'Phone error linked to the input')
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
for(const [g,ns] of [[3,[1]],[7,[22,24,25]],[9,[1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,23,24]]]){
  for(const n of ns)register('QA-0'+g+'-'+String(n).padStart(3,'0'),(p,t)=>checkout(p,t,g+'-'+n))
}
async function signIn(p,t,state){
  await t.open('/login')
  await hydrated(p,'#login-email')
  await login(p,state)
  await p.waitForURL('**/products')
}

for(const n of [4,5,6,9,10,11,12,13])register('QA-11-'+String(n).padStart(3,'0'),async(p,t)=>{
  const state=await fixture(p)
  await p.route('**/api/checkout/razorpay/**',r=>r.request().method()==='GET'?r.fulfill({json:[]}):r.abort())
  const status=({10:4,11:5,12:2,13:3})[n]||1
  const invoiceStatus=n===9?1:2
  const rows=[51,52].map((id,i)=>({id,orderNumber:'FICT'+id,orderDate:'2026-01-0'+(1+i)+'T19:15:00Z',
    status:i?status:1,invoiceStatus:i?invoiceStatus:2,totalAmount:i?80:40,
    items:[{productId:101,productName:'Alpha pack',quantity:1+i,unitPrice:40,lineTotal:i?80:40}]}))
  await p.route('http://127.0.0.1:47832/api/Orders**',r=>{
    const req=r.request(),path=new URL(req.url()).pathname
    if(!req.headers().authorization||req.method()!=='GET')return r.abort()
    const value=path==='/api/Orders'?rows:rows.find(o=>path==='/api/Orders/'+o.id)
    return value?r.fulfill({json:value}):r.abort()
  })
  await signIn(p,t,state)
  await t.open('/orders')
  const link=id=>p.locator('main a[href="/order/'+id+'"]')
  await t.visible(link(52),'Order list loaded')
  if(n===4)await t.reload()
  await t.visible(link(52),'Latest order visible')
  const first=p.locator('main li').filter({has:p.locator('a[href="/order/52"]')}).first()
  t.check(await link(52).count()===1&&await p.locator('main li h2').first().innerText()==='Order #FICT52','Newest order listed first once')
  if(n===6)t.check(await first.locator('time').innerText()==='3 Jan 2026','List uses Indian business date')
  if(n===5){
    await link(51).click()
    await t.visible(p.getByRole('heading',{level:1,name:'Order #FICT51'}),'First detail')
    await p.locator('main a[href="/orders"]').last().click()
    await t.visible(link(52),'Return to list')
  }
  await link(52).click()
  await t.visible(p.getByRole('heading',{level:1,name:'Order #FICT52'}),'Matching second detail')
  const main=p.locator('main')
  t.check((await main.innerText()).includes('80.00')&&!await main.getByText(/FICT51/).count(),'Matching order total and identity')
  if(n===6)t.check(await main.locator('time').first().innerText()==='3 Jan 2026','Detail uses Indian business date')
  if(n===9)t.check(await main.getByText('Unpaid',{exact:true}).isVisible()&&!await main.getByRole('button',{name:/receipt/i}).count(),'Unpaid without receipt')
  const step=main.locator('[aria-current=step]')
  if(n===13)t.check(await main.getByText('This order was cancelled.').isVisible()&&!await step.count(),'Cancellation replaces delivery timeline')
  else t.check(await step.count()===1&&await step.innerText()===({1:invoiceStatus===1?'Pending':'Confirmed',2:'Delivered',4:'Preparing',5:'Out for Delivery'})[status],'Only the correct step is active')
  if(n===11||n===13)t.check(await t.capture(p,'journey'),'Timeline evidence')
})

for(const n of [14,20])register('QA-03-0'+n,async(p,t)=>{
  const state=await fixture(p)
  if(n===14)state.addresses.push({...state.addresses[0],id:2,label:'Office',addressLine1:'Other Street'})
  let deletes=0
  await p.route('http://127.0.0.1:47832/api/Clients/addresses/1',r=>{
    if(r.request().method()!=='DELETE'||!r.request().headers().authorization)return r.abort()
    state.addresses=state.addresses.filter(x=>x.id!==1)
    deletes++
    return r.fulfill({status:204})
  })
  await signIn(p,t,state)
  await t.open('/profile')
  await p.getByRole('button',{name:'Remove',exact:true}).first().click()
  await p.getByRole('button',{name:'Remove address',exact:true}).click()
  await t.visible(p.getByText('Address removed.'),'Deletion acknowledged')
  await t.reload()
  const form=p.locator('[aria-labelledby=profile-addresses]')
  if(n===20){
    await t.visible(form.getByText(/No saved addresses yet/),'Empty list after reload')
    await t.visible(form.getByRole('button',{name:/add|save address/i}).first(),'Create offered')
  }else{
    await t.visible(form.getByText(/Other Street/).first(),'Surviving address retained')
    await p.evaluate(()=>localStorage.cart=JSON.stringify([{id:'101',qty:1}]))
    await p.route('**/api/Products',r=>r.fulfill({json:published}))
    await p.route('**/api/checkout/razorpay/**',r=>r.request().method()==='GET'?r.fulfill({json:[]}):r.abort())
    await p.route('**/api/Orders/price',r=>r.fulfill({json:{items:[],subtotal:40,total:40}}))
    await t.open('/checkout')
    await t.visible(p.locator('main address').filter({hasText:'Other Street'}).first(),'Only remaining address offered at checkout')
  }
  t.check(deletes===1&&!(await p.locator('main').innerText()).includes('Fixture Street'),'One removal, no stale address')
})
// The Admin bundle runs in a separate loopback fixture. Only synthetic browser
// state is installed. Server authorization remains a separate integration gate.
const staffOrigin='http://127.0.0.1:47834'
for(const n of [2,4,5])register('QA-12-'+String(n).padStart(3,'0'),async(p,t)=>{
  let attempts=0,reads=0
  await p.route(staffOrigin+'/api/**',r=>{
    const req=r.request()
    if(new URL(req.url()).pathname==='/api/Auth/login'&&req.method()==='POST')attempts++
    else reads++
    return r.fulfill({status:401,json:{}})
  })
  await t.open(n===2?'/orders':'/login')
  // Strict-mode AuthGate may replace the guest navigation twice.
  await p.locator('form input[type=password]').waitFor({state:'visible'})
  await hydrated(p,'form input')
  t.check(p.url()===staffOrigin+'/login','Only the Admin login form is reachable')
  if(n===2)t.check(!reads&&!await p.locator('table tbody tr').count(),'Guest redirected without any staff read')
  else{
    if(n===5){
      await p.locator('form input').first().fill('fictional-tester')
      await p.locator('input[type=password]').fill(require('node:crypto').randomUUID())
    }
    const submit=p.locator('form button[type=submit]')
    if(n===4){
      t.check(await submit.isDisabled(),'Empty credentials cannot submit')
      await p.locator('input[type=password]').press('Enter')
    }else{
      await submit.click()
      await t.visible(p.getByText('Invalid username or password',{exact:true}),'Recoverable login error')
    }
    t.check(attempts===Number(n===5)&&await p.locator('input[type=password]').isEditable(),'Bounded submission and editable form')
  }
  t.check(await p.evaluate(()=>!localStorage.auth_token&&!localStorage.auth_user),'No admin session')
},false,1280)

for(const n of [4,5,7])register('QA-13-'+String(n).padStart(3,'0'),async(p,t)=>{
  let writes=0
  await p.route(staffOrigin+'/api/**',r=>{
    if(r.request().method()!=='GET')writes++
    return r.fulfill({json:[]})
  })
  await t.open('/login')
  await hydrated(p,'form input')
  await p.evaluate(()=>{
    const payload=btoa(JSON.stringify({exp:Math.floor(Date.now()/1000)+180}))
    localStorage.auth_token='fixture.'+payload+'.invalid'
    localStorage.auth_user=JSON.stringify({id:'fiction',username:'tester',role:'Admin'})
  })
  await t.open('/products/new')
  await hydrated(p,'form input')
  const fields=p.locator('form input')
  await fields.first().fill(n===4?'':n===5?'   ':'Fictional sample')
  await fields.nth(1).fill('FB-FICTION')
  const numeric=p.locator('form input[type=number]')
  await numeric.first().fill(n===7?'-1':'40')
  await numeric.nth(1).fill('10')
  await numeric.nth(2).fill('5')
  await p.locator('form button[type=submit]').click()
  await t.visible(p.getByText(n===7?'Enter a valid non-negative price.':'Name is required.',{exact:true}),'Invalid field identified')
  t.check(!writes,'No product submitted')
},false,1280)
register('QA-23-016',(p,t)=>checkout(p,t,'23-16'))
for(const id of ['QA-02-024','QA-03-018','QA-24-004','QA-24-015'])register(id,async(p,t)=>{
  const state=await fixture(p)
  await signIn(p,t,state)
  await t.open('/profile')
  await t.visible(p.getByText(/Fixture Street/).first(),'First profile loaded')
  if(id==='QA-03-018'){
    await p.getByRole('button',{name:'Account: Fieldbook Tester'}).click()
    await p.getByRole('button',{name:/log out|logout|sign out/i}).click()
    await p.waitForFunction(()=>!localStorage.auth_token)
    await p.waitForURL('**/')
    const other='second@example.test'
    await p.route('http://127.0.0.1:47832/api/**',r=>{
      const path=new URL(r.request().url()).pathname
      if(path.endsWith('customer/login')&&r.request().postDataJSON().email===other){
        const token='fixture.'+Buffer.from(JSON.stringify({sub:'second',exp:Math.floor(Date.now()/1000)+300})).toString('base64url')+'.local'
        return r.fulfill({json:{token,user:{id:'second',email:other,displayName:'Other Tester'}}})
      }
      if(r.request().method()!=='GET')return r.abort()
      if(path.endsWith('/contact-verification'))return r.fulfill({json:{email:{verified:true},mobile:{verified:false}}})
      if(path.endsWith('/Clients/me'))return r.fulfill({json:{name:'Other Tester',email:other,hasClientProfile:true}})
      if(path.endsWith('/Clients/addresses'))return r.fulfill({json:[]})
      return r.fulfill({json:[]})
    })
    await t.open('/login')
    await hydrated(p,'#login-email')
    await login(p,state,other)
    await p.waitForURL('**/products')
    await t.open('/profile')
    await t.visible(p.getByText(/No saved addresses yet/),'Second account has no addresses')
    await t.reload()
    await t.visible(p.getByText(/No saved addresses yet/),'Second account remains empty')
    t.check(await p.locator('#profile-name').inputValue()==='Other Tester'&&!await p.getByText(/Fixture Street/).count(),'Previous address absent')
  }else if(id==='QA-24-015'){
    let release,submitted
    const hold=new Promise(resolve=>{release=resolve})
    const sent=new Promise(resolve=>{submitted=resolve})
    await p.route('**/api/Clients/addresses/1',async r=>{
      submitted()
      await Promise.race([hold,new Promise(resolve=>setTimeout(resolve,5000).unref())])
      return r.fallback()
    })
    await p.getByRole('button',{name:'Edit',exact:true}).click()
    await p.getByLabel('Address line 2',{exact:true}).fill('Gate B')
    const form=p.locator('[aria-labelledby=profile-addresses]')
    const save=form.getByRole('button',{name:'Save changes',exact:true})
    await save.click()
    await sent
    const busy=form.getByRole('button',{name:/Saving/})
    t.check(await busy.isDisabled(),'Disabled during in-flight save')
    await busy.evaluate(el=>el.click())
    release()
    await t.visible(p.getByText(/Address updated/),'Save completed')
    await t.reload()
    await t.visible(p.getByText(/Gate B/).first(),'Updated address persisted')
    t.check(state.writes===1&&state.addresses.length===1,'Exactly one update after repeated click')
  }else{
    await p.locator('#profile-name').fill('Changed Tester')
    await p.evaluate(()=>{localStorage.auth_token='fixture.'+btoa(JSON.stringify({exp:1}))+'.invalid'})
    if(id==='QA-02-024'){
      await p.locator('form button').click()
      await t.visible(p.getByText(/sign in again to save/i).or(p.locator('#login-email')).first(),'Expired profile save refused')
    }
    await t.open('/profile')
    await t.visible(p.locator('#login-email'),'Login required after expiry')
    t.check(!state.writes&&!await p.getByText(/Fixture Street/).count(),'Expired session cannot update or read previous profile')
  }
},false,1440)

register('QA-20-017',async(p,t)=>{
  await t.open('/products')
  await p.locator('a[href="/bulk-orders"]').last().click()
  await t.path('/bulk-orders')
  await t.visible(p.locator('input[name=quantities]'),'Bulk quantity field')
  await t.visible(p.locator('input[name=contact]'),'Bulk contact field')
},false,1440)

register('QA-12-007',async(p,t)=>{
  await p.route(staffOrigin+'/api/**',r=>r.request().method()==='GET'?r.fulfill({json:[]}):r.abort())
  await t.open('/login')
  await hydrated(p,'form input')
  await p.evaluate(()=>{
    const payload=btoa(JSON.stringify({exp:Math.floor(Date.now()/1000)+180}))
    localStorage.auth_token='fixture.'+payload+'.invalid'
    localStorage.auth_user=JSON.stringify({id:'fiction',username:'tester',role:'Admin'})
  })
  await t.open('/orders')
  await p.getByRole('button',{name:'Account: tester'}).click()
  await p.getByRole('button',{name:'Logout'}).click()
  await p.locator('form input[type=password]').waitFor()
  await t.open('/orders')
  await p.locator('form input[type=password]').waitFor()
  t.check(p.url()===staffOrigin+'/login'&&await p.evaluate(()=>!localStorage.auth_token&&!localStorage.auth_user),'Admin logout survives navigation')
},false,1280)
module.exports={cases,hosted}
