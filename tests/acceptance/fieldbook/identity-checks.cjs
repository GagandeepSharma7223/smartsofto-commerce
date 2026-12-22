const { execFile } = require('node:child_process')
const path = require('node:path')
const fs = require('node:fs')
const { repo } = require('./pilot-config.cjs')

function testFor(n) {
  if ([19,20].includes(n)) return 'StorefrontRecoveryUsesFragmentAndKeepsResponsesGeneric'
  if ([21,22].includes(n)) return 'StorefrontRegistrationAndReset_ValidateWithoutConsuming_RejectExpiredAndReusedTokens'
  if (n === 8) return 'StorefrontFieldbookCaseVariant'
  if ([1,2,4,7,11,12,15,16,18].includes(n)) return 'StorefrontFieldbookIdentity'
}

function verify(ids, output, signal) {
  const names = [...new Set(ids.filter(id=>id.startsWith('QA-02')).map(id=>testFor(Number(id.slice(-3)))).filter(Boolean))]
  if (!names.length) return {}
  const root = ['.artifacts/task11a/sdk','.artifacts/release-tools/dotnet-10.0.405'].map(d=>path.join(repo,d)).find(d=>fs.existsSync(path.join(d,'dotnet.exe')))
  const args = ['test','backend/SmartSofto.Commerce.Api.Tests','--no-restore','--filter',
    names.map(name=>'FullyQualifiedName~AuthControllerTests.'+name).join('|'),'--results-directory',output,'--logger','trx;LogFileName=identity.trx']
  return new Promise(resolve => {
    execFile(root ? path.join(root,'dotnet.exe') : 'dotnet',args,{
      cwd:repo, windowsHide:true, timeout:120000, signal, env:{...process.env,...(root ? { DOTNET_ROOT:root } : {})}
    },()=>{
      const file = path.join(output,'identity.trx')
      if (!fs.existsSync(file)) return resolve({})
      const xml = fs.readFileSync(file,'utf8')
      const results = {}
      for (const tag of xml.match(/<UnitTestResult [^>]+>/g) || []) {
        const name = names.find(n=>tag.includes('.'+n+'"'))
        if (name) results[name] = tag.includes('outcome="Passed"') ? 'passed' : 'failed'
      }
      resolve(results)
    })
  })
}
module.exports = { verify, testFor }
