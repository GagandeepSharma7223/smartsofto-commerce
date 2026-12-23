const fs = require('node:fs')
const path = require('node:path')
const net = require('node:net')
const assert = require('node:assert/strict')
const { randomUUID } = require('node:crypto')
const { fork, execFileSync } = require('node:child_process')
const config = require('./pilot-config.cjs')
const impact = require('./impact.cjs')
const { directory, site, api, fixture, pilot, byId, catalogueHash, version, suiteHash, registry: cases } = config
const runs = path.join(directory, 'runs')
const runId = /^\d{13}-[a-f0-9-]{36}$/
const publicApi = /^\/api\/(?:Products(?:\/[1-9]\d*)?|storefront\/categories|delivery\/serviceability)$/i
assert.deepEqual(Object.keys(cases), pilot)

class Blocked extends Error {}
class Assertion extends Error {}
const elapsed = (start) => Date.now() - start
const send = (value) => { if (process.connected) process.send(value) }

function readRuns() {
  if (!fs.existsSync(runs)) return []
  return fs.readdirSync(runs).filter(id => runId.test(id)).sort().reverse().map(id => {
    try {
      const run = JSON.parse(fs.readFileSync(path.join(runs, id, 'result.json'), 'utf8'))
      return run.id === id && run.schemaVersion === 1 ? run : null
    } catch { return null }
  }).filter(Boolean)
}

function compatible(run) { return run.catalogueHash === catalogueHash && run.version === version && run.environment === 'qa' }

function acquire() {
  fs.mkdirSync(runs, { recursive: true })
  const lease = net.createServer(socket => socket.destroy())
  return new Promise((resolve, reject) => {
    lease.once('error', () => reject(new Blocked('The pilot lock is occupied by another local run.')))
    lease.listen(47833, '127.0.0.1', () => resolve(lease))
  })
}

function safeError(error) {
  if (error instanceof Blocked || error instanceof Assertion) return error.message
  if (error?.name === 'TimeoutError') return 'Browser timed out waiting for the expected destination or rendered element.'
  const networkCode = /\bnet::(ERR_[A-Z0-9_]{1,70})\b/.exec(error?.message || '')
  if (networkCode) return 'Scoped browser request failed (' + networkCode[1] + ').'
  return 'Browser or fixture operation could not complete. Check local Chrome, access and fixture readiness.'
}

async function stopChild(child) {
  if (!child || child.exitCode !== null || child.signalCode) return
  const exited = new Promise(resolve => child.once('exit', resolve))
  if (child.connected) child.send('stop')
  let timer
  await Promise.race([exited, new Promise(resolve => { timer = setTimeout(() => { child.kill(); resolve() }, 4500) })])
  clearTimeout(timer)
  await exited
}

function startFixture(workspace, signal, staff=false, loopbackApi) {
  fs.mkdirSync(workspace, { recursive: true })
  const env = Object.fromEntries(['SystemRoot','WINDIR','PATH','Path','TEMP','TMP','USERPROFILE','LOCALAPPDATA','HOME'].filter(k => process.env[k]).map(k => [k, process.env[k]]))
  if (loopbackApi) {
    if (!/^http:\/\/127\.0\.0\.1:\d+$/.test(loopbackApi)) throw Error('Disposable API required')
    env.FIELDBOOK_API = loopbackApi
  }
  const pinned = path.join(config.repo, '.artifacts/readiness-audits/node-v24.24.0-win-x64/node.exe')
  const child = fork(path.join(__dirname, 'empty-catalogue.cjs'), [workspace,staff?'admin':'web'], { env, execPath: fs.existsSync(pinned) ? pinned : process.execPath, stdio: ['ignore','ignore','ignore','ipc'], windowsHide: true })
  const ready = new Promise((resolve, reject) => {
    const finish = (ok) => {
      clearTimeout(timer); signal.removeEventListener('abort', abort)
      if (ok) resolve(); else reject(new Blocked('The isolated empty-catalogue storefront did not start.'))
    }
    const abort = () => finish(false)
    const timer = setTimeout(abort, loopbackApi ? 120000 : 65000)
    signal.addEventListener('abort', abort, { once: true })
    child.once('message', m => finish(m.ready)); child.once('error', abort); child.once('exit', abort)
  })
  return { child, ready }
}

async function run(selection, signal) {
  const previous = readRuns()
  const recent = new Map()
  for (const run of previous.filter(compatible)) {
    for (const c of run.cases) {
      if (!recent.has(c.id) || recent.get(c.id) === 'skipped') recent.set(c.id, c.status)
    }
  }
  const ids = config.selectCases(selection, [...recent].filter(([, s]) => s === 'failed').map(([id]) => id))
  const incremental = selection.mode === 'affected'
  const hosted = key => incremental && impact.live(key)
  if (incremental && config.revision !== impact.deployed) throw new Blocked('Verify the reviewed QA deployment before affected execution.')
  const grocery = ids.some(hosted) ? impact.fixtures(directory) : null
  const lease = await acquire()
  const id = `${Date.now()}-${randomUUID()}`, started = Date.now(), output = path.join(runs, id), scratch = path.join(directory, 'fixture-' + id)
  let sourceRevision = 'unverified'
  try { sourceRevision = execFileSync('git', ['-c', 'safe.directory=' + config.repo.replaceAll('\\','/'), 'rev-parse', 'HEAD'], { cwd: config.repo, encoding: 'utf8', stdio: ['ignore','pipe','ignore'] }).trim() } catch {}
  const report = { schemaVersion: 1, id, version, catalogueHash, suiteHash, environment: 'qa', hostedRevision: config.revision, fixtureSourceRevision: sourceRevision,
    selection: selection.mode, runnerPid: process.pid, startedAt: new Date(started).toISOString(), completedAt: null, durationMs: 0, status: 'running', total: ids.length, current: null, cases: [] }
  if (incremental) {
    report.fixtureVersion = impact.version
    report.reasons = Object.fromEntries(ids.map(key=>[key,impact.plan[key]?.reason || 'Outstanding failure']))
    report.preserved = [...recent].filter(([key,status])=>!ids.includes(key)&&status==='passed').length
  }
  let browser, local, admin, stopCase
  const cancel = () => { stopCase?.(); void browser?.close().catch(() => {}) }
  signal.addEventListener('abort', cancel, { once: true })
  const persist = () => {
    report.durationMs = elapsed(started)
    fs.mkdirSync(output, { recursive: true })
    const temp = path.join(output, 'result.tmp')
    fs.writeFileSync(temp, JSON.stringify(report, null, 2))
    // Windows readers can hold a short sharing lock while the dashboard polls.
    for(let attempt=0;;attempt++){
      try { fs.renameSync(temp, path.join(output, 'result.json')); break }
      catch(error){
        if(process.platform!=='win32'||attempt>=5||!['EBUSY','EACCES','EPERM'].includes(error.code))throw error
        Atomics.wait(new Int32Array(new SharedArrayBuffer(4)),0,0,50*(attempt+1))
      }
    }
    send({ report })
  }
  try {
    persist()
    let browserError
    try {
      const { chromium, executablePath } = config.browserTools()
      browser = await chromium.launch({ executablePath, timeout: 15000, args: ['--no-proxy-server','--disable-quic','--disable-http2',
        '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE qa.freshmooz.com, EXCLUDE qa-api.smartsofto.com, EXCLUDE 127.0.0.1'] })
    } catch { browserError = 'Local Chrome or playwright-core is unavailable.' }
    const identity = require('./identity-checks.cjs')
    const checks = await identity.verify(ids.filter(key=>!hosted(key)), output, signal)
    for (const caseId of ids) {
      const number = Number(caseId.slice(-3))
      const privateView = !!require('./discovery.cjs').cases[caseId] && /^QA-(0[379]|24-002)/.test(caseId)
      const account = hosted(caseId) && impact.authenticated(caseId)
      const backend = !account && caseId.startsWith('QA-02') && identity.testFor(number)
      const backendOnly = backend && number >= 19
      const staff=/^QA-(1[235]-|16-016$|23-02[34]$)/.test(caseId)
      const entry = byId.get(caseId), isolated = !hosted(caseId) && !config.hosted.includes(caseId), origin = isolated ? (staff?'http://127.0.0.1:47834':fixture) : site
      const began = Date.now(), measurements = [], screenshots = [], attempts = []
      const result = { id: caseId, target: backendOnly ? 'SQLite / mock email' : !isolated ? 'hosted-qa' : entry.g === 1 ? 'local-empty-catalogue' : staff?'Local Admin / fixture API':'Local storefront / fixture API', revision: isolated ? sourceRevision : config.revision,
        timestamp: new Date(began).toISOString(), expected: entry.expected, status: 'passed', actual: 'All implemented assertions passed.', assertion: null, measurements, screenshots, attempts }
      result.execution = !isolated ? 'Hosted QA' : backend ? 'Local integration' : 'Mocked services'
      if (!isolated && config.revision === impact.deployed) result.fixtureVersion = impact.version
      result.authenticated = account
      result.browser = backendOnly ? null : browser?.version()
      result.pages = config.pages.filter(page=>page.ids.includes(caseId)).map(page=>page.step)
      report.current = caseId; persist()
      const note = value => { if (measurements.length < 24) measurements.push(String(value).slice(0, 1600)) }
      try {
        if (signal.aborted) throw new Blocked('Run stopped before this case.')
        if (browserError) throw new Blocked(browserError)
        if (backend) {
          note('SQLite / fake sender: ' + backend)
          if (!checks[backend]) throw new Blocked('Isolated identity test unavailable. Check SDK and restore.')
          if (checks[backend] === 'failed') {
            result.status = 'failed'
            result.assertion = backend
            result.actual = number === 8 ? 'Case-only registration did not preserve a single normalized identity. Inspect identity.trx.' : 'Identity regression failed. Inspect identity.trx.'
          }
        }
        if (staff && !admin) { admin=startFixture(path.join(scratch,'staff'),signal,true); await admin.ready }
        if (!staff && isolated && !backendOnly && !local) { local = startFixture(path.join(scratch,'customer'), signal); await local.ready }
        const [viewports, registered] = cases[caseId]
        const test = account ? require('./accounts.cjs').hostedAccount : registered
        const populated = config.shopping.includes(caseId)
        if (isolated && !backendOnly && !staff && populated !== !!local.populated) {
          await new Promise((resolve,reject)=>{
            const timer=setTimeout(()=>reject(new Blocked('Catalogue fixture unavailable')),5000)
            local.child.once('message',m=>{clearTimeout(timer); m.configured ? resolve() : reject(new Blocked('Fixture mismatch'))})
            local.child.send({populated})
          })
          local.populated=populated
        }
        const outcomes = []
        for (const viewport of backendOnly ? [] : viewports) {
          if (signal.aborted) throw new Blocked('Run stopped.')
          for (let retry = 0; retry <= 1; retry++) {
            const start = Date.now(), contexts = [], issues = []
            const close = () => { for (const c of contexts) void c.close().catch(() => {}) }
            stopCase = close
            let timer = setTimeout(close, isolated || account ? 85000 : caseId === 'QA-01-005' ? 100000 : 32000), page, lastCheck = 'Open scoped browser page', status = 'passed'
            const check = (ok, label, value) => {
              lastCheck = label
              if (value !== undefined) note(`${viewport.width}px ${label}: ${JSON.stringify(value)}`)
              if (!ok) throw new Assertion(label)
            }
            let loginSent = false
            const create = async () => {
              const context = await browser.newContext({ viewport, serviceWorkers: 'block', acceptDownloads: false })
              contexts.push(context)
              // Next development pages need the native local HMR connection to hydrate.
              if (typeof context.routeWebSocket === 'function') {
                const blocked = isolated ? /^(?!ws:\/\/127\.0\.0\.1:(?:47832|47834)\/_next\/hmr(?:\?|$))/ : '**/*'
                await context.routeWebSocket(blocked, ws => ws.close())
              }
              await context.route('**/*', async route => {
                const req = route.request(), url = new URL(req.url()), method = req.method()
                const staticGet = ['GET','HEAD'].includes(method)
                if (!isolated && url.origin === api && !url.search) {
                  const preflight = method === 'OPTIONS'
                  if (account && /^\/api\/(Orders|Clients\/(me|addresses)|customer\/contact-verification)$/i.test(url.pathname)
                      && (method === 'GET' || preflight)) return route.continue()
                  if (account && !loginSent && /^\/api\/auth\/customer\/login$/i.test(url.pathname)) {
                    if (preflight) return route.continue()
                    if (method === 'POST') { loginSent = true; return route.continue() }
                  }
                  if (hosted(caseId) && !account && url.pathname === '/api/Orders/price') {
                    if (preflight) return route.continue()
                    if (method === 'POST') {
                      try {
                        const body = req.postDataJSON()
                        if (Object.keys(body).join() === 'items' && Array.isArray(body.items) && body.items.length <= 2 &&
                            body.items.every(x=>grocery.packs.some(pack=>pack.id===x.productId) && Number.isInteger(x.quantity) && x.quantity>0 && x.quantity<=3))
                          return route.continue()
                      } catch { /* reject malformed quotes */ }
                    }
                  }
                }
                const allowed = url.origin === origin ? staticGet && (!url.pathname.startsWith('/api/') || (isolated && publicApi.test(url.pathname)))
                  : !isolated && url.origin === api && (staticGet && (publicApi.test(url.pathname) || /^\/(media|product-media)\//.test(url.pathname)) || method === 'OPTIONS' && publicApi.test(url.pathname))
                if (!allowed) return route.abort()
                // Chromium's resolver deny rule also applies to redirected connections.
                return route.continue()
              })
              const next = await context.newPage()
              next.setDefaultTimeout(isolated ? 15000 : 8500); next.setDefaultNavigationTimeout(isolated ? 65000 : 22000)
              next.on('pageerror', () => issues.push('Unexpected page script error'))
              next.on('response', response => { if (response.status() >= 500 && [origin, api].includes(new URL(response.url()).origin)) issues.push('QA or fixture returned HTTP ' + response.status()) })
              const capture = async (p, label) => {
                if (account || signal.aborted || new URL(p.url()).origin !== origin) return
                const name = `${caseId}-${viewport.width}-${retry}-${label}.png`
                  try { await p.screenshot({ path: path.join(output,name), timeout: 2500, animations: 'allow', maskColor: '#e3e8e3', mask: [p.locator('input, textarea, [contenteditable]')] }); screenshots.push(name); return true } catch { return false }
              }
              const responseOk = (r, allowed) => {
                if (r && [401,403].includes(r.status()) && !isolated) throw new Blocked('QA access is denied from this connection.')
                check(r && allowed.includes(r.status()) && new URL(next.url()).origin === origin, 'Expected scoped page response', r?.status())
              }
              const t = {
                g: hosted(caseId) && !account ? grocery : null, logout: account && number === 3,
                origin, check, note, capture, block: message => { lastCheck = 'Required scenario fixture'; throw new Blocked(message) },
                async open(route, allowed = [200]) { lastCheck = 'Navigate to ' + route; responseOk(await next.goto(new URL(route, origin).href, { waitUntil: 'domcontentloaded' }), allowed) },
                async reload(allowed = [200]) { lastCheck = 'Reload scoped storefront page'; responseOk(await next.reload({ waitUntil: 'domcontentloaded' }), allowed) },
                async path(route) { lastCheck = 'Destination is ' + route; const url = new URL(route, origin); await next.waitForURL(candidate => candidate.origin === origin && candidate.pathname === url.pathname && candidate.search === url.search && candidate.hash === url.hash) },
                async visible(locator, label) { lastCheck = label; await locator.waitFor({ state: 'visible' }) },
                async fresh(fn) { const other = await create(); try { await fn(other.page, other.t) } finally { await other.context.close().catch(() => {}) } }
              }
              return { page: next, t, context }
            }
            let issue
            try {
              const session = await create(); page = session.page
              await test(page, session.t)
              if (populated && !backendOnly) {
                note('Final path: '+new URL(page.url()).pathname)
                check(await session.t.capture(page,'journey'),'Visual evidence saved')
              }
              const overflow = await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)
              check(overflow <= 1, 'No horizontal overflow at the selected viewport', overflow)
              check(!issues.length, 'No unexpected browser errors or upstream 5xx responses', issues)
            } catch (error) {
              issue = signal.aborted ? { status: 'blocked', actual: 'Run stopped during execution.', assertion: lastCheck } :
                { status: error instanceof Blocked ? 'blocked' : 'failed', actual: safeError(error), assertion: lastCheck }
              status = issue.status
              if (!privateView && !account && page && !signal.aborted && new URL(page.url()).origin === origin) {
                const name = `${caseId}-${viewport.width}-${retry}-failure.png`
                try { await page.screenshot({ path: path.join(output, name), timeout: 2500, maskColor: '#e3e8e3', mask: [page.locator('input, textarea, [contenteditable]')] }); screenshots.push(name) } catch {}
              }
              const retryable = !incremental && selection.mode!=='discovery' && !signal.aborted && !isolated && !(error instanceof Assertion || error instanceof Blocked) && retry === 0
              if (!retryable) outcomes.push(issue)
            } finally {
              // Limit route metadata to public paths. Never include query strings, tokens or form values.
              const route = page && populated ? new URL(page.url()).pathname : undefined
              attempts.push({ viewport, route, retry, status, durationMs: elapsed(start), assertion: issue?.assertion || null, actual: issue?.actual || 'Assertions passed' })
              clearTimeout(timer); stopCase = null
              for (const context of contexts) await context.close().catch(() => {})
            }
            if (!issue || outcomes.includes(issue)) break
          }
        }
        const issue = outcomes.find(o => o.status === 'failed') || outcomes[0]
        if (issue) Object.assign(result, issue)
        if (result.status === 'failed') {
          result.classification = caseId === 'QA-02-008' && checks[backend] === 'failed' ? 'Identity defect candidate · P1' : 'Needs investigation'
        }
      } catch (error) { result.status = signal.aborted && !attempts.length ? 'skipped' : 'blocked'; result.actual = safeError(error) }
      result.durationMs = elapsed(began); report.cases.push(result); persist()
    }
    report.status = signal.aborted ? 'stopped' : 'complete'
  } finally {
    signal.removeEventListener('abort', cancel)
    try {
      if (admin) await stopChild(admin.child)
      if (local) await stopChild(local.child)
      if (browser) await browser.close().catch(() => {})
      fs.rmSync(scratch, { recursive: true, force: true, maxRetries: 2 })
      if (report.status === 'running') report.status = 'interrupted'
      report.current = null; report.completedAt = new Date().toISOString(); persist()
    } finally { lease.close() }
  }
  return report
}

if (require.main === module) {
  const controller = new AbortController()
  for (const event of ['SIGINT','SIGTERM','disconnect']) process.on(event, () => controller.abort())
  const deadline = setTimeout(() => controller.abort(), 45 * 60 * 1000)
  const execute = async selection => {
    try {
      const result = await run(selection, controller.signal)
      if (!process.send) console.log(JSON.stringify({ id: result.id, status: result.status, counts: result.cases.reduce((v,c) => ({ ...v, [c.status]: (v[c.status] || 0)+1 }), {}) }))
      process.exitCode = result.status === 'complete' && result.cases.every(c => c.status === 'passed') ? 0 : 1
    } catch (error) { send({ error: safeError(error) }); if (!process.send) console.error(safeError(error)); process.exitCode = 2 }
    finally { clearTimeout(deadline); if (process.connected) process.disconnect() }
  }
  if (process.send) {
    let started = false
    process.on('message', message => {
      if (message === 'stop') controller.abort()
      else if (!started) { started = true; void execute(message) }
    })
  } else {
    const [mode = 'smoke', value] = process.argv.slice(2)
    void execute({ mode, ...(['affected','discovery'].includes(mode)&&value?{ids:value.split(',')}:{}), environment: 'qa', ...(mode === 'case' ? { id: value } : ['module','page','page-failed'].includes(mode) ? { module: Number(value) } : {}) })
  }
}

module.exports = { readRuns, compatible, runs, runId, startFixture, stopChild }
