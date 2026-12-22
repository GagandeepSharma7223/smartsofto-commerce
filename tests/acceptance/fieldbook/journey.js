// No automation path writes a reviewer decision. An invalidation belongs to one step.
function pageStatus(page,state,manual,review={}){
  const ids=page.ids
  const implemented=ids.filter(id=>state.coverage?.[id]?.complete??state.pilot.includes(id))
  const runs=ids.map(id=>state.latest[id]).filter(Boolean)
  const failures=ids.filter(id=>manual(id)===3||state.latest[id]?.status==='failed')
  const blocked=ids.filter(id=>manual(id)===4||state.latest[id]?.status==='blocked')
  const missing=ids.filter(id=>!implemented.includes(id)&&/Eligible|Partially|Already/.test(state.coverage?.[id]?.disposition))
  const pending=ids.filter(id=>(!implemented.includes(id)&&![2,6].includes(manual(id)))||[1,5].includes(manual(id)))
  const outdated=r=>r.timestamp<review.invalidated||(r.stale ?? (r.target==='hosted-qa'&&state.revision!=='unverified'&&r.revision!==state.revision))
  const passes=runs.filter(r=>!r.partial&&r.status==='passed'&&!outdated(r))
  const hosted=implemented.map(id=>state.environments?.[id]?.['Hosted QA']||state.latest[id]).filter(r=>r?.target==='hosted-qa'&&r.status==='passed'&&!outdated(r))
  const latest=runs.slice().sort((a,b)=>b.timestamp.localeCompare(a.timestamp))[0]
  const stale=runs.some(outdated)
  const changed=review.live&&review.revision&&state.revision!=='unverified'&&review.revision!==state.revision&&runs.some(r=>r.target==='hosted-qa')
  const confirmed=runs.some(r=>r.status==='failed'&&/^P[0-3] · /.test(r.classification))
  const status=confirmed?'Defects found':failures.length?'Failures to investigate':blocked.length?'Blocked':stale||review.invalidated&&!review.retested?'Retest required':
    changed?'Retest required':!ids.length?'Scope review required':ids.includes(state.running?.current)?'Automation in progress':
    !runs.length&&!ids.some(manual)?'Not started':missing.length?'Coverage incomplete':
    pending.length||passes.length<implemented.length?'Testing in progress':
    !review.live?'Hosted verification pending':!review.visual?'Awaiting visual review':
    !review.business?'Awaiting business approval':review.accepted?'Accepted':'Ready for acceptance'
  return {status,implemented,failures,blocked,missing,pending,passes,hosted,latest,runs}
}
if(typeof module!=='undefined')module.exports=pageStatus
else {
  const stages=['Discover FreshMooz','Browse and select products','Manage basket','Account and delivery','Checkout and payment','Order fulfilment','After-sales support','Administrator operations']
  const start=[1,3,8,10,14,16,20,26,38]
  window.journeyStage=step=>stages[start.findIndex(value=>step<value)-1]
  const store='freshmooz-journey-v1'
  let step=1,signature='',reviews={}
  try{reviews=JSON.parse(localStorage.getItem(store)||'{}')}catch{}
  const style=document.createElement('style')
  style.textContent=`
  #tabs{overflow-x:auto;flex-wrap:wrap;gap:4px 15px}
  #tabs button{min-width:max-content;flex:none}
  .journey{display:grid;grid-template-columns:minmax(245px,1fr) minmax(0,2.2fr);gap:18px;align-items:start}
  .journey summary{cursor:pointer;font-weight:700;padding:14px 6px}
  .journey aside button{width:100%;text-align:left;height:auto;white-space:normal;margin-bottom:5px}
  .journey aside button[aria-current]{background:#12533c;color:white}
  .journey aside button[aria-current] small{color:white}
  .journey small{display:block;margin:4px 0}
  .journey section{overflow-wrap:anywhere;min-width:0}
  .journey .metrics{display:grid;grid-template-columns:repeat(auto-fit,minmax(120px,1fr));gap:6px;margin:14px 0}
  .journey .metrics div,.journey .review{background:#f1f6ee;border-radius:10px;padding:12px}
  .journey .metrics strong{display:block;font-size:21px}
  .journey .line{display:flex;gap:7px;align-items:center;flex-wrap:wrap;margin:10px 0}
  .journey a{color:#146044;text-decoration:underline}
  .journey label{display:block;padding:5px 0}
  .journey input{width:auto;height:auto;display:inline-block}
  .journey textarea{width:100%}
  .journey article{border-top:1px solid #dde6df;padding:9px 0}
  .journey article button{padding:5px}
  .journey img{max-width:100%;height:88px;border:1px solid #dde6df}
  @media(max-width:800px){.journey{grid-template-columns:minmax(0,1fr)}.journey aside{max-height:215px;overflow:auto}}
  `
  document.head.append(style)
  window.drawJourney=function(state,view,launch,openRecord){
    const root=$('view')
    if(!state){root.textContent='Connecting to the local runner…';return}
    const index=new Map([...cases,...state.extras].map(c=>[c.id,c]))
    const manual=id=>index.get(id)?.n?rec(index.get(id).n).s:0
    const page=state.pages[step-1],review=reviews[step]||{}
    const summaries=state.pages.map(x=>pageStatus(x,state,manual,reviews[x.step]))
    const s=summaries[step-1]
    const key=JSON.stringify([step,view,state.reports[0],state.running?.current,review,summaries.map(x=>x.status)])
    if(root.querySelector('.journey')&& (key===signature||root.querySelector('.review[data-editing]')&&signature))return
    signature=key
    const resume=summaries.findIndex(x=>x.status!=='Accepted')+1
    const links=state.pages.map((p,i)=>`<button data-go="${p.step}" ${step===p.step?'aria-current="step"':''}>${p.step}. ${esc(p.name)}<small>${summaries[i].status} · ${summaries[i].passes.length}/${p.ids.length} auto passed</small></button>`)
    const evidence=id=>(state.latest[id]?.screenshots||[]).map(name=>{
      const href='/evidence/'+encodeURIComponent(state.latest[id].runId)+'/'+encodeURIComponent(name)
      return `<a target="_blank" rel="noopener" href="${href}">${esc(id)} · ${esc(name.split('-')[3])}px · ${esc(name.split('-').at(-1))}</a>`
    }).join(' ')
    const records=ids=>ids.map(id=>{
      const c=index.get(id),r=state.latest[id]
      return `<article>${c.n?'<button data-case="'+id+'">'+id+'</button>':id} ${esc(c.title)}
      <small>${view==='manual'?'':'Auto · '+esc((r?.partial?'partial / ':'')+(r?.status||(state.pilot.includes(id)?'pending':'unavailable')))+' '}${view==='auto'||!c.n?'':'Manual · '+esc(states[manual(id)])}</small>
      ${r&&view!=='manual'?esc([r.partial?'Partial':null,r.execution||r.target,r.timestamp,r.stale?'Retest required':null,r.assertion,r.classification].filter(Boolean).join(' · ')):''}
      ${!c.n?'<button data-run="case" data-id="'+id+'" '+(state.running?'disabled':'')+'>Run case</button><details><summary>Execution history</summary>'+
        (state.history[id]||[]).map(item=>'<p>'+esc([item.timestamp,item.target,item.status,item.actual,item.revision].join(' · '))+'</p>').join('')+'</details>':''}</article>`
    }).join('')
    const verified = environment=>s.implemented.filter(id=>{
      const row=state.environments?.[id]?.[environment]
      return row?.status==='passed'&&!row.stale&&(!review.invalidated||row.timestamp>=review.invalidated)
    }).length
    const metrics=[['Original',page.ids.filter(id=>id.startsWith('QA-')).length],['Supplementary',page.ids.filter(id=>id.startsWith('FM-')).length],['Executed',s.runs.length],['Partial',s.runs.filter(x=>x.partial).length],['Implemented',s.implemented.length],['Auto passed',s.passes.length],['Auto failed',s.runs.filter(r=>r.status==='failed').length],['Open issues',new Set(s.failures.map(id=>/QA thumbnails fail/.test(state.latest[id]?.classification)?'FM-IMG-001':id)).size],['Blocked',s.blocked.length],['Manual pending',s.pending.length],['Hosted pass',s.hosted.length],['Authenticated',s.hosted.filter(x=>x.authenticated).length],['Isolated app',verified('Isolated application')],['Integration',verified('Local integration')],['Mocked',verified('Mocked services')]]
    const ready=['Ready for acceptance','Accepted'].includes(s.status)
    const queue=state.pages.filter(x=>!reviews[x.step]?.visual&&x.ids.some(id=>state.latest[id]?.screenshots.length))
    root.innerHTML=`<div class="journey"><aside class="card pad">
      <button class="primary" data-go="${resume||1}">Resume Customer Journey</button>
      ${stages.map((name,i)=>'<details '+(step>=start[i]&&step<start[i+1]?'open':'')+'><summary>'+name+'</summary>'+links.slice(start[i]-1,start[i+1]-1).join('')+'</details>').join('')}
      <details><summary>Visual queue · ${queue.length}</summary>${queue.map(p=>links[p.step-1]).join('')}</details>
      </aside><section class="card pad"><small>STEP ${step} / ${state.pages.length} · ${s.status}</small>
      <h2>${page.name}</h2>${page.goal} · <a href="${page.url}" target="_blank" rel="noopener">Open QA ↗</a>
      <div class="metrics">${metrics.map(([name,value])=>'<div><strong>'+value+'</strong>'+name+'</div>').join('')}</div>
      <small>${s.latest?esc(s.latest.timestamp+' · '+s.latest.target+' · '+s.latest.revision):'No executions'}</small>
      <div class="line"><button data-run="page" data-step="${step}" ${state.running||!page.ids.some(id=>state.pilot.includes(id))?'disabled':''}>Run page</button>
      <button data-run="page-failed" data-step="${step}" ${state.running||!s.runs.some(r=>r.status==='failed')?'disabled':''}>Retest failed</button>
      ${step<37?'<button data-go="'+(step+1)+'">Next page →</button>':''}</div>
      <details><summary>Issues · ${s.failures.length} failed · ${s.blocked.length} blocked</summary>${records([...new Set([...s.failures,...s.blocked])])}</details>
      <details><summary>Missing automation · ${s.missing.length}</summary>${records(s.missing)}</details>
      <details><summary>Mapped cases · ${esc(view)}</summary>${records(page.ids.filter(id=>view==='auto'?state.pilot.includes(id)||state.coverage?.[id]?.method:view!=='manual'||index.get(id).n))}</details>
      <details><summary>Desktop and mobile evidence</summary>${page.ids.map(evidence).filter(Boolean).join('<br>')||'Pending'}
      ${step===2?'<p>Shared header on Home · '+evidence('FM-JY-001')+'</p>':''}</details>
      <div class="review"><b>Human review</b><p>${page.review||'Confirm workflow and business requirements'}. Are next actions clear and comfortable on mobile? Do prices, labels and layout look trustworthy?</p>
      ${[['live','Hosted behaviour verified'],['visual','Desktop and mobile reviewed'],['business','Business approval recorded'],...(review.invalidated?[['retested','Targeted retest reviewed']]:[]),['accepted','Accept page']].map(([k,label])=>'<label><input type="checkbox" value="'+k+'" '+(review[k]?'checked ':'')+(k==='accepted'&&!ready?'disabled':'')+'> '+label+'</label>').join('')}
      <textarea placeholder="Review notes · no personal data">${esc(review.notes)}</textarea>
      <div class="line"><button data-save>Save review</button><button data-reset>Require retest</button></div>
      <small>${esc(review.at||'Review stored in this browser only')}</small>
      ${review.at?'<small>Reviewed against '+esc(review.revision)+'</small>':''}</div></section></div>`
    root.querySelector('.review').oninput=e=>e.currentTarget.dataset.editing='1'
    root.querySelector('.journey').onclick=e=>{
      const b=e.target.closest('button');if(!b)return
      const d=b.dataset
      if(d.run)return launch(b)
      if(d.case)return openRecord(index.get(d.case).n)
      if(d.go){
        if(root.querySelector('.review[data-editing]')&&!confirm('Discard unsaved review edits?'))return
        step=Number(d.go)
      }
      else{
        const at=new Date().toISOString()
        const record={at,notes:root.querySelector('textarea').value,invalidated:review.invalidated,revision:state.revision}
        if(b.hasAttribute('data-reset'))record.invalidated=at
        else for(const input of root.querySelectorAll('input:checked:not(:disabled)'))record[input.value]=true
        if(!record.live||!record.visual||!record.business||record.invalidated&&!record.retested)delete record.accepted
        reviews[step]=record;localStorage.setItem(store,JSON.stringify(reviews))
      }
      signature='';window.showJourney()
      root.querySelector('section').scrollIntoView({block:'start'})
    }
  }
}
