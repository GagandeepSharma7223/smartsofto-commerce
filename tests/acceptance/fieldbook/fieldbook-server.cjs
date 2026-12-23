const fs = require('node:fs')
const path = require('node:path')
const http = require('node:http')
const { fork, spawn } = require('node:child_process')
const { createHash, randomBytes, timingSafeEqual } = require('node:crypto')
const { catalogue, catalogueHash, coverage, pilot, smoke, revision, version, selectCases } = require('./pilot-config.cjs')
const { readRuns, compatible, runs, runId } = require('./pilot-runner.cjs')

const queue = require('./coverage.cjs')
const impact = require('./impact.cjs')
// Compatibility exceptions in impact.cjs only apply to this reviewed implementation.
// Reviewed increments only added independent cases. Reject evidence from the
// old quote stub, pre-fix address response and order-list selectors.
const discoveryHistory=new Map([
  ['d895cb70fbeca1611b2ee02de9102f1d5473d58b92f9a27661fb48bcb96d8935',null],
  ['c5b85e7430f57c03674247955fb399e70ce65edc859024da1544d2aaa0c47db5',/^QA-09-015$/],
  ['72691063dc9b9006711b1cfb88ef9c07ce4f4bfdcd3e6012f12c139fed367194',/^FM-JY-041$/],
  ['d345cf73af1a1c336ce33604273823939040b22d7e99f52799ae39b12f0c8bc3',null],
  ['bfb6dfb55457c89f167734b760d13dee4fa21b7fa675438860c82fced4b3a18b',/^QA-09-015$/],
  ['3b1470b298d53cc8c5266ed1f6ad9a45ad925491ee5d1101874876bac02eea8d',null],
  ['f9c90636ac99c7568532b755785a3706d6427eb596e35a0113cf8701c0247118',/^QA-01-007$/],
  ['6607a7cc942380b8d0d9fdc420a5072fc2ef1dd986dc2393322454dd59d44d06',/^(QA-07-021|QA-23-017|FM-JY-004)$/],
  ['9f01c4b75ba2d08ea673ba7f96fff3202aeac44a72ae25c7fbc0b674d00e106b',null],
  ['c387f14ef78f0fd9bb573ec08a86662f3474383cb91a69c96411ff5128bb17cf',null],
  ['3dd7facf76e5ab2290f9924461354817dd7b66f8ae1feacb3daef2e89f12f57a',/^QA-23-017$/],
  ['eacc0bc05df0ac373fba75166efba0d176331dce972fe1fa6cdf31c92d13dc81',null],
  ['bb249e08801f361d05b9036d0849a25a09266592f217ef6cdf9829c6f6a4f2b6',/^QA-24-002$/],
  ['8b800077f7b375330b9cddf1adccd6792ca61fb63e8aeb98a72271d53b9eb228',null],
  ['23afbb3d3d6bcb61e44063b2795797f519ce4ebe9dd21eb15fe2bdd279d98bf3',/^QA-09-(003|017)$/],
  ['6087efd13779d07e0141b0c1fdc61b781aa95bc19094f8e199c4e45fb4002830',null],
  ['5c30c067d66c99ac8ad5228c28407baecb75ed3c8f9c83eb6b36260d685b1c18',/^QA-(03-014|11-)/],
  ['3ffb573c40f46951992aa922796929d31d811ffcedad304983f1ce76b0d2c459',null],
  ['7143e848bf59131677404ae45e9d55831781bf0b6d50c904c6de660d78d706c9',/^QA-(03-018|24-015)$/],
  ['85b09bd6f5288c7959631d65ec78c30b3824bcebf7cd50e2828978c37b00d677',null],
  ['3c2b3381914e285c76205724de06d76042dec04c487640b362e80c585bdab254',/^QA-(07-021|09-021)$/],
  ['3e6de85f6fe918113f2182646c91f55b6a7e466c3ea2569aec9def786b503c07',null],
  ['481ba4f4c0bb8faa3fe4afa86f47b3c960e2bb46c9ff8ae8e3755af3e7139ceb',null],
  ['d600cbd1afaf1d84350fcc0e6be7447f94aef2baae3327cade606bbfbe37935d',/^QA-(12-012|23-017)$/],
  ['4ca6a2298129efbae743eb6381e9293e14adec1b19476fddf818af9bfbee517a',/^QA-23-017$/],
  ['6fd8f6490e86d7c073bfca19a8935e6063e99dfe6ad58119fd5bf5f01b79fc1f',/^QA-12-002$/],
  ['abb16527cf31ee0e7631b7401cd29424233e2a4b1e15f2a1d0e611c3d332984e',/^QA-11-/]
])
const reviewedSuite = '567a39b66a76b855989c8f89817fdaa8cf9b0db2f02fbebffbc0251e11ad3496'
const { suiteHash } = require('./pilot-config.cjs')
const port = 47831
const host = `127.0.0.1:${port}`
const origin = `http://${host}`
const nonce = randomBytes(24).toString('hex')
const identity = 'FreshMooz-QA-fieldbook-v1'
const open = process.argv.includes('--open')
let worker = null, message = '', active = null
const encoded = JSON.stringify({ groups: catalogue.modules, cases: catalogue.cases }).replace(/</g, '\\u003c')
const definitions = `const fieldbook=${encoded};\nconst groups=fieldbook.groups,cases=fieldbook.cases,$=id=>document.getElementById(id),esc=v=>String(v??'').replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('>','&gt;').replaceAll('"','&quot;');\nconst modes=['Manual','Sandbox','Mock','Sign-off','Provider'],states=['Untested','In progress','Passed','Failed','Blocked','Retest','N/A'],bg=['#eef1ef','#e0ecff','#ddf4e8','#ffe3df','#fff0cc','#ece4fc','#eceeed'],ink=['#576960','#295ba4','#176343','#aa342e','#805511','#6542a0','#536260'],key='freshmooz-fieldbook-v1';\n`
const scripts = ['status.js','journey.js','automation.js']
function dashboard(){
  const read = file => fs.readFileSync(path.join(__dirname,file),'utf8')
  const html = read('FreshMooz-QA.html')
  const start = html.indexOf('const raw='), end = html.indexOf('const path=[',start)
  if(start<0 || end<start) throw Error('Standalone fieldbook markup changed.')
  const hash = createHash('sha256').update(html)
  for(const script of scripts) hash.update(read(script))
  const build = hash.digest('hex').slice(0,16)
  const served = (html.slice(0,start)+definitions+html.slice(end))
    .replace(/src="(automation|status|journey)\.js"/g,'src="$1.js?v='+build+'"')
  return {build,served}
}

function json(res, status, value) { res.writeHead(status, { 'Content-Type': 'application/json; charset=utf-8' }).end(JSON.stringify(value)) }
function live(report) {
  if (report.status !== 'running') return false
  if (!Number.isSafeInteger(report.runnerPid) || report.runnerPid < 1 || Date.now() - Date.parse(report.startedAt) > 46 * 60 * 1000) return false
  try { process.kill(report.runnerPid, 0); return true } catch { return false }
}
function summarize() {
  const latest = {}, history = {}, regressions = []
  const reports = readRuns()
  // An expired run authorization does not erase evidence for the last tested release.
  const tested = reports.find(r=>compatible(r)&&r.cases.some(c=>c.target==='hosted-qa'&&c.revision===r.hostedRevision&&c.status!=='skipped'))?.hostedRevision
  const evidenceRevision = revision==='unverified' ? tested || revision : revision
  for (const report of reports) {
    const currentSuite = compatible(report)
    let findings = {}
    try {
      const file = path.join(runs,report.id,'findings.json')
      if (fs.realpathSync(file) === file) findings = JSON.parse(fs.readFileSync(file,'utf8'))
    } catch { /* Optional local investigation notes. */ }
    for (const c of report.cases) {
      const record = { ...c, runId: report.id, environment: report.environment, suiteHash: report.suiteHash, currentSuite }
      const check = queue[c.id]
      // A newly approved criterion cannot upgrade a historical partial result.
      record.partial = !!check?.partial || !!c.partial
      const compatibleBrowser = discoveryHistory.has(report.suiteHash) &&
        !discoveryHistory.get(report.suiteHash)?.test(c.id)
      record.stale = !currentSuite || (report.selection==='integration'
        ? check?.method!==c.assertion || !!c.partial && !!check?.complete ||
          (check?.also||[]).some(name=>!c.assertions?.includes(name))
        : impact.stale(record,evidenceRevision,compatibleBrowser ? report.suiteHash :
          require('./discovery.cjs').cases[c.id] || report.suiteHash===suiteHash ? suiteHash : reviewedSuite))
      if (c.id==='QA-13-006' && c.status==='failed' && c.assertion==='RazorpayCheckoutTests.FieldbookSkuUniqueness')
        record.classification='P2 \u00b7 FM-SKU-001 / Two stock records with the same SKU under one tenant'
      if (c.id==='QA-13-009' && c.status==='failed' && c.assertion==='RazorpayCheckoutTests.FieldbookPricePrecision')
        record.classification='P2 \u00b7 FM-PRICE-001 / Accepted price changed at persistence'
      if (c.id==='QA-23-017' && c.status==='failed' && c.assertion==='Focus restored to search launcher')
        record.classification='P3 \u00b7 FM-SEARCH-001 / Keyboard focus lost after closing search'
      if (typeof findings?.[c.id] === 'string') record.classification = findings[c.id].slice(0,500)
      ;(history[c.id] ||= []).push(record)
      if (currentSuite && (!latest[c.id] || latest[c.id].status === 'skipped' && c.status !== 'skipped')) latest[c.id] = record
    }
  }
  for (const [id, list] of Object.entries(history)) {
    const [now, ...previous] = list.filter(c => c.currentSuite && c.status !== 'skipped')
    if (!now) continue
    const comparable = previous.find(c => c.target === now.target && c.suiteHash === now.suiteHash && c.revision !== 'unverified' && ['passed','failed'].includes(c.status))
    if (now.status === 'failed' && now.revision !== 'unverified' && comparable?.status === 'passed') regressions.push(id)
  }
  return { evidenceRevision, latest, history, regressions, reports, running: active || reports.find(live) || null }
}
const phase7Root=path.join(require('./pilot-config.cjs').directory,'phase7')
const phase9Root=path.join(require('./pilot-config.cjs').directory,'phase9')
const finalScreens=['landing-360','landing-390','landing-768','landing-1280','landing-1440','grid-1280','browse-390','browse-1440','pack-390','pack-1440','basket-390','basket-1440','cart-final-390','cart-final-1440','owner-390','owner-1280']
const phase8Root=path.join(require('./pilot-config.cjs').directory,'phase8')
const shoppingScreens=['before','home','delivery','search','card','cart'].flatMap(name=>[1440,390].map(w=>name+'-'+w)).concat(['home-1280','home-768','home-360'])
const screens=['home','categories','shop','product','cart','creation','generated','editing','support','dispatch','preview']
function screenFile(name){
  const root = finalScreens.includes(name)?phase9Root:screens.includes(name)?phase7Root:shoppingScreens.includes(name)?phase8Root:null
  if(!root)return
  const file=path.join(root,name+'.png')
  try{if(fs.realpathSync(file)===file&&fs.lstatSync(file).isFile())return file}catch{}
}
function acceptance(revision){
  if(revision!==impact.deployed)return null
  const file=path.join(phase7Root,'acceptance.json')
  try{
    if(fs.realpathSync(file)!==file)return null
    const proof=JSON.parse(fs.readFileSync(file,'utf8'))
    if(proof.revision===impact.phase7&&proof.fixture===impact.version&&Number.isFinite(Date.parse(proof.checkedAt))){
      return {revision:proof.revision,frontendRevision:revision,finalScreens:finalScreens.filter(screenFile),shoppingRevision:impact.phase8,shoppingScreens:shoppingScreens.filter(screenFile),checkedAt:proof.checkedAt,photos:proof.decoded===43,products:proof.catalogueVerified===true,
        screens:screens.filter(screenFile)}
    }
  }catch{}
  return null
}
function metadata() {
  const state = summarize()
  const { pages, extras }=require('./pilot-config.cjs')
  const environments = {}
  for (const [id,list] of Object.entries(state.history)) {
    for (const item of list) {
      if (!item.currentSuite || item.status==='skipped') continue
      const key = item.execution || (item.target==='hosted-qa'?'Hosted QA':'Unclassified')
      ;(environments[id] ||= {})[key] ||= item
    }
  }
  const failed = Object.values(state.latest).filter(c=>c.status==='failed').map(c=>c.id)
  const affected = impact.selection(pilot,failed).map(id=>({
    missing: impact.live(id) && (environments[id]?.['Hosted QA']?.status!=='passed'||environments[id]?.['Hosted QA']?.stale),
    id, ...impact.plan[id], reason:impact.plan[id]?.reason || 'Outstanding failure', failed:failed.includes(id)
  }))
  return { build:dashboard().build, evidenceRevision:state.evidenceRevision, pages, extras, identity, nonce, environment: 'Hosted QA + isolated local fixtures', revision, catalogueHash, version, pilot, smoke,
    acceptance:acceptance(state.evidenceRevision), environments, affected, fixtureVersion:impact.version, reviewed:revision===impact.deployed,
    coverage:queue,
    modules: [...new Set(catalogue.cases.filter(c => pilot.includes(c.id)).map(c => c.g))],
    latest: state.latest, history: state.history, regressions: state.regressions, running: state.running,
    canStop: !!worker, message, reports: state.reports.map(({ id, selection, reasons, preserved, completedAt, startedAt, durationMs, status, total, cases }) =>
      ({ id, selection, reasons, preserved, partial: cases.filter(c=>queue[c.id]?.partial && c.status==='passed').length, passed: cases.filter(c=>!queue[c.id]?.partial && c.status==='passed').length, failed: cases.filter(c=>c.status==='failed').length, completedAt, startedAt, durationMs, status: status === 'running' && state.running?.id !== id ? 'interrupted' : status, total, completed: cases.length })) }
}

async function readJson(req) {
  if (req.headers['content-type'] !== 'application/json' || Number(req.headers['content-length'] || 0) > 2048) throw Error('Invalid request body.')
  const chunks = []; let bytes = 0
  for await (const chunk of req) { bytes += chunk.length; if (bytes > 2048) throw Error('Invalid request body.'); chunks.push(chunk) }
  return JSON.parse(Buffer.concat(chunks).toString('utf8'))
}
function start(selection) {
  active = { status: 'starting', cases: [] }; message = ''
  const child = fork(path.join(__dirname, 'pilot-runner.cjs'), [], { stdio: ['ignore', 'ignore', 'ignore', 'ipc'], windowsHide: true })
  worker = child
  child.on('message', value => { if (value.report) active = value.report; if (value.error) message = value.error })
  child.once('error', () => { worker = null; active = null; message = 'Local runner could not start.' })
  child.once('exit', () => {
    if (active && ['starting','running'].includes(active.status) && !message) message = 'Run interrupted. Completed case records are preserved.'
    worker = null; active = null
  })
  child.send(selection)
}

const server = http.createServer(async (req, res) => {
  res.setHeader('Cache-Control', 'no-store')
  res.setHeader('X-Content-Type-Options', 'nosniff')
  res.setHeader('Cross-Origin-Resource-Policy', 'same-origin')
  res.setHeader('Referrer-Policy', 'no-referrer')
  res.setHeader('Content-Security-Policy', "default-src 'none'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'")
  if (req.headers.host !== host || !['127.0.0.1','::ffff:127.0.0.1'].includes(req.socket.remoteAddress) || (req.headers.origin && req.headers.origin !== origin)) return json(res,403,{error:'Loopback dashboard only.'})
  if (req.method === 'POST') {
    const token = Buffer.from(String(req.headers['x-fieldbook-token'] || ''))
    if (req.headers.origin !== origin || token.length !== nonce.length || !timingSafeEqual(token,Buffer.from(nonce))) return json(res,403,{error:'Dashboard request could not be verified.'})
    if (req.url === '/api/run') {
      if (worker || summarize().running) return json(res,409,{error:'A pilot run is already active.'})
      try {
        const selection = await readJson(req)
        if (worker || summarize().running) return json(res,409,{error:'A pilot run is already active.'})
        const failed = Object.values(summarize().latest).filter(c => c.status === 'failed').map(c => c.id)
        if(selection.mode==='affected' && revision!==impact.deployed) throw Error('Verify deployed revision first')
        selectCases(selection, failed); start(selection)
        return json(res,202,{ok:true})
      } catch { return json(res,400,{error:'Choose an implemented QA case or suite.'}) }
    }
    if (req.url === '/api/stop') {
      if (!worker?.connected) return json(res,409,{error:'No dashboard-owned run to stop.'})
      worker.send('stop'); return json(res,202,{ok:true})
    }
    return json(res,404,{error:'Unsupported action.'})
  }
  if (req.method !== 'GET') return json(res,405,{error:'Unsupported method.'})
  if (req.url === '/api/identity') return json(res,200,{identity})
  if (req.url === '/api/state') return json(res,200,metadata())
  if (req.url === '/' || req.url === '/FreshMooz-QA.html') return res.writeHead(200,{'Content-Type':'text/html; charset=utf-8'}).end(dashboard().served)
  const asset = req.url.match(/^\/(automation|status|journey)\.js(?:\?v=[a-f0-9]{16})?$/)
  if (asset) return res.writeHead(200,{'Content-Type':'text/javascript; charset=utf-8'}).end(fs.readFileSync(path.join(__dirname,asset[1]+'.js')))
  if(req.url.startsWith('/phase9/') || req.url.startsWith('/phase7/') || req.url.startsWith('/phase8/')){
    const file=screenFile(req.url.slice(8))
    if(file)return res.writeHead(200,{'Content-Type':'image/png'}).end(fs.readFileSync(file))
  }
  const match = /^\/evidence\/([^/]+)\/((?:QA-\d{2}|FM-JY)-\d{3}-\d+-\d+-(?:review|journey|failure|fixture-empty|quality-(?:home|shop|product|repeat))\.png)$/.exec(req.url)
  if (match && runId.test(match[1])) {
    try {
      const file = path.join(runs,match[1],match[2])
      if (fs.realpathSync(file) === file && fs.lstatSync(file).isFile()) return res.writeHead(200,{'Content-Type':'image/png'}).end(fs.readFileSync(file))
    } catch {}
  }
  return json(res,404,{error:'Not found.'})
})

function launchBrowser() {
  if (process.platform === 'win32') spawn('rundll32.exe', ['url.dll,FileProtocolHandler', origin + '/FreshMooz-QA.html'], { detached: true, stdio:'ignore', windowsHide:true }).unref()
}
server.requestTimeout = 12000
server.headersTimeout = 10000
server.on('error', error => {
  if (error.code !== 'EADDRINUSE' || !open) { console.error('Could not open loopback fieldbook port.'); process.exitCode = 1; return }
  const req = http.get(origin + '/api/identity', { timeout: 2000 }, res => {
    let body = ''; res.on('data', c => { if (body.length < 180) body += c }); res.on('end', () => { if (body === JSON.stringify({identity})) launchBrowser() })
  })
  req.on('timeout', () => req.destroy()); req.on('error', () => { process.exitCode = 1 })
})
server.listen(port, '127.0.0.1', () => { console.log(origin + '/FreshMooz-QA.html'); if (open) launchBrowser() })
for (const name of ['SIGTERM', 'SIGINT']) process.on(name, () => {
  if (worker?.connected) worker.send('stop')
  server.close()
})
