// TRX is private. Persist only method identities and aggregate outcomes in the fieldbook.
const fs=require('node:fs'),path=require('node:path')
const {randomUUID}=require('node:crypto')
const {execFileSync,spawnSync}=require('node:child_process')
const config=require('./pilot-config.cjs')
const checks=require('./checks.json')
const {runs}=require('./pilot-runner.cjs')
const [project,pattern]=process.argv.slice(2)
if(!['Api','Infrastructure'].includes(project))throw Error('Select a test project')
const selected=Object.entries(checks).filter(([key,x])=>x.project===project&&(!pattern||key.match(pattern)))
if(!selected.length)throw Error('No matching checks')
const ids=new Map()
for(const [key,x] of selected)for(const id of x.full.concat(x.partial)){
  if(ids.has(id)||config.pilot.includes(id)||!config.byId.has(id))throw Error('Invalid mapping '+id)
  ids.set(id,{key,partial:x.partial.includes(id),pg:x.pg})
}
// Share the browser runner's loopback lease, including direct CLI invocations.
const lease=require('node:net').createServer(socket=>socket.destroy())
lease.once('error',()=>{console.error('Fieldbook runner unavailable or already in use');process.exitCode=1})
lease.listen(47833,'127.0.0.1',()=>{try{execute()}finally{lease.close()}})
function execute(){
const start=Date.now(),id=start+'-'+randomUUID(),dir=path.join(runs,id)
const revision=execFileSync('git',['rev-parse','HEAD'],{encoding:'utf8'}).trim()
const report={schemaVersion:1,id,version:config.version,catalogueHash:config.catalogueHash,suiteHash:config.suiteHash,
  environment:'qa',selection:'integration',fixtureSourceRevision:revision,runnerPid:process.pid,startedAt:new Date(start).toISOString(),
  status:'running',total:ids.size,current:[...ids.keys()][0],cases:[]}
fs.mkdirSync(dir,{recursive:true})
function persist(){
  report.durationMs=Date.now()-start
  fs.writeFileSync(path.join(dir,'result.tmp'),JSON.stringify(report))
  fs.renameSync(path.join(dir,'result.tmp'),path.join(dir,'result.json'))
}
persist()
try{
  const result=spawnSync('powershell.exe',['-NoProfile','-ExecutionPolicy','Bypass','-File',path.join(__dirname,'isolated-checks.ps1'),
    '-Project',project,'-Run',id,'-Methods',selected.flatMap(([k,x])=>[k,...(x.also||[])]).join(',')],{encoding:'utf8',windowsHide:true,maxBuffer:8000000})
  const file=path.join(dir,project+'.trx')
  if(!fs.existsSync(file)){
    console.log((result.stdout||'').split('\n').filter(x=>x.includes('error CS')).slice(0,3))
    console.log((result.stderr||'').split('\n').slice(0,2).map(x=>x.replace(/password=.*/ig,'[redacted]')))
    throw Error('No test report. Check local SDK and disposable database.')
  }
  const tags=fs.readFileSync(file,'utf8').match(/<UnitTestResult [^>]+>/g)||[]
  for(const [caseId,{key,partial,pg}] of ids){
    const assertions=[key,...(checks[key].also||[])]
    const groups=assertions.map(name=>tags.filter(t=>t.includes('.'+name+'(')||t.includes('.'+name+'"')))
    const matches=groups.flat()
    const status=groups.some(group=>!group.length)?'blocked':matches.some(x=>x.includes('outcome="Failed"'))?'failed':
      matches.every(x=>x.includes('outcome="Passed"'))?'passed':'blocked'
    const item=config.byId.get(caseId)
    report.cases.push({id:caseId,revision,partial,status,execution:key==='CriticalWriteEndpointTests.FieldbookBrowserFulfillment'?'Isolated application':'Local integration',target:pg?'Disposable PostgreSQL':'Isolated .NET',
      timestamp:report.startedAt,expected:item.expected,actual:key+' / '+matches.length+' test results / '+status,
      assertion:key,assertions,measurements:[],attempts:[],screenshots:[],pages:config.pages.filter(x=>x.ids.includes(caseId)).map(x=>x.step)})
  }
  report.status='complete'
  console.log(id,ids.size,[...new Set(report.cases.filter(x=>x.status!=='passed').map(x=>x.status+' '+x.assertion))])
  if(result.status!==0||report.cases.some(x=>x.status!=='passed'))process.exitCode=1
}finally{
  if(report.status==='running')report.status='interrupted'
  report.current=null;report.completedAt=new Date().toISOString();persist()
}
}
