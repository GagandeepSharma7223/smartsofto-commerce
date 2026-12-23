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
  // Add the alternate pack through its real selector after sign-in.
  if(key==='9-20'||key==='9-14')lines.push({id:'104',qty:1})
  let starts=0,quotes=0,release,finish
  const held=new Promise(resolve=>{release=resolve}),finished=new Promise(resolve=>{finish=resolve})
  await p.route('**/api/Products',r=>r.fulfill({json:published}))
  await p.route('**/api/checkout/razorpay/**',r=>{
    if(r.request().method()==='GET')return r.fulfill({json:[]})
    if(key==='9-21'&&r.request().url().endsWith('/recovery/local-attempt/check'))
      return r.fulfill({json:{checkoutId:'local-attempt',status:'verifying',orderId:null}})
    starts++
    if(key==='9-21'&&r.request().url().endsWith('/orders')&&r.request().postDataJSON().expectedAmountPaise===10000){
      return r.fulfill({json:{status:'pending',orderId:null,checkoutId:'local-attempt',razorpayOrderId:'fictional-order',
        keyId:'fixture',amountPaise:10000,currency:'INR'}})
    }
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
    const edited=key==='3-19'&&state.addresses[0].postalCode==='122009'
    const ready=!edited&&key!=='9-17'&&!(other&&key==='9-3')
    quotes++
    if(key==='7-25')return r.abort()
    if(key==='7-24'&&other)await Promise.race([held,new Promise(resolve=>setTimeout(resolve,12000).unref())])
    return r.fulfill({json:{items:key==='9-23'?[]:items,subtotal,total:subtotal+fee,taxes:0,deliveryCharge:fee,
      delivery:{pinCode:edited?'122009':other?'122002':'122001',serviceable:key==='9-17'||ready,canCheckout:ready,deliveryCharge:fee,minimumOrderShortfall:ready?0:10,minimumOrder:ready?0:90}}}).finally(()=>{if(key==='7-24'&&other)finish()})
  })
  await t.open('/login')
  await hydrated(p,'#login-email')
  await p.evaluate(lines=>localStorage.cart=JSON.stringify(lines),lines)
  if(key!=='9-4'){
    await login(p,state)
    await p.waitForURL('**/products')
  }
  if(key==='9-15'){
    const group=p.locator('.catalog-product-card').filter({has:p.locator('option[value="102"]')})
    await group.locator('select').selectOption('102')
    await t.visible(group.locator('a[href="/product/102"]').first(),'Selected SKU link')
    t.check((await group.locator('.catalog-product-card__price').innerText()).includes('75'),'Selected SKU price')
    await group.getByRole('button',{name:'Add to cart',exact:true}).click()
    await p.waitForFunction(()=>JSON.parse(localStorage.cart).some(x=>x.id==='102'&&x.qty===1))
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
  if(key==='9-21'){
    await p.evaluate(()=>{
      window.opens=0
      window.Razorpay=class {
        constructor(options){this.options=options}
        on(){}
        open(){
          if(this.options.order_id==='fictional-order'&&this.options.amount===10000)window.opens++
          this.options.modal.ondismiss()
        }
      }
    })
    await pay.evaluate(button=>{button.click();button.click()})
    await t.visible(p.getByText(/Payment window closed/).first(),'Fake payment window dismissed')
    const opens=await p.evaluate(()=>window.opens)
    t.check(starts===1&&opens===1,'One request and one fake launch',{starts,opens})
    return
  }
  if(key==='7-21'){
    await t.open('/cart')
    const saved=()=>p.locator('main .delivery-selector').filter({hasText:'122001'}).waitFor()
    await saved()
    await t.reload()
    await saved()
    t.check((await p.locator('main .delivery-selector').innerText()).includes('122001'),'Saved PIN used')
    await t.visible(p.getByText(/100[.]00/).first(),'Basket total including known fee')
    await t.open('/checkout')
    await amount(100)
    t.check((await p.locator('main address').first().innerText()).includes('122001'),'Same checkout PIN')
  }
  if(key==='3-19'){
    await t.open('/profile')
    await p.getByRole('button',{name:'Edit',exact:true}).click()
    await p.getByLabel('PIN code',{exact:true}).fill('122009')
    await p.locator('[aria-labelledby=profile-addresses]').getByRole('button',{name:'Save changes',exact:true}).click()
    await t.visible(p.getByText(/Address updated/),'Changed PIN saved')
    const before=quotes
    await t.open('/checkout')
    await t.visible(p.getByText(/unavailable|not available|not serviceable|cannot deliver|not supported/i).first(),'New PIN cannot deliver')
    t.check(!starts&&quotes>before&&state.writes===1&&await pay.isDisabled(),'Repriced, stale eligibility removed')
    return
  }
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
    if(key==='9-15')t.check(await phone.inputValue()===state.addresses[0].phone && !summary.includes('100 g') && summary.includes('75'),'Larger SKU and selected address only')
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
for(const [g,ns] of [[3,[1,19]],[7,[21,22,24,25]],[9,[1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,21,23,24]]]){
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
  await enterStaff(p,t)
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
for(const id of ['QA-02-024','QA-03-018','QA-24-002','QA-24-004','QA-24-015'])register(id,async(p,t)=>{
  const state=await fixture(p)
  await signIn(p,t,state)
  await t.open('/profile')
  await t.visible(p.getByText(/Fixture Street/).first(),'First profile loaded')
  if(id==='QA-03-018'||id==='QA-24-002'){
    if(id==='QA-24-002'){
      const order={id:52,orderNumber:'FICT52',orderDate:'2026-01-02',status:2,invoiceStatus:2,totalAmount:80,
        downloadableInvoiceId:33,items:[{productId:101,productName:'Alpha pack',quantity:2,unitPrice:40,lineTotal:80}]}
      await p.route('http://127.0.0.1:47832/api/Orders/52**',r=>{
        if(r.request().method()!=='GET'||!r.request().headers().authorization)return r.abort()
        if(r.request().url().endsWith('/cancellation'))return r.fulfill({json:{action:2,message:'Delivered',history:[]}})
        return r.request().url().endsWith('/invoice/pdf')?r.fulfill({contentType:'application/pdf',body:'%PDF-1.4\n% fixture 52\n%%EOF'}):r.fulfill({json:order})
      })
      await t.open('/order/52')
      await t.visible(p.getByRole('heading',{level:1,name:'Order #FICT52'}),'First order loaded')
      await t.visible(p.getByText('Download original invoice'),'Invoice available')
      const [file]=await Promise.all([p.waitForEvent('download'),p.getByText('Download original invoice').click()])
      t.check(file.suggestedFilename()==='FreshMooz-Invoice-33.pdf','First account invoice download requested')
    }
    await p.getByRole('button',{name:'Account: Hi, Fieldbook'}).click()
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
    if(id==='QA-24-002'){
      for(const [path,text] of [['/orders',/placed any orders yet/],['/cart',/Your cart is empty/]]){
        await t.open(path)
        await t.visible(p.getByRole('heading',{name:text}),'Empty second account '+path)
        t.check(!await p.getByText(/FICT52|Download original invoice|Fixture Street/).count(),'No first account details on '+path)
      }
    }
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
  await enterStaff(p,t)
  await t.open('/orders')
  await p.getByRole('button',{name:'Account: tester'}).click()
  await p.getByRole('button',{name:'Logout'}).click()
  await p.locator('form input[type=password]').waitFor()
  await t.open('/orders')
  await p.locator('form input[type=password]').waitFor()
  t.check(p.url()===staffOrigin+'/login'&&await p.evaluate(()=>!localStorage.auth_token&&!localStorage.auth_user),'Admin logout survives navigation')
},false,1280)
async function enterStaff(p,t){
  await t.open('/login')
  await hydrated(p,'form input')
  await p.evaluate(()=>{
    const payload=btoa(JSON.stringify({exp:Math.floor(Date.now()/1000)+180}))
    localStorage.auth_token='fixture.'+payload+'.invalid'
    localStorage.auth_user=JSON.stringify({id:'fiction',username:'tester',role:'Admin'})
  })
}

for(const id of ['QA-15-015','QA-15-018','QA-23-023','QA-23-024'])register(id,async(p,t)=>{
  const order={id:52,orderNumber:'FICT52',orderDate:'2026-01-02',totalAmount:80,amountPaid:80,status:4,invoiceStatus:2,
    clientName:'Fixture Buyer',shippingAddress:{name:'Fixture Recipient',addressLine1:'Fixture Park',postalCode:'122001'},
    items:[{productId:101,productName:'Alpha pack',quantity:2,unitPrice:40,lineTotal:80}]}
  const sheet={day:order.orderDate,lines:[1,2].map(n=>({id:50+n,orderNumber:'FICT'+(50+n),status:4,productId:101,name:'Alpha pack',pack:'250 g',quantity:n}))}
  let writes=0
  await p.route(staffOrigin+'/api/**',r=>{
    const path=new URL(r.request().url()).pathname.toLowerCase()
    if(r.request().method()!=='GET'){writes++;return r.abort()}
    return r.fulfill({json:path.endsWith('/packing')?sheet:path.endsWith('/operations')?{history:[],hold:null}:
      path.endsWith('/cancellation')?{action:2,history:[],message:'Fixture'}:path.endsWith('/orders/52')?order:[]})
  })
  await enterStaff(p,t)
  const onScreen=async item=>item.evaluate(el=>{
    const b=el.getBoundingClientRect()
    return b.left>=0&&b.right<=innerWidth+1&&b.width>0&&b.height>0
  })
  if(id==='QA-23-024'){
    await t.open('/orders')
    await p.getByText(/Daily preparation/).click()
    await p.getByRole('button',{name:'Show today'}).click()
    const rows=p.locator('details[open] li')
    await t.visible(rows.first(),'Packing sheet rendered')
    const text=await rows.allInnerTexts()
    t.check(text.length===3&&/250 g.*3$/.test(text[0])&&/FICT51.*1$/.test(text[1])&&/FICT52.*2$/.test(text[2]),'Pack total and both lines available')
    for(const row of await rows.all())t.check(await onScreen(row),'Row fits narrow viewport')
    t.check(await t.capture(p,'journey'),'Packing review image')
  }else{
    await t.open('/orders/52')
    const action=p.getByRole('button',{name:'Mark Dispatched',exact:true}).first()
    await t.visible(action,'Preparing order ready for dispatch')
    if(id==='QA-15-015'){
      for(const value of Object.values(order.shippingAddress))await t.visible(p.getByText(value,{exact:true}).first(),'Correct fictional destination')
    }else if(id==='QA-15-018'){
      await p.getByText('Record delivery booking').click()
      await p.locator('input[name=reference]').fill('DRAFT-ONLY')
      await t.reload()
      await t.visible(action,'Reloaded without booking')
      t.check(!await p.getByText(/Booking DRAFT-ONLY/).count()&&!await p.locator('input[name=reference]').inputValue(),'Draft not saved')
    }else{
      await action.scrollIntoViewIfNeeded()
      t.check(await onScreen(action)&&await action.isEnabled(),'Primary mobile action accessible')
      await action.click({trial:true})
      t.check(await t.capture(p,'journey'),'Mobile order image')
    }
  }
  t.check(!writes,'Viewing the order did not change it')
})

for(const id of ['QA-16-024','QA-17-004'])register(id,async(p,t)=>{
  const state=await fixture(p),late=id==='QA-16-024'
  let writes=0
  await p.route('http://127.0.0.1:47832/api/Orders/52**',r=>{
    if(r.request().method()!=='GET'){writes++;return r.abort()}
    return r.fulfill({json:r.request().url().endsWith('/cancellation')
      ?{action:late?2:0,message:late?'Already dispatched':'Eligible to cancel',history:[]}
      :{id:52,orderNumber:'FICT52',orderDate:'2026-01-02',status:late?5:1,invoiceStatus:2,totalAmount:80,items:[]}})
  })
  await signIn(p,t,state)
  await t.open('/order/52')
  const panel=p.locator('[aria-labelledby=order-cancellation]')
  await t.visible(panel.getByRole('status'),'Current cancellation decision')
  if(late){
    t.check(!await panel.getByRole('button',{name:/cancel/i}).count(),'Dispatch cutoff enforced by UI')
    await t.visible(p.locator('[aria-current=step]').filter({hasText:'Out for Delivery'}),'Dispatched timeline')
  }else{
    await panel.getByRole('button',{name:'Cancel Order'}).click()
    await panel.getByRole('button',{name:'Keep order'}).click()
    t.check(!await panel.locator('form').count(),'Dismiss returns to active order')
    await t.reload()
    await t.visible(p.locator('[aria-current=step]').filter({hasText:'Confirmed'}),'Active order retained')
  }
  t.check(!writes,'No cancellation request sent')
})
for(const id of ['QA-12-012','QA-13-010','QA-13-024'])register(id,async(p,t)=>{
  const photo='data:image/svg+xml,'+encodeURIComponent('<svg xmlns="http://www.w3.org/2000/svg" width="32" height="32"><circle cx="16" cy="16" r="12" fill="green"/></svg>')
  const pack={id:101,name:'Fixture pack',sku:'FICT101',type:3,unit:1,price:40,costPrice:20,quantity:2,gstRate:0,isActive:true,
    images:[{id:'fixture',url:photo,sortOrder:0,isPrimary:true}]}
  let writes=0
  await p.route(staffOrigin+'/api/**',r=>{
    if(r.request().method()!=='GET'){writes++;return r.abort()}
    return r.fulfill({json:r.request().url().endsWith('/Products/101')?pack:[]})
  })
  if(id==='QA-12-012')await p.clock.install()
  await enterStaff(p,t)
  const open=async()=>{
    await t.open('/products/101/edit')
    await p.waitForFunction(()=>document.querySelector('form input')?.value==='Fixture pack')
  }
  await open()
  if(id==='QA-13-024'){
    const image=p.getByAltText('Product image 1')
    await t.visible(image,'Preview loaded')
    let asked=false
    p.once('dialog',dialog=>{asked=dialog.type()==='confirm';return dialog.dismiss()})
    await p.getByRole('button',{name:'Remove image 1'}).click()
    t.check(asked&&await image.evaluate(el=>el.complete&&el.naturalWidth===32),'Original preview retained')
  }else{
    await p.locator('form input').first().fill('Draft value')
    if(id==='QA-12-012'){
      await p.clock.fastForward(185000)
      await p.locator('form input[type=password]').waitFor({state:'visible'})
      t.check(p.url()===staffOrigin+'/login','Staff must sign in again')
    }else{
      await p.getByRole('link',{name:'Back',exact:true}).click()
      await t.path('/products')
      await open()
    }
  }
  t.check(writes===0,'No changes accepted')
},false,1280)

register('QA-16-016',async(p,t)=>{
  const order={id:52,orderNumber:'FICT52',orderDate:'2026-01-02',status:5,invoiceStatus:2,totalAmount:80,items:[]}
  const history=[{id:1,kind:0,issue:0,next:0,note:'Earlier failed attempt',createdUtc:'2026-01-03T09:00:00Z',actorId:'fixture'}]
  let writes=0
  await p.route(staffOrigin+'/api/**',r=>{
    const path=new URL(r.request().url()).pathname.toLowerCase()
    if(r.request().method()!=='GET'){writes++;return r.abort()}
    return r.fulfill({json:path.endsWith('/operations')?{history,hold:'Contact customer'}:
      path.endsWith('/cancellation')?{action:2,history:[],message:'Fixture'}:path.endsWith('/orders/52')?order:[]})
  })
  await enterStaff(p,t)
  await t.open('/orders/52')
  const old=p.getByText('Earlier failed attempt',{exact:true})
  await t.visible(old,'Original issue')
  const panel=p.getByText('Record failed or delayed delivery')
  await panel.click()
  await p.getByLabel('Next step').selectOption('1')
  await p.locator('[name=schedule]').fill('2030-02-01T10:00')
  await panel.click()
  await t.reload()
  await t.visible(old,'Issue remains after abandoning draft')
  t.check(!writes&&await old.count()===1&&!await p.locator('input[name=schedule]').count(),'No reschedule persisted')
})

register('QA-23-017',async(p,t)=>{
  await t.open('/')
  const selector='.live-search input'
  const input=p.locator(selector)
  await t.visible(input,'Search always visible')
  await hydrated(p,selector)
  for(const dismissal of ['Escape','Close']){
    await input.fill('pa')
    await t.visible(p.getByRole('listbox'),'Suggestion panel opened')
    if(dismissal==='Escape')await input.press('Escape')
    else {
      await input.press('Tab')
      t.check(await p.getByRole('button',{name:'Close search'}).evaluate(b=>b===document.activeElement),'Keyboard reaches close')
      await p.keyboard.press('Enter')
    }
    await p.getByRole('listbox').waitFor({state:'hidden'})
    t.check(await input.evaluate(x=>x===document.activeElement),dismissal+' restores search focus')
    await input.fill('')
  }
},false,1440)
cases['QA-23-017'][0].push({width:390,height:844})
module.exports={cases,hosted}
