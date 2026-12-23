'use client'

import Link from 'next/link'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { itemCancellation, type ItemChanges, type ItemQuote, type ItemRequest } from '@/lib/api'
import { apiOrderCancellation, type CustomerCancellation } from '@/lib/api'
import { getToken } from '@/lib/auth'

const reasons = ['', 'Ordered by mistake', 'Changed mind', 'Incorrect delivery address', 'Duplicate order', 'Delivery delay', 'Other']
const statuses = ['Requested', 'Approved', 'Rejected', 'Completed']
const refundStates = ['', 'Refund required', 'Refund processing at Razorpay', 'Refund failed',
  'Refund processed', 'Refund requires reconciliation', 'Refund being submitted',
  'Refund submission being verified', 'Refund queued for submission']
const money = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR', minimumFractionDigits: 0 })

function ItemCancellation({ id, refresh }: { id: string; refresh: () => void }) {
  const [data, setData] = useState<ItemChanges>()
  const [draft, setDraft] = useState<{ request: ItemRequest; quote: ItemQuote }>()
  const [message, setMessage] = useState('')
  const [saving, setSaving] = useState(false)
  const [revision, setRevision] = useState(0)
  useEffect(() => {
    let current = true
    const token = getToken()
    if (!token) return
    itemCancellation(id, token).then(d => { if (current) setData(d) })
      .catch(() => { if (current) setMessage('Item cancellation information unavailable. Refresh before continuing.') })
    return () => { current = false }
  }, [id, revision])

  async function submit(request: ItemRequest) {
    if (saving) return
    setSaving(true)
    setMessage('')
    try {
      const result = await itemCancellation(id, getToken() || '', request)
      if (result.confirmation) setDraft({ request, quote: result })
      else {
        setMessage(result.outcome)
        setDraft(undefined)
        setRevision(r => r + 1)
        refresh()
      }
    } catch (e) {
      setMessage(e instanceof Error ? e.message : 'Refresh the order.')
      setDraft(undefined)
      setRevision(r => r + 1)
    } finally { setSaving(false) }
  }

  const q = draft?.quote
  const pending = data?.pending
  return <div className="space-y-2">
    {message && <p role="status">{message}</p>}
    {data?.history.map((h, index) => <p key={index}>
      {h.product} &middot; {h.seller ? 'Seller' : 'Customer'} &middot; {h.action}
      {h.action === 'Approved' && <> &middot; Revised amount {money.format(h.remaining)} &middot; Refund {money.format(h.refund)}
        {h.reconciled ? ' reconciled' : ' awaiting review'}</>}
    </p>)}
    {pending && <p>Item cancellation awaiting staff approval.</p>}
    {data && data.canChange && !pending && data.lines.length === 1 && data.history.length > 0 &&
      <p>One item remains. Use full cancellation below to remove it.</p>}
    {data && data.canChange && data.lines.length > 1 && !draft && !pending && <details>
      <summary className="cursor-pointer font-semibold">Cancel an item</summary>
      <form className="grid gap-2 py-2" onSubmit={e => {
        e.preventDefault()
        const form = new FormData(e.currentTarget)
        void submit(pending ?? { requestId: crypto.randomUUID(), productId: Number(form.get('product')), reason: String(form.get('reason')) })
      }}>
        {!pending && <>
          <select aria-label="Product to remove" name="product">{data.lines.map(l =>
            <option key={l.productId} value={l.productId}>{l.productName} &times; {l.quantity}</option>)}</select>
          <input required maxLength={160} placeholder="Reason (no personal details)" name="reason" />
        </>}
        <button type="submit" disabled={saving}>Preview cancellation</button>

      </form>
    </details>}
    {draft && q && <form className="grid gap-2 rounded border p-3" onSubmit={e => {
      e.preventDefault()

      void submit({ ...draft.request, confirmation: q.confirmation })
    }}>
      <strong>{q.product} &times; {q.quantity} &middot; {money.format(q.value)}</strong>
      <p>Discount adjustment {money.format(q.discountChange)} &middot; Delivery adjustment {money.format(q.deliveryChange)}</p>
      {q.deliveryChange < 0 && <p>Free delivery no longer applies.</p>}
      <p>Remaining {money.format(q.remaining)}</p>
      <strong>Refund {money.format(q.refund)} &middot; subject to reconciliation</strong>
      {q.approvalRequired && <p>Staff approval required.</p>}
      <button type="button" disabled={saving} onClick={() => setDraft(undefined)}>Keep items</button>
      <button type="submit" disabled={saving}>Confirm cancellation</button>
    </form>}
  </div>
}

export default function OrderCancellation({ id, reloadOrder }: { id: string; reloadOrder: () => void }) {
  const [view, setView] = useState<CustomerCancellation>()
  const [confirm, setConfirm] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [refresh, setRefresh] = useState(0)
  const key = useRef<string | undefined>(undefined)

  useEffect(() => {
    const token = getToken()
    if (!token) return
    const controller = new AbortController()
    apiOrderCancellation(id, token, undefined, controller.signal)
      .then(result => { if (!controller.signal.aborted) setView(result) })
      .catch(error => { if (!controller.signal.aborted) setError(error.message) })
    return () => controller.abort()
  }, [id, refresh])

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const token = getToken()
    if (!token || busy) return
    const data = new FormData(event.currentTarget)
    key.current ??= crypto.randomUUID()
    setBusy(true)
    setError('')
    try {
      const result = await apiOrderCancellation(id, token, {
        requestId: key.current, reason: Number(data.get('reason')), comment: String(data.get('comment') || '').trim(),
      })
      key.current = undefined
      setView(result)
      setConfirm(false)
      if (result.history.some(entry => entry.state === 3)) reloadOrder()
    } catch (error) {
      setError(error instanceof Error ? error.message : 'Could not submit your cancellation.')
    } finally { setBusy(false) }
  }

  const action = view?.action === 0 ? 'Cancel Order' : view?.action === 1 ? 'Request Cancellation' : undefined
  const active = view?.history.some(entry => entry.state < 2)
  return <section aria-labelledby="order-cancellation" className="storefront-surface space-y-3 p-4 text-sm sm:p-6">
    <h2 id="order-cancellation" className="text-lg font-bold">Cancellation</h2>
    {view && <p role="status">{view.message}</p>}
    <ItemCancellation key={id} id={id} refresh={() => { setRefresh(r => r + 1); reloadOrder() }} />
    {error && <p role="alert" className="text-[var(--color-error)]">{error}</p>}
    {!view && !error && <p role="status">Checking cancellation eligibility…</p>}
    {view && (view.history.length > 0 || view.refundState >= 2 || view.processedRefund > 0) && <div className="space-y-1">
      {refundStates[view.refundState] && (view.refundState !== 1 || view.history.some(entry => entry.state === 1)) &&
        <p className="font-semibold">{refundStates[view.refundState]}</p>}
      {view.processedRefund > 0 && <p>Processed refund {money.format(view.processedRefund)}</p>}
      {!!view.requestedRefund && <p>Requested refund {money.format(view.requestedRefund)}</p>}
      {view.refundableAmount != null && <p>Remaining refundable {money.format(view.refundableAmount)}</p>}
      {view.pendingRefund > 0 && <p>Pending refund {money.format(view.pendingRefund)}</p>}
      {view.history.length > 0 && <ul aria-label="Cancellation history" className="space-y-1">
        {view.history.map(entry => <li key={entry.id} className="break-words">
          <strong>{statuses[entry.state]}</strong> · {reasons[entry.reason]} · {new Date(entry.requestedAtUtc).toLocaleDateString()}
          {entry.comment && <p>{entry.comment}</p>}{entry.decisionNote && <p>{entry.decisionNote}</p>}
        </li>)}
      </ul>}
    </div>}
    {view?.action === 2 && <Link href="/contact" className="font-semibold underline">Contact support</Link>}
    {(active || (view && view.refundState >= 6) || (!view && error)) && <button type="button" className="storefront-button-secondary" onClick={() => {
      setError('')
      if (active) reloadOrder()
      else setRefresh(value => value + 1)
    }}>Refresh status</button>}
    {action && !confirm && <button type="button" className="storefront-button-secondary" onClick={() => setConfirm(true)}>{action}</button>}
    {action && confirm && <form onSubmit={submit} className="space-y-3 rounded-lg border border-[var(--color-border)] p-3">
      <label className="grid gap-1 font-semibold">Cancellation reason
        <select name="reason" required defaultValue="" className="storefront-input">
          <option value="">Select a reason</option>
          {reasons.slice(1).map((reason, i) => <option key={reason} value={i + 1}>{reason}</option>)}
        </select>
      </label>
      <label className="grid gap-1">Comments (optional)
        <textarea name="comment" maxLength={500} className="storefront-input" />
      </label>
      <div className="flex flex-wrap gap-2">
        <button type="button" className="storefront-button-secondary" disabled={busy} onClick={() => setConfirm(false)}>Keep order</button>
        <button type="submit" className="storefront-button-primary" disabled={busy}>{busy ? 'Submitting…' : 'Confirm cancellation'}</button>
      </div>
    </form>}
  </section>
}
