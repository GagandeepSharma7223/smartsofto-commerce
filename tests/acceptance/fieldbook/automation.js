'use strict'

if (location.origin === 'http://127.0.0.1:47831') {
  const build = new URL(document.currentScript.src).searchParams.get('v')
  let snapshot, busy = false, filter = '', lastResults = '', lastHistory = ''
  const controls = [...document.querySelectorAll('#automation button[data-run]')]
  const element = (name, value) => { const node = document.createElement(name); node.textContent = value; return node }
  const selected = () => by(sel)
  let view = 'all'
  const manualOpen = c => ![2,6].includes(rec(c.n).s)
  function stale(item) {
    return !!item && (item.stale ?? !item.currentSuite)
  }
  window.viewStatus = c => {
    const item = browserRuns(c)
    if (item?.partial && item.status==='passed' && view!=='manual' && !stale(item))
      return view==='auto'?1:rec(c.n).s||1
    return resolveStatus(rec(c.n).s,item?.status,view,snapshot?.coverage[c.id]?.complete,stale(item))
  }
  window.autoDetail = c => {
    const item = browserRuns(c)
    const review = snapshot?.coverage[c.id]
    const rule = review?.rule ? '<p class="expected">'+esc('Approved V1 / '+review.rule)+'</p>' : ''
    const todo = rule + (review?.remaining ? '<p class="expected">'+esc(review.outcome+' / '+review.reviewer+' / '+review.remaining)+'</p>' : '')
    if (view === 'manual' || !item) return todo
    const dates = Object.entries(snapshot.environments[c.id]||{}).map(([key,row])=>esc(key+' · '+row.status+' · '+timestamp(row.timestamp)+(stale(row)?' · retest':''))).join('<br>')
    const evidence = item.screenshots.map(name=>'<a target="_blank" rel="noopener" href="/evidence/'+encodeURIComponent(item.runId)+'/'+encodeURIComponent(name)+'">Screenshot '+esc(name.split('-')[3])+'px</a>').join(' · ')
    return todo+'<div class="expected"><b>Automation · '+esc((item.partial?'Partial check / ':'')+item.status)+'</b>'+esc(item.actual)+' '+esc(item.classification||'')+'<p>'+dates+'</p><p>'+evidence+'</p>'+(!snapshot.pilot.includes(c.id)?'':'<button type="button" onclick="document.querySelector(\'[data-run=case]\').click()">Retest this case</button>')+'</div>'
  }
  window.sourceTags = c => {
    const item = browserRuns(c)
    return '<div class="source-tags"><span>Auto · '+esc(item?.status || 'pending')+(stale(item)?' · stale':'')+'</span><span>Manual · '+states[rec(c.n).s]+'</span><span>'+(snapshot?.coverage[c.id]?.complete?'Implemented':item?.partial?'Partial':'Pending')+'</span></div>'
  }
  window.viewHistory = () => {
    const entries = view === 'auto' ? [] : [...data.history]
    if (view !== 'manual') for (const c of cases) {
      for (const item of snapshot?.history[c.id] || []) entries.push({
        n:c.n, at:item.timestamp, who:'Automation', build:item.revision,
        s:item.partial&&item.status==='passed'?1:resolveStatus(0,item.status,'auto',true), note:[item.partial?'Partial':'',item.status,item.actual,item.classification,stale(item)?'Stale':''].filter(Boolean).join(' · ')
      })
    }
    return entries.sort((a,b)=>Date.parse(a.at)-Date.parse(b.at))
  }
  $('result-view').onchange = event => {
    view = event.target.value
    filter = ''; $('automation-filter').value = ''; stateFilter = -1
    lastHistory = ''; render(); draw()
  }
  const environment = () => view === 'manual' ? '' : $('environment-filter').value
  const browserRuns = c => environment() ? snapshot?.environments[c.id]?.[environment()] : snapshot?.latest[c.id]
  function defects() {
    const groups = new Map()
    if (view === 'manual') return groups
    for (const record of Object.values(snapshot?.latest || {})) {
      if (record.status !== 'failed') continue
      const key = /^P[0-3] .*QA thumbnails fail/.test(record.classification) ? 'QA thumbnails' : record.id
      if (!groups.has(key)) groups.set(key,[])
      groups.get(key).push(record)
    }
    return groups
  }
  const types=['Application defect','UI and usability defect','Automation defect','Environment issue','Missing fixture','Business clarification','Enhancement request']
  function hostedPass(id){
    const row=snapshot.environments[id]?.['Hosted QA']
    return row?.status==='passed'&&!stale(row)&&row.revision===snapshot.evidenceRevision&&snapshot.latest[id]?.status==='passed'
  }
  function ready(id) {
    const row=snapshot.latest[id]
    return row?.execution==='Local integration'&&row.status==='passed'&&!row.partial&&!stale(row)?(snapshot.acceptance?.products?'Resolved on QA':'Ready for hosted retest'):'Open'
  }
  function register() {
    const list=[]
    const add=(id,title,ids,status,severity,description,kind='Application defect',app)=>{
      const records=ids.flatMap(key=>snapshot.history[key]||[]).filter(x=>x.status!=='skipped' &&
        (id!=='FM-SEARCH-001'||x.status!=='failed'||x.classification?.includes(id))).sort((a,b)=>a.timestamp.localeCompare(b.timestamp))
      const first=records.find(x=>x.status==='failed')
      const definitions=ids.map(key=>[...cases,...snapshot.extras].find(c=>c.id===key))
      const pages=snapshot.pages.filter(p=>ids.some(key=>p.ids.includes(key)))
      list.push({id,title,description,kind,severity,priority:severity,status,ids,application:app ?? (first?.target?.includes('Admin')?'Admin':first?.execution==='Local integration'?'API':'Storefront'),
        pages:pages.map(p=>[p.step,p.name]),stage:[...new Set(pages.map(p=>window.journeyStage(p.step)))],
        reproduce:definitions.map(c=>c.steps||c.title),expected:definitions.map(c=>c.expected),
        approvedRules:ids.map(key=>snapshot.coverage[key]?.rule).filter(Boolean),
        localChecks:records.filter(r=>r.execution==='Local integration').map(r=>[r.revision,r.status,r.timestamp,r.assertion]),
        actual:first?.actual,environment:first?.execution,browser:first?.browser,revision:first?.revision,
        firstDetected:first?.timestamp,lastObserved:records.filter(x=>x.status==='failed').at(-1)?.timestamp,
        dependencies:id==='FM-IMG-001'?'QA media access and optimizer configuration':id==='FM-CART-001'?'Cart quote rendering':ids.map(id=>snapshot.coverage[id]?.method||'Browser fixture'),
        retests:records.map(x=>({date:x.timestamp,revision:x.revision,status:x.status,environment:x.execution,
          widths:(x.attempts||[]).map(a=>a.viewport?.width),evidence:x.screenshots.map(file=>x.runId+'/'+file)}))})
    }
    const photos=['FM-JY-001','FM-JY-003','QA-04-016'].filter(id=>snapshot.history[id]?.some(x=>/QA thumbnails fail/.test(x.classification)))
    if(photos.length)add('FM-IMG-001','Protected QA thumbnails',photos,photos.length===3&&photos.every(hostedPass)&&snapshot.acceptance?.photos?'Resolved on QA':'Open','P2','Optimizer HTTP 400, server fetch 403 and authorized direct WebP 200.')
    add('FM-ADMIN-ORDERS-002','Orders layout and action density',[],'Retest required','P2','Verify compact desktop rows and separate mobile order cards.','UI and usability defect','Admin')
    add('FM-PROMOTIONS-002','Campaign management and lifecycle',[],'Retest required','P2','Verify campaign dialogs, disabled actions and retained redemption history.','Application defect','Admin')
    add('FM-COUPON-002','Rejected coupon blocked checkout',[],'Retest required','P1','Verify the rejection message, recalculated delivery and regular payable amount.')
    add('FM-DELIVERY-002','Delivery options and savings display',[],'Retest required','P2','Check formatted windows, selection styling and Priority savings by tier.','UI and usability defect')
    if(snapshot.history['QA-06-017']?.some(x=>x.status==='failed'))add('FM-CART-001','Stepper moved during repricing',['QA-06-017'],snapshot.latest['QA-06-017']?.status==='passed'?'Resolved on QA':'Review','P2','Second rapid click missed the control.','UI and usability defect')
    if(snapshot.history['QA-13-006']?.some(x=>x.status==='failed'&&x.assertion==='RazorpayCheckoutTests.FieldbookSkuUniqueness')){
      add('FM-SKU-001','Duplicate SKU accepted within one tenant',['QA-13-006'],ready('QA-13-006'),'P2',
        'ProductService persisted a second product using the existing SKU. An independent read found two distinct rows. Production data was not inspected.')
      const sku=list.at(-1)
      sku.dependencies='Product creation and tenant SKU policy'
      sku.actual=sku.description
      sku.reproduce=['Create a disposable tenant with one stock item.','Create another item in that tenant with the same SKU and a different name.','Read the matching products using an independent context.']
    }
    if(snapshot.history['QA-13-009']?.some(x=>x.classification?.includes('FM-PRICE-001'))){
      add('FM-PRICE-001','Accepted product price changed without feedback',['QA-13-009'],
        ready('QA-13-009'),'P2',
        'The service accepted 95.555. A separate PostgreSQL read and a cart quote both returned 95.56. D2 requires rejection before persistence.')
      const price=list.at(-1)
      price.actual=price.description
      price.dependencies='Product update, two-decimal persistence and price entry policy'
      price.reproduce=['Load a fictional product from a disposable store.','Submit a price of 95.555 through ProductService.','Reopen the product and compare the price and single-unit cart subtotal with the accepted value.']
    }
    if(snapshot.history['QA-23-017']?.some(x=>x.classification?.includes('FM-SEARCH-001'))){
      add('FM-SEARCH-001','Keyboard focus lost on search dismissal',['QA-23-017'],
        hostedPass('QA-23-017')?'Resolved on QA':snapshot.latest['QA-23-017']?.status==='passed'?'Ready for hosted retest':'Open','P3',
        'After the search dialog closes, keyboard users lose their previous place in the header.','UI and usability defect')
      const search=list.at(-1)
      search.actual='Focus remained on BODY after 2.5 seconds in the local desktop browser.'
      search.dependencies='Storefront search dialog and header focus management'
      search.reproduce=['Focus Search products at 1440px.','Press Enter, then Escape.','Check the active element after the dialog closes.']
    }
    for(const x of Object.values(snapshot.latest)){
      if(x.status!=='failed'||list.some(d=>d.ids.includes(x.id)))continue
      add('Review-'+x.id,x.assertion||x.id,[x.id],'Needs triage',x.classification?.match(/^P[0-3]/)?.[0]||'Unrated',x.actual,'Unclassified')
    }
    for (const c of cases) if([3,4,5].includes(rec(c.n).s))list.push({id:'Manual-'+c.id,title:c.title,ids:[c.id],status:states[rec(c.n).s],observation:rec(c.n)})
    for(const defect of list){
      if(['FM-PRICE-001','FM-SKU-001','FM-IMG-001'].includes(defect.id)&&defect.status==='Resolved on QA'){
        const proof=snapshot.acceptance
        defect.retests.push({revision:proof.revision,date:proof.checkedAt,status:'passed',environment:'Hosted QA',
          evidence:proof.screens.filter(x=>defect.id==='FM-IMG-001'?['product','shop'].includes(x):['creation','generated','editing'].includes(x)).map(x=>'/phase7/'+x)})
      }
    }
    return [...list,...(data.defects||[])]
  }
  function download(name,rows){
    const a=element('a','')
    a.href=URL.createObjectURL(new Blob([JSON.stringify(rows,null,2)],{type:'application/json'}))
    a.download=name+'.json';a.click();setTimeout(()=>URL.revokeObjectURL(a.href),5000)
  }
  $('export-defects').onclick=()=>download('FreshMooz-defects',register())
  $('export-review').onclick=()=>download('FreshMooz-review',cases.filter(c=>manualOpen(c)&&!snapshot.coverage[c.id].complete).map(c=>({
    id:c.id,title:c.title,page:c.route,decision:c.expected,...snapshot.coverage[c.id],
    evidence:(snapshot.history[c.id]||[]).map(x=>[x.runId,x.execution,x.status,x.assertion,x.screenshots])})))
  window.issueTotal = () => (data.defects||[]).length + defects().size + cases.filter(c=>issue(c.n)&&
    (view==='manual'||snapshot?.latest[c.id]?.status!=='failed')).length
  window.showDefects = () => {
    const panel = $('defects')
    if (!panel || tab!==3) return
    const groups = defects()
    panel.hidden = false
    panel.className = 'card pad'
    panel.replaceChildren(element('h3','Automation defects across original and supplementary cases ('+groups.size+')'))
    for(const d of (snapshot && view!=='manual'?register():[]).filter(d=>['Ready for hosted retest','Resolved on QA'].includes(d.status)))
      panel.append(element('p',[d.id,d.title,d.status].join(' / ')))
    const create=element('button','Record manual issue')
    create.onclick=()=>{
      const title=prompt('Issue title (omit personal information)')
      if(!title?.trim())return
      const kind=types[Number(prompt(types.map((v,i)=>i+' '+v).join('\n'),'0'))]
      const severity=prompt('Severity P0 to P3','P2')
      const description=prompt('Page, steps, expected and observed behaviour. Omit secrets and personal data.')
      if(!kind||!/^P[0-3]$/.test(severity)||!description)return
      ;(data.defects||=[]).push({id:crypto.randomUUID(),title,kind,severity,description,status:'Open',date:new Date().toISOString()})
      save();render()
    }
    panel.append(create)
    for(const d of data.defects||[])panel.append(element('p',[d.severity,d.kind,d.title,d.description].join(' / ')))
    for (const rows of groups.values()) {
      panel.append(element('b',/QA thumbnails fail/.test(rows[0].classification)?'FM-IMG-001 / '+rows[0].classification:rows[0].classification||rows[0].assertion||rows[0].id))
      for (const row of rows) {
        const link = element('p',row.id+' / '+row.execution+' / '+timestamp(row.timestamp)+' ')
        for (const name of row.screenshots.filter(x=>x.endsWith('-failure.png'))) {
          const a=element('a','Evidence '+name.split('-')[3]+'px ')
          a.href='/evidence/'+encodeURIComponent(row.runId)+'/'+encodeURIComponent(name)
          a.target='_blank'; a.rel='noopener'; link.append(a)
        }
        panel.append(link)
      }
    }
  }
  const review = c => ['Exclusively manual','Hybrid automation and human review', 'Business sign-off', 'External provider approval'].includes(snapshot?.coverage[c.id]?.disposition) && manualOpen(c)
  const blocker = c => s(c.n) === 3 && (/^P0/.test(rec(c.n).severity || '') || view !== 'manual' && browserRuns(c)?.status === 'failed' && snapshot.coverage[c.id]?.priority === 'P0 pilot')
  const filters = {
    partial:c=>snapshot.coverage[c.id]?.partial,
    waiting:c=>snapshot.coverage[c.id]?.eligible&&!snapshot.coverage[c.id]?.complete,
    attention: c => issue(c.n) || review(c) || blocker(c) ,
    failed: c => s(c.n) === 3, manual: c => manualOpen(c) && (!snapshot.coverage[c.id].complete || [3,4,5].includes(rec(c.n).s)), human: review,
    retest: c => s(c.n) === 5 || s(c.n) === 3,
    regressions: c => snapshot?.regressions.includes(c.id),
    unimplemented: c => !snapshot?.pilot.includes(c.id)&&!snapshot?.coverage[c.id]?.method, blockers: blocker
  }
  const currentModule = () => group || selected()?.g
  const timestamp = value => value ? new Date(value).toLocaleString() : 'Never'

  function drawHistory() {
    if (!snapshot) return
    const c = selected(); const history = view === 'manual' ? [] : c && snapshot.history[c.id] || []
    const signature = JSON.stringify([view,c?.id, history, snapshot.revision])
    if (signature === lastHistory) return
    lastHistory = signature
    $('case-automation-title').textContent = c ? `${c.id} · automated execution history` : 'Selected case execution history'
    $('case-automation').replaceChildren()
    if (!history.length) {
      const summary = view === 'manual' ? 'Manual results are available in History.' : c && (snapshot.pilot.includes(c.id)||snapshot.coverage[c.id]?.method) ? 'Implemented · Pending execution' : 'Automation unavailable'
      $('case-automation').append(element('p', summary)); return
    }
    for (const item of history) {
      const list = element('details',''); const latest = history[0] === item
      list.open = latest
      if (latest && item.status === 'failed') $('case-automation').parentElement.open = true
      list.append(element('summary', `${item.execution || item.target} · ${item.status} · ${timestamp(item.timestamp)} · ${(item.durationMs/1000).toFixed(1)} s${stale(item) ? ' · stale' : latest ? ' · latest' : ' · historical'}`),
        element('p', `${item.target} · revision ${item.revision}`),
        element('p', `Expected: ${item.expected}`), element('p', `Actual: ${item.actual}`))
      if (item.classification) list.append(element('p',item.classification))
      if (item.assertion) list.append(element('p', `Assertion: ${item.assertion}`))
      const attempts = element('ul','')
      for (const a of item.attempts) attempts.append(element('li', `${a.viewport.width}px · ${a.status}${a.retry ? ' · retry' : ''}${a.assertion ? ` · ${a.assertion}` : ''}`))
      list.append(attempts)
      for (const name of item.screenshots) {
        if (!/^\d{13}-[a-f0-9-]{36}$/.test(item.runId) || !/^(?:QA-\d{2}|FM-JY)-\d{3}-\d+-\d+-(?:review|journey|failure|fixture-empty|quality-(?:home|shop|product|repeat))\.png$/.test(name)) continue
        const a = element('a', name); a.href = `/evidence/${item.runId}/${name}`; a.target = '_blank'; a.rel = 'noopener'
        const p = element('p',''); p.append(a); list.append(p)
      }
      if (item.measurements.length) {
        const diagnostics = element('details',''); diagnostics.append(element('summary','Measurements'),element('pre',item.measurements.join('\n'))); list.append(diagnostics)
      }
      $('case-automation').append(list)
    }
  }

  function impactSummary() {
    const scope = $('impact-scope').value
    const chosen = snapshot.affected.filter(x=>scope==='missing'&&x.missing||scope==='all'||x.scope===scope||scope==='failed'&&x.failed)
    $('impact-summary').textContent = 'Preview affected tests · '+chosen.length
    $('impact-note').textContent = snapshot.reviewed ? 'Reviewed QA changes only. Account checks use the private panel login. No orders or payments.' : 'Review dependencies and verify the deployed revision before running.'
    const preview = $('impact-preview')
    const signature = JSON.stringify(chosen)
    if(preview.dataset.signature!==signature){
      preview.dataset.signature = signature
      preview.replaceChildren(...chosen.map(x=>{
        const row = element('li',''), label = element('label',x.id+' · '+x.reason)
        const box = document.createElement('input')
        box.type='checkbox'; box.checked=true; box.value=x.id
        box.onchange=draw; label.prepend(box); row.append(label)
        return row
      }))
    }
    const evidence = Object.values(snapshot.environments)
    const verified = key => evidence.map(x=>x[key]).filter(x=>x?.status==='passed'&&!x.partial&&!stale(x))
    const hosted = verified('Hosted QA')
    $('environment-totals').textContent = 'Fully verified by environment (overlap allowed) · Hosted QA '+hosted.length+
      ' ('+hosted.filter(x=>x.authenticated).length+' authenticated) · '+(Object.values(snapshot.coverage).filter(x=>x.complete).length+snapshot.extras.length-hosted.length)+' hosted outstanding · Isolated application '+verified('Isolated application').length+
      ' · Local integration '+verified('Local integration').length+' · Mocked services '+verified('Mocked services').length+
      ' · Retest '+Object.values(snapshot.latest).filter(x=>stale(x)||['failed','blocked'].includes(x.status)).length
    const delta = snapshot.reports.find(x=>['affected','discovery','integration'].includes(x.selection))
    const full = snapshot.reports.find(x=>x.selection==='regression'&&x.status==='complete'&&x.completed===x.total)
    const totals = r=>r ? r.completed+'/'+r.total+' executed · '+r.passed+' passed / '+(r.partial||0)+' partial · '+r.failed+' failed' : 'None'
    $('incremental-summary').textContent = 'Latest incremental · '+totals(delta)+(delta?.preserved!=null?' · '+delta.preserved+' prior passes outside selection':'')+' | Last complete regression · '+totals(full)
    return preview.querySelectorAll('input:checked').length
  }

  function draw() {
    if (!snapshot) return
    const c = selected(), running = snapshot.running
    const records = Object.values(snapshot.latest)
    const queueRows = Object.values(snapshot.coverage)
    const full = queueRows.filter(x=>x.complete).length
    const target=queueRows.filter(x=>x.eligible).length
    const local=[...new Set(records.filter(x=>x.execution==='Local integration'&&snapshot.coverage[x.id]?.rule&&!x.stale).map(x=>x.revision?.slice(0,12)))]
    const parts = records.filter(x=>x.partial)
    const gaps=queueRows.filter(x=>x.eligible&&!x.complete&&!x.partial).length
    $('discovery-summary').textContent = full+'/'+target+' original automation target (511 baseline + 5 approved) / '+(target-full)+' remaining ('+(target-full-gaps)+' partial, '+gaps+' blocked without checks) / '+parts.length+' partially verified checks ('+parts.filter(x=>x.status==='passed'&&!stale(x)).length+' succeeded, '+parts.filter(x=>x.status==='failed').length+' failed) / '+records.length+' results including supplementary / '+records.filter(x=>x.target==='Disposable PostgreSQL').length+' PostgreSQL / Local decisions '+(local.join(', ')||'pending')+' / Live item refunds blocked pending accountant approval'
    const panel=$('qa-acceptance'), proof=snapshot.acceptance
    panel.replaceChildren()
    panel.append(element('h3','Launch acceptance queue'))
    for(const line of [
      '1 · Human review required — Test phone navigation, pack and allergen labels, cart, delivery rules and recovery with the owner.',
      '2 · Human review required — Rehearse picking, handover, rejection, complaints and refund exceptions using fictional data.',
      '3 · External approval required — Accountant review of GST, invoice, credits and line refunds. Verify payment and email providers. Keep SMS off pending DLT.',
      '4 · Production preflight (23 Dec 2026) — SKU conflicts cleared. Coordinated QA 039b68b7eb65 passed deployment checks. Production SQL passed on a disposable restore only. Production upload held for tester acceptance, ordering restrictions and operator approval. No production migration or activation.',
      'Delivery options and design corrections — Review storefront typography, responsive Orders and Products, Priority tiers and checkout GST. Configure an approved QA Priority window before manual acceptance. Prior execution and manual observations remain separate.'
    ]) panel.append(element('p',line))
    if(proof){
      panel.append(element('b','Earlier Phase 9 evidence · QA storefront and Admin '+proof.frontendRevision.slice(0,12)+' / API '+proof.shoppingRevision.slice(0,12)))
      panel.append(element('p','Phase 9 · Isolated verified — Registration, test inbox, coupon, simulated capture, packing, delivery, invoice and support. Provider approval and human sign-off remain open.'))
      for(const name of proof.finalScreens || []){
        const link=element('a',name)
        link.href='/phase9/'+name
        link.target='_blank'
        link.rel='noopener'
        panel.append(' / ',link)
      }
      panel.append(element('p','Phase 8 QA API and storefront '+proof.shoppingRevision.slice(0,12)+' / Admin '+proof.revision.slice(0,12)))
      for(const name of proof.shoppingScreens){
        const link=element('a',name)
        link.href='/phase8/'+name
        link.target='_blank'
        link.rel='noopener'
        panel.append(' / ',link)
      }
      panel.append(element('p','Phase 7 evidence at '+proof.revision.slice(0,12)))
      panel.append(element('p','D2 price precision and D6 SKUs '+(proof.products?'verified on hosted QA':'pending hosted verification')+
        ' / '+(proof.photos?'43 photos decoded':'Photo verification pending')+
        ' / D1 threshold, D3 dispatch, D4 cancellation and D5 complaint workflows verified in isolation. Human rehearsal and accounting approval pending.'))
      for(const name of proof.screens){
        const link=element('a',name+(['dispatch','preview'].includes(name)?' (isolated)':''))
        link.href='/phase7/'+name
        link.target='_blank'
        link.rel='noopener'
        panel.append(link,' / ')
      }
    }
    const total = records.filter(x=>!x.partial).map(row=>stale(row)&&row.status==='passed'?{...row,status:'retest'}:row)
    const originals = total.filter(row=>row.id.startsWith('QA-'))
    const supplements = total.filter(row=>row.id.startsWith('FM-JY-'))
    const breakdown = rows=>rows.filter(x=>x.status==='passed').length+' passed / '+rows.filter(x=>x.status==='failed').length+' failed'
    const count = status => total.filter(x => x.status === status).length
    const last = snapshot.reports[0]
    const affected = impactSummary()
    $('automation-target').textContent = `${snapshot.environment} · ${snapshot.fixtureVersion} · Hosted evidence revision ${snapshot.evidenceRevision}${snapshot.revision === 'unverified' ? ' (no operator attestation)' : ''}`
    const executed = count('passed') + count('failed')
    const rate = executed ? (100 * count('passed') / executed).toFixed(1)+'%' : '—'
    $('automation-totals').textContent = `Cumulative automation (${full+snapshot.extras.length}) · ${rate} pass rate · ${count('passed')} passed · ${count('failed')} failed · ${count('blocked')} blocked · ${count('retest')} retest required / ${count('skipped')} skipped` + ' | Original ('+originals.length+'/'+cases.length+') '+breakdown(originals)+' | Supplementary ('+supplements.length+') '+breakdown(supplements)
    const queue = disposition => cases.filter(c => snapshot.coverage[c.id]?.disposition === disposition && manualOpen(c)).length
    const manual = `${cases.filter(c=>!snapshot.coverage[c.id].complete&&manualOpen(c)).length} awaiting manual verification or implementation · ${queue('Exclusively manual')} exclusively manual / ${queue('Hybrid automation and human review')} hybrid · ${queue('Business sign-off')} business approvals · ${queue('External provider approval')} provider · ${queue('Blocked or ambiguous')} ambiguous · ${snapshot.regressions.length} regressions · ${cases.filter(blocker).length} priority failures`
    $('automation-selection').textContent = `${c ? `${c.id} ${snapshot.pilot.includes(c.id) ? 'browser' : snapshot.coverage[c.id].method?'integration':'review'}` : 'Select a case'} · ${manual}`
    $('automation-status').textContent = running ? `${running.current || 'Preparing run'} · ${running.cases.length}/${running.total || '…'} complete · ${Math.max(0,Math.round((Date.now()-Date.parse(running.startedAt||new Date()))/1000))} s` :
      (snapshot.message || (last ? `Last run ${timestamp(last.completedAt || last.startedAt)} · ${last.status} · ${(last.durationMs/1000).toFixed(1)} s` : 'No runs yet. Only implemented cases run.'))
    const progress = $('automation-progress'); progress.hidden = !running
    if (running) { progress.max = running.total || 1; progress.value = running.cases.length }
    for (const button of controls) {
      const mode = button.dataset.run
      const sizes = { affected, smoke:snapshot.smoke.length, regression:snapshot.pilot.length, module:cases.filter(x=>x.g===currentModule() && snapshot.pilot.includes(x.id)).length, case:Number(snapshot.pilot.includes(c?.id)), failed:snapshot.pilot.filter(id=>snapshot.latest[id]?.status==='failed').length }
      button.dataset.label ||= button.textContent
      if (mode !== 'stop') button.textContent = button.dataset.label+' ('+sizes[mode]+')'
      button.disabled = busy || (mode === 'stop' ? !snapshot.canStop : !!running ||
        mode === 'affected' && (!affected || !snapshot.reviewed) ||
        mode === 'case' && !snapshot.pilot.includes(c?.id) || mode === 'module' && !snapshot.modules?.includes(currentModule()) || mode === 'failed' && sizes.failed === 0)
    }
    const signature = JSON.stringify(snapshot.reports)
    if (signature !== lastResults) {
      lastResults = signature
      $('automation-runs').replaceChildren(...snapshot.reports.slice(0,20).map(r=>{
        const row=element('details','')
        row.append(element('summary',timestamp(r.startedAt)+' · '+(r.selection||'Run')+' · '+r.status+' · '+r.completed+'/'+r.total+' cases · '+r.passed+' passed / '+(r.partial||0)+' partial · '+r.failed+' failed · '+(r.durationMs/1000).toFixed(1)+' s'))
        for(const [id,reason] of Object.entries(r.reasons||{}))row.append(element('p',id+' · '+reason))
        return row
      }))
    }
    if(tab===5){window.showJourney();return}
    drawHistory()
  }

  $('impact-scope').onchange = draw
  $('environment-filter').onchange = () => { lastHistory=''; switchTo(1); draw() }
  window.fieldbookFilter = c => (!environment() || !!browserRuns(c)) && (!filter || filters[filter](c))
  window.addEventListener('fieldbook-selection', draw)
  document.addEventListener('change', event => { if (event.target.closest('#detail')) draw() })
  $('automation-filter').addEventListener('change', event => { filter = event.target.value; switchTo(1); draw() })
  for (const button of controls) button.addEventListener('click',()=>launch(button))
  window.showJourney = ()=>window.drawJourney(snapshot,view,launch,n=>{
    filter=''; $('environment-filter').value=''; $('automation-filter').value=''; switchTo(1); pick(n)
  })
  shell()
  async function launch(button) {
    const mode = button.dataset.run
    const request = { mode, environment: 'qa' }
    if (mode === 'affected') {
      request.scope = $('impact-scope').value==='missing'?'all':$('impact-scope').value
      request.ids = [...document.querySelectorAll('#impact-preview input:checked')].map(box=>box.value)
    }
    if (mode === 'case') request.id = button.dataset.id || selected()?.id
    if (mode.startsWith('page')) request.module = Number(button.dataset.step)
    if (mode === 'module') request.module = currentModule()
    busy = true; draw()
    try {
      const response = await fetch(mode === 'stop' ? '/api/stop' : '/api/run', { method:'POST', headers:{ 'Content-Type':'application/json','X-Fieldbook-Token':snapshot.nonce },body: JSON.stringify(request) })
      const value = await response.json()
      if (!response.ok) toast(value.error)
      await refresh()
    } catch { toast('Local runner is unavailable.') }
    finally { busy = false; draw() }
  }
  async function refresh() {
    try {
      const response = await fetch('/api/state', { cache:'no-store', signal: AbortSignal.timeout(4000) })
      if (!response.ok) throw Error()
      const next = await response.json()
      if (next.identity !== 'FreshMooz-QA-fieldbook-v1') throw Error()
      if (next.build !== build) {
        $('dashboard-update').hidden = false
        for (const button of controls) button.disabled=true
        return
      }
      const changed = JSON.stringify(next.latest) !== JSON.stringify(snapshot?.latest)
      snapshot = next; $('automation').hidden = false
      if (changed) {
        shell()
        if ([2,4].includes(tab)) render()
        else if (tab===3) { window.showDefects(); if(!document.activeElement?.closest('#detail')) list() }
        else if (tab!==5 && !document.activeElement?.closest('#detail')) list()
      }
      draw()
    } catch { if (snapshot) { $('automation-status').textContent = 'Local runner disconnected. Restart the Windows launcher.'; for (const button of controls) button.disabled = true } }
  }
  ;(async function poll() { await refresh(); setTimeout(poll, 1800) })()
}
