const fs = require('node:fs')
const path = require('node:path')
const { createHash } = require('node:crypto')

const repo = path.resolve(__dirname, '../../..')
const directory = path.join(repo, '.artifacts', 'fieldbook')
const catalogueBytes = fs.readFileSync(path.join(__dirname, 'FreshMooz-QA.cases.json'))
const catalogue = JSON.parse(catalogueBytes)
const catalogueHash = createHash('sha256').update(catalogueBytes.toString('utf8').replaceAll('\r\n', '\n')).digest('hex')
const coverage = JSON.parse(fs.readFileSync(path.join(repo, 'docs/QA_AUTOMATION_COVERAGE.json')))
if (coverage.catalogueSha256 !== catalogueHash) throw Error('Fieldbook definitions and audit mapping differ.')
const byId = new Map(catalogue.cases.map(c => [c.id, c]))
const discovery = require('./discovery.cjs')
const shoppingCases = require('./shopping.cjs')
const shopping = Object.keys(shoppingCases.cases)
const hosted = [...Object.keys(require('./navigation.cjs').cases).filter(id=>id!=='QA-01-015'),...shoppingCases.hosted,...discovery.hosted]
const extras = shoppingCases.extras
for (const c of extras) byId.set(c.id,c)
const pages = require('./journey.cjs')([...byId.values()])
const entries = { ...require('./navigation.cjs').cases, ...require('./accounts.cjs').cases, ...shoppingCases.cases,...discovery.cases }
const registry = Object.fromEntries([...new Set(pages.flatMap(p=>p.ids))].filter(id=>entries[id]).sort((a,b)=>Number(shoppingCases.flows.includes(a))-Number(shoppingCases.flows.includes(b))).map(id=>[id,entries[id]]))
if(Object.keys(registry).length!==50+shopping.length+Object.keys(discovery.cases).length) throw Error('Missing journey mapping')
const pilot = Object.keys(registry)
if (catalogue.cases.filter(c => c.g === 1).length !== 15 || pilot.some(id => !byId.has(id)) || byId.size !== 610+extras.length || catalogue.modules.length !== 26) throw Error('Unexpected fieldbook catalogue.')

const site = 'https://qa.freshmooz.com'
const api = 'https://qa-api.smartsofto.com'
const fixturePort = 47832
const fixture = `http://127.0.0.1:${fixturePort}`
let attestation = null
try { attestation = JSON.parse(fs.readFileSync(path.join(directory, 'qa-revision.json'))) } catch {}
const age = Date.now() - Date.parse(attestation?.checkedAt)
const revision = attestation?.origin === site && /^[a-f0-9]{40}$/.test(attestation?.commit) && age >= 0 && age < 2 * 60 * 60 * 1000 ? attestation.commit : 'unverified'
const version = 'navigation-v1'
const suiteHash = createHash('sha256').update(['discovery.cjs','impact.cjs','grocery.cjs','grocery-media.json','qa-access.cjs','pilot-config.cjs', 'navigation.cjs', 'accounts.cjs', 'identity-checks.cjs', 'pilot-runner.cjs', 'empty-catalogue.cjs','basket-data.cjs','shopping.cjs','journey.cjs'].map(file => fs.readFileSync(path.join(__dirname, file))).reduce((a,b) => Buffer.concat([a,b]), Buffer.alloc(0))).digest('hex')
const smoke = ['QA-01-001', 'QA-01-003', 'QA-01-004', 'QA-01-005', 'QA-01-013']

function selectCases(selection, failures = []) {
  if (!selection || typeof selection !== 'object' || Array.isArray(selection)) throw Error('Select a registered pilot action.')
  const { mode, id, module, environment, scope } = selection
  if (Object.keys(selection).some(key => !['mode', 'id', 'module', 'environment','scope','ids'].includes(key)) || environment !== 'qa') throw Error('Only the registered QA target is supported.')
  switch (mode) {
    case 'affected': return require('./impact.cjs').selection(pilot,failures,scope,id,selection.ids)
    case 'discovery': { const ids=pilot.filter(key=>(discovery.cases[key] || (selection.ids && shopping.includes(key) && !hosted.includes(key)))&&(!selection.ids||selection.ids.includes(key))); if(ids.length)return ids;break }
    case 'case': if (pilot.includes(id)) return [id]; break
    case 'module': { const registered = pilot.filter(caseId => byId.get(caseId).g === module); if (registered.length) return registered; break }
    case 'page':
    case 'page-failed': {
      const page = pages.find(p=>p.step===module)
      const ids = pilot.filter(id=>page?.ids.includes(id) && (mode==='page'||failures.includes(id)))
      if(ids.length) return ids
      break
    }
    case 'smoke': return [...smoke]
    case 'regression': return [...pilot]
    case 'failed': if (failures.length) return pilot.filter(id => failures.includes(id)); break
  }
  throw Error('No eligible implemented cases for that selection.')
}

function browserTools() {
  const local = path.join(repo, '.artifacts/v1-qa/browser-tools/node_modules/playwright-core')
  const { chromium } = require(process.env.FRESHMOOZ_QA_PLAYWRIGHT || (fs.existsSync(local) ? local : 'playwright-core'))
  const chrome = process.env.FRESHMOOZ_QA_CHROME || [
    process.env.ProgramFiles, process.env['ProgramFiles(x86)'], process.env.LOCALAPPDATA
  ].filter(Boolean).map(root => path.join(root, 'Google/Chrome/Application/chrome.exe')).find(p => fs.existsSync(p))
  return { chromium, executablePath: chrome }
}

module.exports = { pages, extras, hosted, shopping, repo, directory, catalogue, catalogueHash, coverage, byId, registry, pilot, smoke, site, api, fixture, fixturePort, revision, version, suiteHash, selectCases, browserTools }
