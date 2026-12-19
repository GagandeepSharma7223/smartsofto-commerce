'use client'

import { useEffect, useRef, useState, type FormEvent } from 'react'
import { apiAdminCancellation, recordManualRefund, type AdminCancellation } from '@/lib/api'

const reasons = ['', 'Ordered by mistake', 'Changed mind', 'Incorrect delivery address', 'Duplicate order', 'Delivery delay', 'Other']
const statuses = ['Requested', 'Approved', 'Rejected', 'Completed']
const refundStates = ['No refund required', 'Refund required', 'Processing at Razorpay', 'Refund failed', 'Refund processed',
  'Reconciliation required', 'Submitting to Razorpay', 'Submission uncertain', 'Queued for submission']
const methods = ['', 'Cash', 'UPI', 'Cheque']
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
  const refundKey = useRef<string | undefined>(undefined)
  const recording = useRef(false)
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

  const available = view.manualReceipts?.filter(r => r.remaining > 0) ?? []
  async function record(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy || recording.current) return
    const form = event.currentTarget
    const data = new FormData(form)
    recording.current = true
    setBusy(true)
    setError('')
    try {
      refundKey.current ??= crypto.randomUUID()
      const result = await recordManualRefund(orderId, {
        requestId: refundKey.current, paymentInvoiceId: Number(data.get('receipt')),
        amount: Number(data.get('amount')), method: Number(data.get('method')),
        refundDate: String(data.get('date')), reference: String(data.get('reference')).trim(),
        reason: String(data.get('reason')).trim(), confirmed: data.get('confirmed') === 'on'
      })
      refundKey.current = undefined
      form.reset()
      setView(result)
      await onChanged()
    } catch (error) {
      setError(error instanceof Error ? error.message : 'Check the refund history before retrying.')
    } finally {
      recording.current = false
      setBusy(false)
    }
  }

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
      {!!view.requestedRefund && <div><dt>Requested</dt><dd>{money.format(view.requestedRefund)}</dd></div>}
      {view.processedRefund > 0 && <div><dt>Processed</dt><dd>{money.format(view.processedRefund)}</dd></div>}
      {view.pendingRefund > 0 && <div><dt>Pending</dt><dd>{money.format(view.pendingRefund)}</dd></div>}
    </dl>
    {view.manualHistory?.map(r => <div key={r.id} className="break-words rounded border p-2">
      <strong>Returned {money.format(r.amount)} by {methods[r.method]} on {r.refundDate}</strong>
      <p>Receipt {view.manualReceipts?.find(p => p.id === r.paymentInvoiceId)?.number} · Reference {r.reference}</p>
      <p>{r.reason} · Confirmed by {r.confirmedBy} on {new Date(r.confirmedUtc).toLocaleString()}</p>
    </div>)}
    {active?.state === 1 && view.refundState === 5 && <p>Reconcile the payment records before completing this cancellation.</p>}
    {active?.state === 1 && view.refundState === 1 && available.length > 0 &&
      <form onSubmit={record} className="space-y-3 rounded-lg border p-3">
        <strong>Record a manual refund</strong>
        <p>Only record money already returned. This action does not transfer funds.</p>
        <label className="grid gap-1">Original payment
          <select name="receipt" required className="min-w-0 rounded border p-2">
            {available.map(r => <option key={r.id} value={r.id}>{r.number} · {methods[r.method]} {r.reference} · {money.format(r.remaining)} available</option>)}
          </select>
        </label>
        <div className="grid gap-2 sm:grid-cols-2">
          <label className="grid gap-1">Amount (₹)<input name="amount" required type="number" min="0.01" step="0.01" className="min-w-0 rounded border p-2" /></label>
          <label className="grid gap-1">Refund method
            <select name="method" required defaultValue="" className="rounded border p-2">
              <option value="">Select method</option>
              {methods.slice(1).map((method, i) => <option key={method} value={i+1}>{method}</option>)}
            </select>
          </label>
          <label className="grid gap-1">Refund date<input name="date" required type="date" className="min-w-0 rounded border p-2" /></label>
          <label className="grid gap-1">Transaction or voucher reference<input name="reference" required maxLength={100} className="min-w-0 rounded border p-2" /></label>
        </div>
        <label className="grid gap-1">Reason<input name="reason" required maxLength={200} className="rounded border p-2" /></label>
        <label className="flex gap-2"><input name="confirmed" required type="checkbox" />I confirm the customer has received this amount.</label>
        <button className={button} type="submit" disabled={busy}>{busy ? 'Saving…' : 'Record refund'}</button>
      </form>}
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
