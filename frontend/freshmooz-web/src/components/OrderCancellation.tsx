'use client'

import Link from 'next/link'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { apiOrderCancellation, type CustomerCancellation } from '@/lib/api'
import { getToken } from '@/lib/auth'

const reasons = ['', 'Ordered by mistake', 'Changed mind', 'Incorrect delivery address', 'Duplicate order', 'Delivery delay', 'Other']
const statuses = ['Requested', 'Approved', 'Rejected', 'Completed']
const refundStates = ['', 'Refund required', 'Refund processing at Razorpay', 'Refund failed',
  'Refund processed', 'Refund requires reconciliation', 'Refund being submitted',
  'Refund submission being verified', 'Refund queued for submission']
const money = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR' })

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
    {error && <p role="alert" className="text-[var(--color-error)]">{error}</p>}
    {!view && !error && <p role="status">Checking cancellation eligibility…</p>}
    {view && (view.history.length > 0 || view.refundState >= 2 || view.processedRefund > 0) && <div className="space-y-1">
      {refundStates[view.refundState] && (view.refundState !== 1 || active) && <p className="font-semibold">{refundStates[view.refundState]}</p>}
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
