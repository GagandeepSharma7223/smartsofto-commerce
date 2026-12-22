// Private, short-lived identities from the disposable test host arrive over stdin.
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict')
const {browserTools,directory}=require('./pilot-config.cjs')
const {startFixture,stopChild}=require('./pilot-runner.cjs')
let phase='startup'
async function exercise(){
  const {api,id,buyer,staff}=JSON.parse(fs.readFileSync(0,'utf8'))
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
      const fixture=startFixture(path.join(scratch,role),new AbortController().signal,admin)
      fixtures.push(fixture)
      await fixture.ready
      const origin='http://127.0.0.1:'+(admin?47834:47832)
      const page=await browser.newPage({serviceWorkers:'block',acceptDownloads:false})
      page.setDefaultTimeout(25000)
      await page.route('**/*',async r=>{
        const req=r.request(),url=new URL(req.url())
        if(url.origin!==origin)return r.abort()
        if(!url.pathname.startsWith('/api/'))return r.continue()
        if(!['GET','PUT'].includes(req.method()))return r.abort()
        const response=await r.fetch({url:api+url.pathname+url.search,maxRedirects:0})
        if(response.status()>=500)failures.push(response.status())
        await r.fulfill({response})
      })
      await page.addInitScript(({role,token,origin})=>{
        if(location.origin!==origin)return
        localStorage.auth_token=token
        localStorage.auth_user=JSON.stringify({id:role,username:role,role:role==='staff'?'Admin':'User'})
      },{role,token:admin?staff:buyer,origin})
      phase=role+' detail'
      await page.goto(origin+(admin?'/orders/':'/order/')+id,{waitUntil:'domcontentloaded'})
      return page
    }
    const owner=await view(true)
    const button=name=>owner.getByRole('button',{name,exact:true}).first()
    await button('Accept Order').waitFor()
    const customer=await view(false)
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
    assert.equal(lines.length,2)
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
    phase='server responses'
    assert.deepEqual(failures,[])
  }finally{
    await browser?.close()
    for(const f of fixtures)await stopChild(f.child)
    fs.rmSync(scratch,{recursive:true,maxRetries:3})
  }
}
exercise().catch(e=>{console.log(phase,e.name);process.exitCode=1})
