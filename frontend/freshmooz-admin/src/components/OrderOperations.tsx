'use client'

import { useEffect, useRef, useState, type FormEvent } from 'react'
import { orderOperations, recordOperation, type AdminOrderDetail, type Operations } from '@/lib/api'

const reasons = ['Customer unavailable', 'Unable to contact', 'Address issue', 'Delivery delayed', 'Delivery partner issue', 'Product returned', 'Other']
const nextSteps = ['Follow up with customer', 'Reschedule', 'Review cancellation']
const losses = ['Discarded', 'Damaged', 'Expired', 'Other loss']
const field = 'w-full min-w-0 rounded border bg-white p-2'
const button = 'min-h-11 rounded-md border px-3 font-semibold disabled:opacity-50'
const businessTime = new Intl.DateTimeFormat('en-IN', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Kolkata' })
const when = (date: string) => businessTime.format(new Date(date))

export default function OrderOperations({ order, onHold }: {
  order: AdminOrderDetail; onHold: (held: boolean) => void
}) {
  const [view, setView] = useState<Operations>()
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [version, refresh] = useState(0)
  const [next, setNext] = useState('')
  const locked = useRef(false)
  const id = order.id
  useEffect(() => {
    let active = true
    orderOperations(id).then(result => {
      if (active) { setView(result); onHold(!!result.hold); setError('') }
    }).catch(e => { if (active) { onHold(true); setError(e.message) } })
    return () => { active = false }
  }, [id, onHold, version])

  async function save(event: FormEvent<HTMLFormElement>, kind: number) {
    event.preventDefault()
    if (!view || locked.current) return
    const form = event.currentTarget
    const data = new FormData(form)
    const text = (key: string) => String(data.get(key) || '').trim()
    locked.current = true
    setBusy(true)
    setError('')
    try {
      await recordOperation(id, {
        requestId: crypto.randomUUID(), lastId: view.history[0]?.id ?? 0, kind, note: text('note'),
        ...(kind === 0 ? { issue: Number(text('issue')), next: Number(next), contactOutcome: text('contact'),
          attemptAt: new Date(text('attempt')).toISOString(),
          rescheduledFor: next === '1' ? new Date(text('schedule')).toISOString() : undefined } : {}),
        ...(kind === 2 ? { productId: Number(text('product')), quantity: Number(text('qty')), disposition: Number(text('loss')) } : {})
      })
      form.reset()
      setNext('')
      setView(undefined)
      onHold(true)
      refresh(value => value + 1)
    } catch (e) { setError(e instanceof Error ? e.message : 'Check the operation history.') }
    finally { locked.current = false; setBusy(false) }
  }

  const dispatched = order.status === 'OutForDelivery'
  const open = dispatched && view?.history[0]?.kind === 0
  const products = Array.from(new Map(order.items.map(item => [item.productId, item.productName])).entries())
  return <div className="space-y-3 text-sm">
    {error && <p role="alert">{error} <button type="button" className="underline" onClick={() => refresh(v => v + 1)}>Refresh</button></p>}
    {view?.hold && order.status !== 'Cancelled' && order.status !== 'Delivered' && <p role="status" className="font-semibold text-amber-800">{view.hold}</p>}
    {dispatched && view && <details className="rounded-lg border p-3">
      <summary className="cursor-pointer font-semibold">Record failed or delayed delivery</summary>
      <form className="mt-3 grid min-w-0 gap-3" onSubmit={e => save(e, 0)}>
        <label>Attempt (device local time)<input className={field} type="datetime-local" required name="attempt" /></label>
        <label>Reason<select className={field} required name="issue" defaultValue=""><option value="">Select reason</option>
          {reasons.map((r,i) => <option value={i} key={r}>{r}</option>)}</select></label>
        <label>Contact outcome<input className={field} required maxLength={300} name="contact" /></label>
        <label>Next step<select className={field} required value={next} onChange={e => setNext(e.target.value)}>
          <option value="">Choose next step</option>{nextSteps.map((s,i) => <option key={s} value={i}>{s}</option>)}</select></label>
        {next === '1' && <label>New attempt (device local time)<input className={field} required type="datetime-local" name="schedule" /></label>}
        <label>Staff notes<textarea name="note" required maxLength={500} className={field} /></label>
        <button disabled={busy} className={button}>Save delivery issue</button>
      </form>
    </details>}
    {open && <form className="grid gap-2" onSubmit={e => save(e, 1)}>
      <p>Keep returned goods separate. Use cancellation above if delivery cannot continue.</p>
      <label>Resolution and repeat booking details<textarea required name="note" className={field} maxLength={500} /></label>
      <button className={button} disabled={busy}>Resolve issue and resume delivery</button>
      <p>Confirm delivery separately after successful handover to the customer.</p>
    </form>}
    {view?.cancelledAfterPreparation && <form className="grid gap-2" onSubmit={e => save(e, 2)}>
      <strong>Prepared or returned goods</strong>
      <p>Keep separate for inspection. Record losses here without another stock deduction.</p>
      <select aria-label="Product" className={field} name="product" defaultValue="" required><option value="">Choose product</option>
        {products.map(([key,name]) => <option key={key} value={key}>{name}</option>)}</select>
      <label>Quantity<input className={field} type="number" name="qty" step="0.001" min="0.001" required /></label>
      <select aria-label="Disposition" className={field} name="loss" defaultValue="" required><option value="">Disposition</option>
        {losses.map((loss,i) => <option key={loss} value={i}>{loss}</option>)}</select>
      <label>Inspection, lot and reason<textarea name="note" className={field} maxLength={500} required /></label>
      <button className={button} disabled={busy}>Record disposition</button>
    </form>}
    {view?.history.map(entry => <article key={entry.id} className="break-words border-l-2 pl-3">
      <strong>{entry.kind === 0 ? reasons[entry.issue!] : entry.kind === 1 ? 'Delivery issue resolved' :
        losses[entry.disposition!] + ' · ' + (products.find(([key]) => key === entry.productId)?.[1] ?? entry.productId) + ' × ' + entry.quantity}</strong>
      {entry.attemptAt && <p>{when(entry.attemptAt)} · {entry.contactOutcome} · {nextSteps[entry.next!]} {entry.rescheduledFor && when(entry.rescheduledFor)}</p>}
      <p>{entry.note}</p><p className="text-xs text-slate-500">
        {view.staff?.[entry.actorId] && view.staff[entry.actorId] + ' · '}{when(entry.createdUtc)}
      </p>
    </article>)}
  </div>
}

