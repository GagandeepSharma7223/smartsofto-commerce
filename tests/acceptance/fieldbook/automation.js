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
    return resolveStatus(rec(c.n).s,item?.status,view,snapshot?.pilot.includes(c.id),stale(item))
  }
  window.autoDetail = c => {
    const item = browserRuns(c)
    if (view === 'manual' || !item) return ''
    const dates = Object.entries(snapshot.environments[c.id]||{}).map(([key,row])=>esc(key+' · '+row.status+' · '+timestamp(row.timestamp)+(stale(row)?' · retest':''))).join('<br>')
    const evidence = item.screenshots.map(name=>'<a target="_blank" rel="noopener" href="/evidence/'+encodeURIComponent(item.runId)+'/'+encodeURIComponent(name)+'">Screenshot '+esc(name.split('-')[3])+'px</a>').join(' · ')
    return '<div class="expected"><b>Automation · '+esc(item.status)+'</b>'+esc(item.actual)+' '+esc(item.classification||'')+'<p>'+dates+'</p><p>'+evidence+'</p><button type="button" onclick="document.querySelector(\'[data-run=case]\').click()">Retest this case</button></div>'
  }
  window.sourceTags = c => {
    const item = browserRuns(c)
    return '<div class="source-tags"><span>Auto · '+esc(item?.status || 'pending')+(stale(item)?' · stale':'')+'</span><span>Manual · '+states[rec(c.n).s]+'</span><span>'+(snapshot?.pilot.includes(c.id)?'Implemented':'Unavailable')+'</span></div>'
  }
  window.viewHistory = () => {
    const entries = view === 'auto' ? [] : [...data.history]
    if (view !== 'manual') for (const c of cases) {
      for (const item of snapshot?.history[c.id] || []) entries.push({
        n:c.n, at:item.timestamp, who:'Automation', build:item.revision,
        s:resolveStatus(0,item.status,'auto',true), note:[item.status,item.actual,item.classification,stale(item)?'Stale':''].filter(Boolean).join(' · ')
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
  window.issueTotal = () => defects().size + cases.filter(c=>issue(c.n)&&
    (view==='manual'||snapshot?.latest[c.id]?.status!=='failed')).length
  window.showDefects = () => {
    const panel = $('defects')
    if (!panel || tab!==3) return
    const groups = defects()
    panel.hidden = !groups.size
    panel.className = 'card pad'
    panel.replaceChildren(element('h3','Automation defects across original and supplementary cases ('+groups.size+')'))
    for (const rows of groups.values()) {
      panel.append(element('b',rows[0].classification||rows[0].assertion||rows[0].id))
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
  const review = c => ['Hybrid automation and human review', 'Business sign-off', 'External provider approval'].includes(snapshot?.coverage[c.id]?.disposition) && manualOpen(c)
  const blocker = c => s(c.n) === 3 && (/^P0/.test(rec(c.n).severity || '') || view !== 'manual' && browserRuns(c)?.status === 'failed' && snapshot.coverage[c.id]?.priority === 'P0 pilot')
  const filters = {
    attention: c => issue(c.n) || review(c) || blocker(c) ,
    failed: c => s(c.n) === 3, manual: c => manualOpen(c) && (!snapshot.pilot.includes(c.id) || [3,4,5].includes(rec(c.n).s)), human: review,
    retest: c => s(c.n) === 5 || s(c.n) === 3,
    regressions: c => snapshot?.regressions.includes(c.id),
    unimplemented: c => !snapshot?.pilot.includes(c.id), blockers: blocker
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
      const summary = view === 'manual' ? 'Manual results are available in History.' : c && snapshot.pilot.includes(c.id) ? 'Implemented · Pending execution' : 'Automation unavailable'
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
    const verified = key => evidence.map(x=>x[key]).filter(x=>x?.status==='passed'&&!stale(x))
    const hosted = verified('Hosted QA')
    $('environment-totals').textContent = 'Verified by environment (overlap allowed) · Hosted QA '+hosted.length+
      ' ('+hosted.filter(x=>x.authenticated).length+' authenticated) · '+(snapshot.pilot.length-hosted.length)+' hosted outstanding · Isolated application '+verified('Isolated application').length+
      ' · Local integration '+verified('Local integration').length+' · Mocked services '+verified('Mocked services').length+
      ' · Retest '+Object.values(snapshot.latest).filter(x=>stale(x)||['failed','blocked'].includes(x.status)).length
    const delta = snapshot.reports.find(x=>x.selection==='affected')
    const full = snapshot.reports.find(x=>x.selection==='regression'&&x.status==='complete'&&x.completed===x.total)
    const totals = r=>r ? r.completed+'/'+r.total+' executed · '+r.passed+' passed · '+r.failed+' failed' : 'None'
    $('incremental-summary').textContent = 'Latest incremental · '+totals(delta)+(delta?' · '+delta.preserved+' prior passes outside selection':'')+' | Last complete regression · '+totals(full)
    return preview.querySelectorAll('input:checked').length
  }

  function draw() {
    if (!snapshot) return
    const c = selected(), running = snapshot.running
    const total = Object.values(snapshot.latest).map(row=>stale(row)&&row.status==='passed'?{...row,status:'retest'}:row)
    const originals = total.filter(row=>row.id.startsWith('QA-'))
    const supplements = total.filter(row=>row.id.startsWith('FM-JY-'))
    const breakdown = rows=>rows.filter(x=>x.status==='passed').length+' passed / '+rows.filter(x=>x.status==='failed').length+' failed'
    const count = status => total.filter(x => x.status === status).length
    const last = snapshot.reports[0]
    const affected = impactSummary()
    $('automation-target').textContent = `${snapshot.environment} · ${snapshot.fixtureVersion} · Tested revision ${snapshot.evidenceRevision}${snapshot.revision === 'unverified' ? ' (no operator attestation)' : ''}`
    const executed = count('passed') + count('failed')
    const rate = executed ? (100 * count('passed') / executed).toFixed(1)+'%' : '—'
    $('automation-totals').textContent = `Cumulative automation (${snapshot.pilot.length}) · ${rate} pass rate · ${count('passed')} passed · ${count('failed')} failed · ${count('blocked')} blocked · ${count('retest')} retest required / ${count('skipped')} skipped` + ' | Original ('+originals.length+'/'+cases.length+') '+breakdown(originals)+' | Supplementary ('+supplements.length+') '+breakdown(supplements)
    const queue = disposition => cases.filter(c => snapshot.coverage[c.id]?.disposition === disposition && manualOpen(c)).length
    const manual = `${cases.filter(c=>!snapshot.pilot.includes(c.id)&&manualOpen(c)).length} awaiting manual verification or implementation · ${queue('Hybrid automation and human review')} hybrid · ${queue('Business sign-off')} business approvals · ${queue('External provider approval')} provider · ${queue('Blocked or ambiguous')} ambiguous · ${snapshot.regressions.length} regressions · ${cases.filter(blocker).length} priority failures`
    $('automation-selection').textContent = `${c ? `${c.id} ${snapshot.pilot.includes(c.id) ? 'implemented' : 'has no runnable automation'}` : 'Select a case'} · ${manual}`
    $('automation-status').textContent = running ? `${running.current || 'Preparing run'} · ${running.cases.length}/${running.total || '…'} complete · ${Math.max(0,Math.round((Date.now()-Date.parse(running.startedAt||new Date()))/1000))} s` :
      (snapshot.message || (last ? `Last run ${timestamp(last.completedAt || last.startedAt)} · ${last.status} · ${(last.durationMs/1000).toFixed(1)} s` : 'No runs yet. Only implemented cases run.'))
    const progress = $('automation-progress'); progress.hidden = !running
    if (running) { progress.max = running.total || 1; progress.value = running.cases.length }
    for (const button of controls) {
      const mode = button.dataset.run
      const sizes = { affected, smoke:snapshot.smoke.length, regression:snapshot.pilot.length, module:cases.filter(x=>x.g===currentModule() && snapshot.pilot.includes(x.id)).length, case:Number(snapshot.pilot.includes(c?.id)), failed:count('failed') }
      button.dataset.label ||= button.textContent
      if (mode !== 'stop') button.textContent = button.dataset.label+' ('+sizes[mode]+')'
      button.disabled = busy || (mode === 'stop' ? !snapshot.canStop : !!running ||
        mode === 'affected' && (!affected || !snapshot.reviewed) ||
        mode === 'case' && !snapshot.pilot.includes(c?.id) || mode === 'module' && !snapshot.modules?.includes(currentModule()) || mode === 'failed' && count('failed') === 0)
    }
    const signature = JSON.stringify(snapshot.reports)
    if (signature !== lastResults) {
      lastResults = signature
      $('automation-runs').replaceChildren(...snapshot.reports.slice(0,20).map(r=>{
        const row=element('details','')
        row.append(element('summary',timestamp(r.startedAt)+' · '+(r.selection||'Run')+' · '+r.status+' · '+r.completed+'/'+r.total+' cases · '+r.passed+' passed · '+r.failed+' failed · '+(r.durationMs/1000).toFixed(1)+' s'))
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
