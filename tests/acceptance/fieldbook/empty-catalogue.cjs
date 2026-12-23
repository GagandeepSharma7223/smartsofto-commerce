const http = require('node:http')
const fs = require('node:fs')
const path = require('node:path')
const { repo } = require('./pilot-config.cjs')
const staff = process.argv[3]==='admin'
const fixturePort = staff ? 47834 : require('./pilot-config.cjs').fixturePort
const fixture = 'http://127.0.0.1:'+fixturePort

async function start() {
  if (!process.send || !process.argv[2]) throw Error('Use the fieldbook runner.')
  const workspace = path.resolve(process.argv[2]);
  const source = path.join(repo, 'frontend', staff?'freshmooz-admin':'freshmooz-web')
  const provisioned = path.join(repo, '.artifacts', 'fieldbook', 'fixture-tools', 'node_modules')
  const modules = fs.existsSync(path.join(provisioned,'next','package.json')) ? provisioned : path.join(source, 'node_modules')
  const expected = JSON.parse(fs.readFileSync(path.join(source,'package-lock.json'))).packages['node_modules/next'].version
  if (require(path.join(modules,'next','package.json')).version !== expected) throw Error('Fixture requires the lockfile Next version.')
  const appDir = path.join(workspace, 'web')
  fs.mkdirSync(appDir)
  for (const name of ['src', 'public', 'package.json', 'tsconfig.json', 'next.config.mjs', 'postcss.config.js', 'tailwind.config.ts']) {
    fs.cpSync(path.join(source, name), path.join(appDir, name), { recursive: true })
  }
  fs.mkdirSync(path.join(workspace, 'public', 'media'), { recursive: true })
  fs.cpSync(path.join(repo, 'frontend', 'public', 'media', 'homepage'), path.join(workspace, 'public', 'media', 'homepage'), { recursive: true })
  fs.symlinkSync(modules, path.join(appDir, 'node_modules'), 'junction')
  if(staff){
    const alerts=path.join(source,'node_modules','sweetalert2')
    if(require(path.join(alerts,'package.json')).version!==require(path.join(source,'package-lock.json')).packages['node_modules/sweetalert2'].version)throw Error('Admin fixture dependency mismatch')
    fs.mkdirSync(path.join(workspace,'node_modules'))
    fs.symlinkSync(alerts,path.join(workspace,'node_modules','sweetalert2'),'junction')
  }
  const fonts = path.join(workspace, 'fonts.cjs')
  // next/font receives deterministic local CSS for this empty-catalogue scenario.
  const fixtureFont = "@font-face { font-family: 'Manrope'; src: local('Arial'); }"
  fs.writeFileSync(fonts, `module.exports = new Proxy({}, { get: () => ${JSON.stringify(fixtureFont)} })\n`)
  Object.assign(process.env, {
    NEXT_PUBLIC_API_BASE: fixture, NEXT_PUBLIC_STORE_API_BASE: fixture,
    NEXT_TELEMETRY_DISABLED: '1', NEXT_FONT_GOOGLE_MOCKED_RESPONSES: fonts
  })
  process.chdir(appDir)
  const next = require(path.join(modules, 'next'))
  const app = next({ dev: true, webpack: true, dir: appDir, hostname: '127.0.0.1', port: fixturePort })
  const handle = app.getRequestHandler()
  let ready = false
  let populated = false
  process.on('message', m=>{ if(typeof m?.populated==='boolean'){ populated=m.populated; process.send({configured:true}) } })
  const server = http.createServer((req, res) => {
    if (req.headers.host !== `127.0.0.1:${fixturePort}` || !['GET', 'HEAD'].includes(req.method)) { res.writeHead(403).end(); return }
    const route = new URL(req.url, fixture).pathname
    if (route.startsWith('/api/')) {
      // Server-rendered catalogue reads for the disposable registration journey.
      const origin = process.env.FIELDBOOK_API
      if (/^http:\/\/127\.0\.0\.1:\d+$/.test(origin) && /^\/api\/(Products(\/\d+)?|storefront\/categories)$/.test(route)) {
        fetch(origin + route, {redirect:'error',signal:AbortSignal.timeout(5000)}).then(async response=>{
          const data = await response.text()
          res.writeHead(response.status, {'Content-Type':'application/json','Cache-Control':'no-store'}).end(data)
        }).catch(()=>res.writeHead(502).end())
        return
      }
      const empty = populated ? require('./basket-data.cjs').routes : { '/api/Products': [], '/api/storefront/categories': [{ id: 1, name: 'Fictional QA category', slug: 'fictional-qa', showOnHomepage: true, sortOrder: 0, primaryImageUrl: null }] }
      if (!(route in empty)) { res.writeHead(404).end(); return }
      res.writeHead(200, { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' }).end(JSON.stringify(empty[route])); return
    }
    if (!ready) { res.writeHead(503).end(); return }
    handle(req, res).catch(() => { if (!res.headersSent) res.writeHead(500); res.end() })
  })
  await new Promise((resolve, reject) => { server.once('error', reject); server.listen(fixturePort, '127.0.0.1', resolve) })
  await app.prepare()
  ready = true
  const response = await fetch(fixture+(staff?'/login':'/'), { signal: AbortSignal.timeout(process.env.FIELDBOOK_API ? 95000 : 45000) })
  await response.arrayBuffer()
  if (!response.ok) throw Error('Fixture homepage compilation failed.')
  process.send({ ready: true })
  let closing = false
  const close = async () => {
    if (closing) return
    closing = true
    server.closeAllConnections()
    server.close()
    try { await app.close() } finally { process.exit(0) }
  }
  process.on('message', message => { if (message === 'stop') void close() })
  process.on('disconnect', close)
}

start().catch(error => {
  if (process.env.FIELDBOOK_LOCAL_DIAGNOSTIC === '1') console.error(error.name, error.code || '', error.message.split('\n')[0])
  if (process.send) process.send({ ready: false });
  process.exit(1)
})
