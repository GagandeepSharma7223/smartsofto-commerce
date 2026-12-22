// Run against an already launched local fieldbook. All manual state lives in a disposable context.
const assert = require('node:assert/strict')
const { test } = require('node:test')
const { browserTools, pilot, catalogue } = require('./pilot-config.cjs')
const base = 'http://127.0.0.1:47831'

test('manual and automated outcomes are independent across dashboard views and restores', async () => {
  const { chromium, executablePath } = browserTools()
  const browser = await chromium.launch({ executablePath })
  try {
    const page = await browser.newPage({ acceptDownloads: true })
    const snapshot = await fetch(base+'/api/state').then(r=>r.json())
    assert.deepEqual(snapshot.pilot,pilot)
    const pass = catalogue.cases.find(c=>snapshot.latest[c.id]?.status === 'passed')
    assert.ok(pass, 'Requires at least one saved passing result')
    await page.route(base+'/api/state',route=>route.fulfill({json:snapshot}))
    await page.goto(base+'/FreshMooz-QA.html')
    await page.locator('#automation').waitFor()
    assert.equal(await page.evaluate(()=>new Set(cases.map(c=>c.id)).size),610)
    assert.equal(await page.evaluate(()=>groups.length),26)
    await page.locator('#impact-summary').click()
    assert.equal(await page.locator('#impact-preview li').count(),snapshot.affected.length)
    await page.selectOption('#impact-scope','account')
    assert.equal(await page.locator('#impact-preview li').count(),2)
    await page.locator('#impact-preview input').first().uncheck()
    assert.equal(await page.locator('[data-run=affected]').textContent(),'Run Affected Tests (1)')
    await page.locator('#impact-summary').click()
    await page.selectOption('#environment-filter','Hosted QA')
    assert.equal(await page.evaluate(()=>cases.filter(c=>fieldbookFilter(c)).length),
      catalogue.cases.filter(c=>snapshot.environments[c.id]?.['Hosted QA']).length)
    await page.selectOption('#environment-filter','')
    assert.match(await page.locator('#incremental-summary').textContent(),/Latest incremental.*Last complete regression/)
    const status = () => page.evaluate(n=>s(n),pass.n)
    assert.equal(await status(),2)
    await page.selectOption('#result-view','manual')
    assert.equal(await status(),0)
    const restore = value => page.locator('#restore').setInputFiles({
      name:'fixture.json', mimeType:'application/json', buffer:Buffer.from(JSON.stringify(value))
    })
    page.once('dialog',dialog=>dialog.accept())
    const download = page.waitForEvent('download')
    const record = { n:pass.n, s:3, note:'Fictional failure' }
    await restore({v:1,run:{},records:{[pass.n]:record},history:[record]})
    await download
    assert.equal(await status(),3)
    await page.selectOption('#result-view','auto')
    assert.equal(await status(),2)
    await page.selectOption('#result-view','all')
    assert.equal(await status(),3)
    await page.getByRole('button',{name:/^Issues/}).click()
    assert.equal(await page.locator('button.case').filter({hasText:pass.id}).count(),1)
    await page.reload()
    await page.locator('#automation').waitFor()
    assert.equal(await status(),3)
    assert.equal(await page.evaluate(n=>rec(n).note,pass.n),record.note)
    assert.ok(await page.getByRole('button',{name:'Run Full Regression ('+pilot.length+')'}).count())
  } finally { await browser.close() }
})

test('runner rejects foreign origin and missing token', async () => {
  for (const origin of [base,'https://example.invalid']) {
    const response = await fetch(base+'/api/run',{ method:'POST', headers:{ Origin:origin,'Content-Type':'application/json' }, body:'{}' })
    assert.equal(response.status,403)
  }
})
