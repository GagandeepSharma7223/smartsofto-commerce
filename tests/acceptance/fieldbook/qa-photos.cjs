// Read-only hosted fm45-v1 check. Exercise all published images via Next, serially.
const assert = require('node:assert/strict')
const { browserTools, site, api, revision } = require('./pilot-config.cjs')
const { deployed, version } = require('./impact.cjs')

async function verify() {
  assert.equal(revision, deployed)
  assert.equal(version, 'fm45-v1')
  const { chromium, executablePath } = browserTools()
  const browser = await chromium.launch({executablePath,args:['--disable-quic','--disable-http2','--no-proxy-server']})
  try {
    const page = await browser.newPage({serviceWorkers:'block'})
    await page.route('**/*', route => {
      const request = route.request()
      const url = new URL(request.url())
      return request.method()==='GET' && (url.origin===site ||
        (url.origin===api && url.pathname==='/api/Products')) ? route.continue() : route.abort()
    })
    // A same-origin empty document keeps homepage preloads out of the serial sweep.
    await page.route(site+'/photo-check',r=>r.fulfill({contentType:'text/html',body:'<!doctype html><title>QA</title>'}))
    await page.goto(site+'/photo-check')
    const catalogue = await page.evaluate(async api => (await fetch(api+'/api/Products')).json(),api)
    const paths = new Set()
    for (const row of catalogue) {
      for (const path of JSON.stringify(row).match(/\/product-media\/[1-9]\d{0,9}\/[a-f0-9]{32}\.webp/g)||[]) {
        assert.ok(path.startsWith('/product-media/'+row.id+'/'))
        paths.add(path)
      }
    }
    assert.equal(paths.size,43)
    for (const path of paths) {
      const url = '/_next/image?url='+encodeURIComponent(path.replace('/product-media/','/qa-product-media/'))+'&w=256&q=75'
      const ok = await page.evaluate(async url=>{
        const res=await fetch(url,{redirect:'error',headers:{Accept:'image/webp,image/*'},signal:AbortSignal.timeout(30000)})
        if(!res.ok||!res.headers.get('content-type')?.startsWith('image/'))return 'HTTP '+res.status
        const img=new Image()
        img.src=URL.createObjectURL(await res.blob())
        try{
          await img.decode()
          return img.naturalWidth>0 && img.naturalHeight>0
        }finally{URL.revokeObjectURL(img.src)}
      },url)
      assert.equal(ok,true,'Product '+path.split('/')[2]+' image check: '+ok)
    }
    for(const path of ['/qa-product-media/1/file.jpg','/qa-product-media/1/'+'0'.repeat(32)+'.webp?url=invalid']){
      assert.equal((await page.request.get(site+path,{maxRedirects:0})).status(),404)
    }
    console.log(JSON.stringify({revision,version,decoded:paths.size,rejected:2}))
  } finally { await browser.close() }
}
verify().catch(error=>{ console.error(error.message); process.exitCode=1 })
