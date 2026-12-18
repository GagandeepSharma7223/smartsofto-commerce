'use client'

import { useEffect, useRef, useState, type FormEvent } from 'react'
import { apiAdminCancellation, type AdminCancellation } from '@/lib/api'

const reasons = ['', 'Ordered by mistake', 'Changed mind', 'Incorrect delivery address', 'Duplicate order', 'Delivery delay', 'Other']
const statuses = ['Requested', 'Approved', 'Rejected', 'Completed']
const refundStates = ['No refund required', 'Refund required', 'Processing at Razorpay', 'Refund failed', 'Refund processed',
  'Reconciliation required', 'Submitting to Razorpay', 'Submission uncertain', 'Queued for submission']
const paymentStates = ['', 'Unpaid', 'Paid', 'Partially paid']
const money = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR' })
const button = 'min-h-11 rounded-md border px-3 text-sm font-semibold disabled:opacity-60'

export default function OrderCancellationPanel({ orderId, onChanged, onActive, refreshVersion }: {
  orderId: number
  onChanged: () => Promise<void>
  onActive?: (value: boolean) => void
  refreshVersion?: number
}) {
  const [view, setView] = useState<AdminCancellation>()
  const [intent, setIntent] = useState<'start' | 'approve' | 'reject' | 'complete'>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const key = useRef<string | undefined>(undefined)
  useEffect(() => {
    let active = true
    apiAdminCancellation(orderId).then(result => {
      if (active) {
        setView(result)
        onActive?.(result.history.some(entry => entry.state < 2))
      }
    }).catch(error => { if (active) setError(error.message) })
    return () => { active = false }
  }, [orderId, onActive, refreshVersion])

  if (!view) return <p role={error ? 'alert' : 'status'} className="text-sm">{error || 'Checking cancellation eligibility…'}</p>
  const active = view.history.find(entry => entry.state < 2)
  const approvals = intent === 'start' || intent === 'approve'

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!intent || busy) return
    const form = new FormData(event.currentTarget)
    const note = String(form.get('note') || '').trim()
    const fulfillmentStopped = form.get('stopped') === 'on'
    setError('')
    setBusy(true)
    try {
      key.current ??= crypto.randomUUID()
      const result = await apiAdminCancellation(orderId, intent === 'start'
        ? { body: { requestId: key.current, reason: Number(form.get('reason')), comment: note, fulfillmentStopped } }
        : { requestId: active?.id, body: {
            decision: intent === 'approve' ? 1 : intent === 'reject' ? 2 : 3, note, fulfillmentStopped,
          } })
      setView(result)
      onActive?.(result.history.some(entry => entry.state < 2))
      key.current = undefined
      setIntent(undefined)
      await onChanged()
    } catch (error) {
      setError(error instanceof Error ? error.message : 'Cancellation could not be updated.')
    } finally { setBusy(false) }
  }

  return <section aria-label="Cancellation management" className="space-y-3 text-sm">
    <p>{view.message}</p>
    <dl className="flex flex-wrap gap-x-5 gap-y-2">
      <div><dt>Payment</dt><dd className="font-semibold">{paymentStates[view.paymentStatus]}</dd></div>
      <div><dt>Refund status</dt><dd className="font-semibold">{refundStates[view.refundState]}</dd></div>
      <div><dt>Available to refund</dt><dd className="font-semibold">{view.refundableAmount == null ? 'Requires reconciliation' : money.format(view.refundableAmount)}</dd></div>
      {view.processedRefund > 0 && <div><dt>Processed</dt><dd>{money.format(view.processedRefund)}</dd></div>}
      {view.pendingRefund > 0 && <div><dt>Pending</dt><dd>{money.format(view.pendingRefund)}</dd></div>}
    </dl>
    {view.history.length > 0 && <ul aria-label="Cancellation history" className="space-y-1">
      {view.history.map(entry => <li key={entry.id} className="break-words">
        <strong>{statuses[entry.state]}</strong> · {reasons[entry.reason]} · {new Date(entry.requestedAtUtc).toLocaleString()}
        {entry.comment && <p>{entry.comment}</p>}{entry.decisionNote && <p>{entry.decisionNote}</p>}
      </li>)}
    </ul>}
    <div className="flex flex-wrap gap-2">
      {view.adminCanInitiate && <button type="button" className={button} onClick={() => setIntent('start')}>Cancel Order</button>}
      {active?.state === 0 && <>
        <button type="button" className={button} onClick={() => setIntent('approve')}>Approve</button>
        <button type="button" className={button} onClick={() => setIntent('reject')}>Reject</button>
      </>}
      {view.canComplete && <button type="button" className={button} onClick={() => setIntent('complete')}>Finish Cancellation</button>}
    </div>
    {intent && <form key={intent} onSubmit={submit} className="space-y-2 rounded-lg border p-3">
      <p className="font-semibold">{intent === 'start' ? 'Confirm cancellation' : intent === 'approve' ? 'Confirm approval' : intent === 'reject' ? 'Confirm rejection' : 'Confirm completion'}</p>
      {intent === 'start' && <label className="grid gap-1">Cancellation reason
        <select name="reason" required defaultValue="" className="rounded border p-2">
          <option value="">Select a reason</option>
          {reasons.slice(1).map((reason, i) => <option key={reason} value={i + 1}>{reason}</option>)}
        </select>
      </label>}
      {intent !== 'complete' && <label className="grid gap-1">{intent === 'reject' ? 'Reason for rejection' : 'Comments (optional)'}
        <textarea name="note" maxLength={500} required={intent === 'reject'} className="rounded border p-2" />
      </label>}
      {approvals && view.requiresStoppedConfirmation && <label className="flex items-start gap-2">
        <input type="checkbox" name="stopped" required className="mt-1" /> Fulfillment has stopped and any delivery booking has been resolved.
      </label>}
      <div className="flex flex-wrap gap-2">
        <button type="button" disabled={busy} onClick={() => setIntent(undefined)} className={button}>Back</button>
        <button type="submit" disabled={busy} className={button}>{busy ? 'Saving…' : 'Confirm'}</button>
      </div>
    </form>}
    {error && <p role="alert" className="text-red-700">{error}</p>}
  </section>
}
