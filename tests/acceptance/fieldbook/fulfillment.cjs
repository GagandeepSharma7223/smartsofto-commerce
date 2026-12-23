// Private, short-lived identities from the disposable test host arrive over stdin.
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict')
const {browserTools,directory}=require('./pilot-config.cjs')
const {startFixture,stopChild}=require('./pilot-runner.cjs')
let phase='startup',lastError='',quoteInfo='',lastApi=''
async function place(page, origin, password, input) {
  const {hydrated,login}=require('./accounts.cjs')
  const email='journey@example.invalid'
  page.on('response',async r=>{
    if(r.url().endsWith('/api/Orders/price')&&r.ok()){
      const q=await r.json().catch(()=>null)
      if(q)quoteInfo=JSON.stringify([q.total,q.promotion?.applied,q.delivery?.canCheckout])
    }
  })
  const goto=route=>page.goto(origin+route,{waitUntil:'domcontentloaded'})
  const button=name=>page.getByRole('button',{name,exact:true})
  const fill=(id,value)=>page.locator('#'+id).fill(value)
  phase='registration'
  await goto('/register')
  await hydrated(page,'#register-email')
  for(const [key,value] of Object.entries({first:'Tester',email,password,'confirm-password':password}))
    await fill('register-'+key,value)
  await button('Create account').click()
  await page.waitForURL('**/verify-account?registered=sent')
  phase='verification sink'
  const field=page.locator('[autocomplete=one-time-code]')
  await field.waitFor()
  await field.fill((await input.next()).value)
  await button('Verify code').click()
  await page.getByRole('link',{name:'Continue',exact:true}).waitFor()
  phase='customer sign-in'
  await page.evaluate(()=>localStorage.clear())
  await goto('/login')
  await hydrated(page,'#login-email')
  await login(page,{password},email)
  await page.waitForURL('**/products')
  phase='browse and choose pack'
  await page.locator('.catalog-product-card__size').selectOption('2')
  await page.locator('.catalog-product-card__title-link[href="/product/2"]').click()
  await page.locator('fieldset a[href="/product/1"]').click()
  await page.locator('fieldset a[aria-current=page][href="/product/1"]').waitFor()
  await page.locator('#purchase').getByRole('button',{name:'Add to cart'}).click()
  await page.locator('#purchase a[href="/cart"]').click()
  phase='basket checkout'
  await page.locator('[aria-labelledby=cart-summary] a[href="/checkout"]').click()
  phase='delivery details'
  await page.locator('[aria-label="Address line 1"]').waitFor()
  await fill('checkout-name','Test Customer')
  for(const [key,value] of Object.entries({Label:'Office','Delivery phone':'9000000001','Address line 1':'Fixture block 12',City:'Gurugram',State:'Haryana','PIN code':'122001'}))
    await page.locator('input[aria-label="'+key+'"]').fill(value)
  await button('Save address').click()
  await page.waitForFunction(()=>document.querySelector('#checkout-phone')?.value==='9000000001')
  phase='apply coupon'
  await page.locator('[aria-label=Coupon] input').fill('SAVE')
  await button('Apply').click()
  await page.locator('[aria-label=Coupon]').getByText('Remove').waitFor()
  phase='check payable'
  await page.locator('[form=checkoutForm]:enabled').filter({hasText:/90/}).waitFor()
  phase='simulated checkout'
  const signature=require('node:crypto').createHmac('sha256','fixture').update('order_fixture9|pay_fixture9').digest('hex')
  await page.evaluate(signature=>{
    window.Razorpay=class {
      constructor(options){this.options=options}
      on(){}
      open(){
        const o=this.options
        if(o.key!=='rzp_test_fixture'||o.order_id!=='order_fixture9'||o.amount!==9000||o.currency!=='INR')throw Error('Invalid simulation')
        o.handler({razorpay_order_id:o.order_id,razorpay_payment_id:'pay_fixture9',razorpay_signature:signature})
      }
    }
  },signature)
  await page.locator('[form=checkoutForm]').click()
  await page.waitForURL('**/order/success?orderId=*')
  const id=Number(new URL(page.url()).searchParams.get('orderId'))
  assert(Number.isSafeInteger(id)&&id>0)
  phase='order history'
  await goto('/orders')
  await page.locator('main a[href="/order/'+id+'"]').first().click()
  await page.waitForURL('**/order/'+id)
  return id
}

async function afterDelivery(page){
  phase='invoice access'
  const [invoice]=await Promise.all([
    page.waitForResponse(r=>r.headers()['content-type']?.includes('application/pdf')),
    page.getByText('Download original invoice').click()
  ])
  assert.equal((await invoice.body()).subarray(0,5).toString(),'%PDF-')
  phase='linked support'
  await page.getByText('Get Help with This Order').click()
  const message='Fictional packaging question'
  await page.locator('main textarea').fill(message)
  await page.getByText('Submit request',{exact:true}).click()
  await page.getByText(message,{exact:true}).waitFor()
}

async function exercise(){
  const input=require('node:readline').createInterface({input:process.stdin})[Symbol.asyncIterator]()
  const {api,id:initial,buyer,staff,journey,password}=JSON.parse((await input.next()).value)
  let id=initial
  assert.match(api,/^http:\/\/127\.0\.0\.1:\d+$/)
  assert(Number.isSafeInteger(id))
  const scratch=fs.mkdtempSync(path.join(directory,'handoff-'))
  const fixtures=[]
  const failures=[]
  let browser
  try{
    const {chromium,executablePath}=browserTools()
    browser=await chromium.launch({executablePath,args:['--no-proxy-server','--disable-background-networking']})
    async function view(admin){
      const role=admin?'staff':'buyer'
      phase=role+' startup'
      const fixture=startFixture(path.join(scratch,role),new AbortController().signal,admin,journey?api:undefined)
      fixtures.push(fixture)
      await fixture.ready
      const origin='http://127.0.0.1:'+(admin?47834:47832)
      const page=await browser.newPage({serviceWorkers:'block',acceptDownloads:false})
      page.setDefaultTimeout(journey ? 45000 : 25000)
      await page.route('**/*',async r=>{
        try {
          const req=r.request(),url=new URL(req.url())
          if(url.origin!==origin)return r.abort()
          if(!url.pathname.startsWith('/api/'))return r.continue()
          if(!(journey?['GET','POST','PUT']:['GET','PUT']).includes(req.method()))return r.abort()
          const response=await r.fetch({url:api+url.pathname+url.search,maxRedirects:0})
          lastApi=req.method()+' '+url.pathname+' '+response.status()
          if(response.status()>=500)failures.push(response.status())
          if(response.status()>=400)lastError=req.method()+' '+url.pathname+' '+response.status()
          await r.fulfill({response})
        }catch(error){
          if(!page.isClosed())failures.push(error.name)
          await r.abort().catch(()=>{})
        }
      })
      if(journey){
        if(!admin){
          id=await place(page,origin,password,input)
          return page
        }
        phase='staff sign-in'
        await page.goto(origin+'/login')
        await require('./accounts.cjs').hydrated(page,'form input')
        await page.locator('form input').first().fill('staff')
        await page.locator('input[type=password]').fill(password)
        await page.locator('button[type=submit]').click()
        await page.waitForURL(u=>u.pathname!='/login')
      }else await page.addInitScript(({role,token,origin})=>{
        if(location.origin!==origin)return
        localStorage.auth_token=token
        localStorage.auth_user=JSON.stringify({id:role,username:role,role:role==='staff'?'Admin':'User'})
      },{role,token:admin?staff:buyer,origin})
      phase=role+' detail'
      await page.goto(origin+(admin?'/orders/':'/order/')+id,{waitUntil:'domcontentloaded'})
      return page
    }
    let customer
    if(journey)customer=await view(false)
    const owner=await view(true)
    const button=name=>owner.getByRole('button',{name,exact:true}).first()
    await button('Accept Order').waitFor()
    if(!journey)customer=await view(false)
    async function verify(label){
      phase='customer '+label
      await customer.reload({waitUntil:'domcontentloaded'})
      await customer.locator('[aria-current=step]').filter({hasText:label}).waitFor()
    }
    phase='accept'
    await button('Accept Order').click()
    await button('Mark Dispatched').waitFor()
    await verify('Preparing')
    phase='packing'
    const detail=owner.url()
    await owner.goto(new URL('/orders',detail).href,{waitUntil:'domcontentloaded'})
    await owner.getByText(/Daily preparation/).click()
    await button('Show today').click()
    const sheet=owner.locator('details[open]')
    const rows=sheet.locator('li')
    await rows.first().waitFor()
    const lines=await rows.allInnerTexts()
    phase='packing '+lines.length+' rows'
    assert.equal(lines.length,2) // One aggregate pick and its one order line.
    phase='packing labels'
    assert(lines.every(line=>/250 g.*1$/.test(line)))
    phase='packing status'
    assert(lines[1].includes('Preparing'))
    phase='empty sheet'
    await sheet.locator('input[type=date]').fill('2000-01-01')
    await button('Refresh sheet').click()
    await sheet.getByText('No eligible orders.').waitFor()
    assert.equal(await rows.count(),0)
    await owner.goto(detail,{waitUntil:'domcontentloaded'})
    phase='booking'
    await owner.getByText('Record delivery booking').click()
    await owner.locator('input[name=reference]').fill('LOCAL-HANDOFF')
    await button('Save booking').click()
    await owner.getByText(/Booking LOCAL-HANDOFF/).waitFor()
    phase='handover requirements'
    const method=owner.getByLabel('Delivery method',{exact:true})
    await method.selectOption('Staff')
    assert.equal(await owner.locator('input[name=name]').evaluate(el=>el.checkValidity()),false)
    await owner.locator('input[name=name]').fill('Fixture courier')
    assert.equal(await owner.locator('input[name=name]').evaluate(el=>el.checkValidity()),true)
    await method.selectOption('ThirdParty')
    assert.equal(await owner.locator('input[name=provider]').evaluate(el=>el.checkValidity()),false)
    await method.selectOption('Self')
    assert.equal(await owner.locator('input[name=name]').count(),0)
    await owner.locator('input[name=actualCost]').fill('0')
    phase='dispatch'
    await button('Mark Dispatched').click()
    await button('Mark Delivered').waitFor()
    await verify('Out for Delivery')
    phase='private handover'
    await button('Reassign / history').click()
    await owner.getByText(/Cost 0/).first().waitFor()
    assert.equal(await customer.getByText(/Cost 0/).count(),0)
    await button('Close history').click()
    phase='delivery'
    await button('Mark Delivered').click()
    await owner.getByText('Delivered',{exact:true}).first().waitFor()
    await verify('Delivered')
    phase='final staff read'
    await owner.reload({waitUntil:'domcontentloaded'})
    await owner.getByText('Delivered',{exact:true}).first().waitFor()
    assert.equal(await button('Mark Delivered').count(),0)
    if(journey)await afterDelivery(customer)
    phase='server responses'
    assert.deepEqual(failures,[])
  }finally{
    await browser?.close()
    for(const f of fixtures)await stopChild(f.child)
    fs.rmSync(scratch,{recursive:true,maxRetries:3})
  }
}
process.on('unhandledRejection',error=>{
  console.log(phase,'unhandled',error?.name,lastApi,error?.stack?.match(/fulfillment\.cjs:(\d+)/)?.[1])
  process.exitCode=1
})
exercise().catch(e=>{console.log(phase,e.name,lastError,lastApi,quoteInfo,e.stack?.match(/fulfillment\.cjs:(\d+)/)?.[1]);process.exitCode=1})
