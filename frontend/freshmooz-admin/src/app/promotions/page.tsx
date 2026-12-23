'use client'

import { useEffect, useState, type FormEvent } from 'react'
import { apiPromotions, type PromotionCampaign, type PromotionHistory, type PromotionSettings } from '@/lib/api'
import { getToken, useClientUser } from '@/lib/auth'
import { confirmAction } from '@/lib/alert'

const blank: PromotionCampaign = {
  code: '', kind: 0, isActive: false, firstOrderOnly: false, restrictHousehold: false, restrictDeliveryPhone: false,
  value: 0, minimumOrder: 0, maximumDiscount: null, startsUtc: null, endsUtc: null,
  campaignLimit: null, customerLimit: null, deliveryZoneId: null, productGroupId: null, categoryId: null,
}
const kinds = ['Percentage', 'Fixed amount', 'Free delivery']
const states = ['Reserved', 'Captured', 'Completed', 'Released']
const money = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR' })
const fieldClass = 'w-full rounded-md border px-3 py-2'
const buttonClass = 'rounded-md border px-3 py-2 text-sm font-medium disabled:opacity-50'
const primaryClass = `${buttonClass} border-[#6FAF3D] bg-[#6FAF3D] hover:bg-[#5F9B34] text-white`
const dateLabel = (date: string) => new Date(date).toLocaleString('en-IN')
const toLocalInput = (date: string | null) => {
  if (!date) return ''
  const value = new Date(date)
  return new Date(value.getTime() - value.getTimezoneOffset() * 60000).toISOString().slice(0, 16)
}

export default function PromotionsPage() {
  const user = useClientUser()
  const isAdmin = user?.role?.toLowerCase() === 'admin'
  const [settings, setSettings] = useState<PromotionSettings>()
  const [editing, setEditing] = useState(false)
  const [draft, setDraft] = useState<PromotionCampaign | null>(null)
  const [history, setHistory] = useState<PromotionHistory>()
  const [complete, setComplete] = useState({ redemptions: false, exceptions: false })
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const id = draft?.id

  useEffect(() => {
    const token = getToken()
    if (!isAdmin || !token) return
    let active = true
    apiPromotions<PromotionSettings>(token).then(result => { if (active) setSettings(result) })
      .catch(error => { if (active) setError(error.message) })
    return () => { active = false }
  }, [isAdmin, user?.id])

  useEffect(() => {
    const token = getToken()
    if (!isAdmin || !id || !token) return
    let active = true
    apiPromotions<PromotionHistory>(token, `/${id}/history`).then(result => { if (active) setHistory(result) })
      .catch(error => { if (active) setError(error.message) })
    return () => { active = false }
  }, [id, isAdmin])

  const selectCampaign = (campaign: PromotionCampaign) => {
    if (campaign.id !== id) {
      setHistory(undefined)
      setComplete({ redemptions: false, exceptions: false })
    }
    setDraft(campaign)
    setError('')
    setNotice('')
  }
  const update = (change: Partial<PromotionCampaign>) => setDraft(current => current && { ...current, ...change })
  const perform = async (action: (token: string) => Promise<void>, success: string) => {
    const token = getToken()
    if (!token || busy) return
    setError('')
    setNotice('')
    setBusy(true)
    try {
      await action(token)
      setSettings(await apiPromotions<PromotionSettings>(token))
      setNotice(success)
    } catch (error) {
      setError(error instanceof Error ? error.message : 'Could not complete the promotion request.')
    } finally {
      setBusy(false)
    }
  }
  const save = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (!draft) return
    void perform(async token => {
      const saved = await apiPromotions<PromotionCampaign>(token, id ? `/${id}` : '', id ? 'PUT' : 'POST', draft)
      setDraft(saved)
      setEditing(false)
    }, 'Campaign saved.')
  }
  const changeStatus = async (campaign: PromotionCampaign, action: 'activate' | 'deactivate' | 'archive' | 'restore' | 'delete') => {
    if (!campaign.id || busy) return
    const explanations = {
      activate: 'Eligible customers can use this campaign when it is in date.',
      deactivate: 'New checkouts will stop using this campaign. Existing checkout records stay intact.',
      archive: 'The campaign will be deactivated and its history will stay available.',
      restore: 'The campaign will return as inactive.',
      delete: 'This permanently deletes an unused campaign.',
    }
    if (!(await confirmAction({ title: action[0].toUpperCase() + action.slice(1) + ' ' + campaign.code + '?',
      text: explanations[action], confirmText: action[0].toUpperCase() + action.slice(1) }))) return
    void perform(async token => {
      await apiPromotions(token, action === 'delete' ? '/' + campaign.id : '/' + campaign.id + '/' + action, action === 'delete' ? 'DELETE' : 'POST')
      if (id === campaign.id) { setDraft(null); setHistory(undefined) }
    }, 'Campaign updated.')
  }
  const approveException = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (!id) return
    const form = event.currentTarget
    const data = new FormData(form)
    void perform(async token => {
      await apiPromotions(token, `/${id}/exceptions`, 'POST', {
        clientId: Number(data.get('clientId')), reason: data.get('reason'),
        expiresUtc: new Date(String(data.get('expiresUtc'))).toISOString(),
      })
      setHistory(await apiPromotions<PromotionHistory>(token, `/${id}/history`))
      setComplete({ redemptions: false, exceptions: false })
      form.reset()
    }, 'Customer exception approved.')
  }
  const release = (purchaseId: number) => {
    if (!id || !window.confirm('Release this reservation if checkout was never sent to Razorpay?')) return
    void perform(async token => {
      await apiPromotions(token, `/reservations/${purchaseId}/release`, 'POST')
      setHistory(await apiPromotions<PromotionHistory>(token, `/${id}/history`))
      setComplete({ redemptions: false, exceptions: false })
    }, 'Reservation released.')
  }
  const loadOlder = (section: 'redemptions' | 'exceptions') => {
    const token = getToken()
    const cursor = history?.[section].slice(-1)[0]?.id
    if (!id || !token || !cursor || busy) return
    setBusy(true)
    setError('')
    const parameter = section === 'redemptions' ? 'before' : 'exceptionsBefore'
    apiPromotions<PromotionHistory>(token, `/${id}/history?${parameter}=${cursor}`).then(page => {
      setHistory(current => {
        if (!current) return current
        return section === 'redemptions'
          ? { ...current, redemptions: [...current.redemptions, ...page.redemptions] }
          : { ...current, exceptions: [...current.exceptions, ...page.exceptions] }
      })
      if (page[section].length < 50) setComplete(current => ({ ...current, [section]: true }))
    }).catch(error => setError(error.message)).finally(() => setBusy(false))
  }

  return (
    <main className="mx-auto max-w-6xl space-y-5 px-4 py-8">
      <h1 className="text-2xl font-bold">Promotions</h1>
      {error && <p role="alert" className="text-sm text-red-700">{error}</p>}
      {notice && <p role="status" className="text-sm text-green-800">{notice}</p>}
      {user === undefined ? <p role="status">Loading…</p> : !isAdmin ? <p>Admin access is required.</p> : !settings ? (
        !error && <p role="status">Loading campaigns…</p>
      ) : <>
        {!settings.introductoryReady && <p className="text-sm text-slate-600">Introductory campaigns are disabled until account verification and promotion identity settings are ready.</p>}
        <button type="button" className={primaryClass} disabled={busy} onClick={() => { selectCampaign(blank); setEditing(true) }}>New campaign</button>
        <ul className="divide-y rounded-lg border bg-white" aria-label="Campaigns">
          {settings.campaigns.map(row => {
            const campaign = row.campaign
            const pending = row.reserved > 0 || row.captured > 0
            const archived = !!campaign.archivedUtc
            const expired = !!campaign.endsUtc && Date.parse(campaign.endsUtc) <= Date.now()
            const scheduled = !!campaign.startsUtc && Date.parse(campaign.startsUtc) > Date.now()
            const status = archived ? 'Archived' : !campaign.isActive ? 'Inactive' : expired ? 'Expired' : scheduled ? 'Scheduled' : 'Active'
            const activationReason = expired ? 'Update the end date before activating.' : campaign.firstOrderOnly && !settings.introductoryReady
              ? 'Introductory campaign verification is disabled.' : ''
            const historyReason = pending ? 'Resolve pending reservations and captures before editing or removing this campaign.' : ''
            return <li key={campaign.id} className="flex min-w-0 flex-wrap items-center justify-between gap-2 p-3 text-sm">
              <div className="min-w-0 break-words">
                <button type="button" className="font-semibold text-[#2B7CBF] hover:underline"
                  disabled={busy} onClick={() => selectCampaign(campaign)}>{campaign.code}</button>
                <span className={'ml-2 rounded-full px-2 py-1 text-xs ' + (status === 'Active' ? 'bg-green-100 text-green-800' : 'bg-slate-100 text-slate-700')}>{status}</span>
                <p className="mt-1 text-xs text-slate-600">{kinds[campaign.kind]} · {row.completed} completed · {row.reserved + row.captured} pending</p>
              </div>
              <div className="flex flex-wrap gap-2">
                <button type="button" className={buttonClass} disabled={busy} onClick={() => selectCampaign(campaign)}>Details</button>
                {!archived && <button type="button" className={buttonClass} disabled={busy || pending} title={historyReason || undefined}
                  onClick={() => { selectCampaign(campaign); setEditing(true) }}>Edit</button>}
                {archived ? <button type="button" className={buttonClass} disabled={busy} onClick={() => void changeStatus(campaign, 'restore')}>Restore</button> : <>
                  <button type="button" className={buttonClass} disabled={busy || (!campaign.isActive && !!activationReason)}
                    title={campaign.isActive ? undefined : activationReason || undefined}
                    onClick={() => void changeStatus(campaign, campaign.isActive ? 'deactivate' : 'activate')}>{campaign.isActive ? 'Deactivate' : 'Activate'}</button>
                  <button type="button" className={buttonClass} disabled={busy || pending} title={historyReason || undefined}
                    onClick={() => void changeStatus(campaign, row.hasHistory ? 'archive' : 'delete')}>{row.hasHistory ? 'Archive' : 'Delete'}</button>
                </>}
              </div>
              {(historyReason || (!archived && !campaign.isActive && activationReason)) &&
                <p className="w-full text-xs text-slate-600">{[historyReason, !archived && !campaign.isActive && activationReason].filter(Boolean).join(' ')}</p>}
            </li>
          })}
          {!settings.campaigns.length && <li className="p-3 text-sm text-slate-600">No campaigns yet.</li>}
        </ul>
        {draft && editing && <dialog ref={element => { if (element && !element.open) element.showModal() }}
          aria-labelledby="campaign-editor-title" onCancel={event => { event.preventDefault(); if (!busy) setEditing(false) }}
          className="m-auto max-h-[90dvh] w-[min(94vw,48rem)] overflow-y-auto rounded-xl p-4 backdrop:bg-black/40 sm:p-5">
          <form onSubmit={save} className="space-y-4">
          <h2 id="campaign-editor-title" className="text-lg font-semibold">{id ? 'Edit campaign' : 'New campaign'}</h2>
          {error && <p role="alert" className="text-sm text-red-700">{error}</p>}
          <fieldset disabled={busy} className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
            <label className="text-sm">Coupon code<input className={fieldClass} required maxLength={40} value={draft.code} onChange={event => update({ code: event.target.value })} /></label>
            <label className="text-sm">Type<select className={fieldClass} value={draft.kind} onChange={event => {
              const kind = Number(event.target.value)
              update(kind === 2 ? { kind, value: 0 } : { kind })
            }}>{kinds.map((name, index) => <option key={name} value={index}>{name}</option>)}</select></label>
            {([
              ['value', draft.kind === 0 ? 'Discount (%)' : 'Discount (₹)', '0.01'],
              ['minimumOrder', 'Minimum merchandise subtotal (₹)', '0.01'],
              ['maximumDiscount', 'Maximum discount (₹)', '0.01'],
              ['campaignLimit', 'Campaign limit', '1'], ['customerLimit', 'Per-customer limit', '1'],
            ] as const).filter(([key]) => key !== 'value' || draft.kind !== 2).map(([key, label, step]) => (
              <label className="text-sm" key={key}>{label}
                <input className={fieldClass} type="number" min={key.endsWith('Limit') ? 1 : 0} step={step}
                  required={key === 'value' || key === 'minimumOrder'} value={draft[key] ?? ''}
                  onChange={event => update({ [key]: event.target.value === '' ? null : Number(event.target.value) })} />
              </label>
            ))}
            {([['startsUtc', 'Starts'], ['endsUtc', 'Ends']] as const).map(([key, label]) => (
              <label className="text-sm" key={key}>{label} (local time)
                <input className={fieldClass} type="datetime-local" value={toLocalInput(draft[key])}
                  onChange={event => update({ [key]: event.target.value ? new Date(event.target.value).toISOString() : null })} />
              </label>
            ))}
            {([['deliveryZoneId', 'Delivery zone', settings.zones], ['productGroupId', 'Product group', settings.groups],
              ['categoryId', 'Category', settings.categories]] as const).map(([key, label, options]) => (
              <label className="text-sm" key={key}>{label}
                <select className={fieldClass} value={draft[key] ?? ''} onChange={event => update({ [key]: event.target.value ? Number(event.target.value) : null })}>
                  <option value="">Any</option>{options.map(option => <option key={option.id} value={option.id}>{option.name}</option>)}
                </select>
              </label>
            ))}
            <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={draft.isActive}
              disabled={draft.firstOrderOnly && !settings.introductoryReady && !draft.isActive} onChange={event => update({ isActive: event.target.checked })} /> Active</label>
            <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={draft.firstOrderOnly}
              onChange={event => update(event.target.checked ? { firstOrderOnly: true, isActive: settings.introductoryReady && draft.isActive }
                : { firstOrderOnly: false, restrictHousehold: false })} /> First order only</label>
            <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={draft.restrictHousehold}
              disabled={!draft.firstOrderOnly} onChange={event => update({ restrictHousehold: event.target.checked })} /> One per household</label>
            <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={!!draft.restrictDeliveryPhone}
              disabled={!settings?.deliveryPhoneRestrictionReady && !draft.restrictDeliveryPhone}
              onChange={event => update({ restrictDeliveryPhone: event.target.checked })} /> One redemption per delivery phone</label>
            {!settings?.deliveryPhoneRestrictionReady && <p className="text-sm text-slate-600">
              Delivery phone restrictions require promotion identity configuration.
            </p>}
          </fieldset>
          <div className="flex flex-wrap justify-end gap-2">
            <button type="button" className={buttonClass} disabled={busy} onClick={() => setEditing(false)}>Close</button>
            <button className={primaryClass} disabled={busy} type="submit">Save campaign</button>
          </div>
        </form></dialog>}
        {id && !editing && history && draft && <section className="space-y-4 rounded-lg border bg-white p-4">
          <h2 className="text-lg font-semibold">{draft.code} details</h2>
          <dl className="grid gap-2 text-sm sm:grid-cols-2">
            <div><dt className="text-slate-600">Offer</dt><dd>{kinds[draft.kind]} {draft.kind === 0 ? draft.value + '%' : draft.kind === 1 ? money.format(draft.value) : ''}</dd></div>
            <div><dt className="text-slate-600">Minimum subtotal</dt><dd>{money.format(draft.minimumOrder)}</dd></div>
            <div><dt className="text-slate-600">Schedule</dt><dd>{draft.startsUtc ? dateLabel(draft.startsUtc) : 'No start limit'} to {draft.endsUtc ? dateLabel(draft.endsUtc) : 'No end limit'}</dd></div>
            <div><dt className="text-slate-600">Remaining capacity</dt><dd>{settings.campaigns.find(row => row.campaign.id === id)?.available ?? 'Unlimited'}</dd></div>
            <div><dt className="text-slate-600">Merchandise discounts</dt><dd>{money.format(settings.campaigns.find(row => row.campaign.id === id)?.expenditure ?? 0)}</dd></div>
            <div><dt className="text-slate-600">Delivery waivers</dt><dd>{settings.campaigns.find(row => row.campaign.id === id)?.waivedOrders ?? 0}</dd></div>
          </dl>
          <h2 className="text-lg font-semibold">Redemption history</h2>
          {history.redemptions.length ? <ul className="divide-y text-sm">{history.redemptions.map(row => (
            <li className="flex flex-wrap items-center justify-between gap-2 py-2" key={row.id}>
              <span>{dateLabel(row.createdUtc)} · Customer #{row.clientId} · {states[row.state]}{row.orderId ? ` · Order #${row.orderId}` : ''}
                {row.exceptionId ? ` · Exception #${row.exceptionId}` : ''}</span>
              <span>{row.freeDelivery ? 'Delivery waived' : money.format(row.discount)}</span>
              {row.state === 0 && <button className={buttonClass} type="button" disabled={busy} onClick={() => release(row.id)}>Reconcile release</button>}
              {row.releasedUtc && <span>Released {dateLabel(row.releasedUtc)} by {row.releasedByUserId}</span>}
            </li>
          ))}</ul> : <p className="text-sm text-slate-600">No redemptions yet.</p>}
          {history.redemptions.length >= 50 && !complete.redemptions && <button className={buttonClass} type="button"
            disabled={busy} onClick={() => loadOlder('redemptions')}>Load older redemptions</button>}
          <h2 className="text-lg font-semibold">Customer exceptions</h2>
          {history.exceptions.length ? <ul className="divide-y text-sm">{history.exceptions.map(row => (
            <li className="py-2" key={row.id}>
              <p className="font-semibold">#{row.id} · Customer #{row.clientId} · Expires {dateLabel(row.expiresUtc)}</p>
              <p>{row.reason}</p><p className="text-slate-600">Approved {dateLabel(row.createdUtc)} by {row.approvedByUserId}</p>
            </li>
          ))}</ul> : <p className="text-sm text-slate-600">No exceptions yet.</p>}
          {history.exceptions.length >= 50 && !complete.exceptions && <button className={buttonClass} type="button"
            disabled={busy} onClick={() => loadOlder('exceptions')}>Load older exceptions</button>}
          {draft.firstOrderOnly && !draft.archivedUtc && <form key={id} onSubmit={approveException} className="grid gap-3 border-t pt-4 sm:grid-cols-2">
            <label className="text-sm">Customer ID<input className={fieldClass} name="clientId" type="number" min="1" required /></label>
            <label className="text-sm">Expiry (local time)<input className={fieldClass} name="expiresUtc" type="datetime-local" required /></label>
            <label className="text-sm sm:col-span-2">Reason<textarea className={fieldClass} name="reason" required maxLength={500} /></label>
            <button className={primaryClass} type="submit" disabled={busy}>Approve exception</button>
          </form>}
        </section>}
      </>}
    </main>
  )
}
