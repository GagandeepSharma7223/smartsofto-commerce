'use client'

import { useEffect, useRef, useState, type FormEvent } from 'react'
import { itemCancellation, type ItemChanges, type ItemQuote, type ItemRequest } from '@/lib/api'
import { apiAdminCancellation, recordManualRefund, type AdminCancellation } from '@/lib/api'
import { cancellationReasons as reasons, orderDateTime, orderMoney } from '@/lib/order-fulfillment'
import { orderActionButton } from './OrderFulfillmentAction'

const statuses = ['Requested', 'Approved', 'Rejected', 'Completed']
const refundStates = ['No refund required', 'Refund required', 'Processing at Razorpay', 'Refund failed', 'Refund processed',
  'Reconciliation required', 'Submitting to Razorpay', 'Submission uncertain', 'Queued for submission']
const methods = ['', 'Cash', 'UPI', 'Cheque']
const paymentStates = ['', 'Unpaid', 'Paid', 'Partially paid']
const money = orderMoney
const button = orderActionButton + ' border'
const destructive = orderActionButton + ' bg-red-700 text-white hover:bg-red-800'

function ItemCancellation({ orderId, refresh }: { orderId: number; refresh: () => void }) {
  const [data, setData] = useState<ItemChanges>()
  const [draft, setDraft] = useState<{ request: ItemRequest; quote: ItemQuote }>()
  const [message, setMessage] = useState('')
  const [saving, setSaving] = useState(false)
  const [revision, setRevision] = useState(0)
  useEffect(() => {
    let current = true

    itemCancellation(orderId).then(d => { if (current) setData(d) })
      .catch(() => { if (current) setMessage('Item cancellation information unavailable. Refresh before continuing.') })
    return () => { current = false }
  }, [orderId, revision])

  async function submit(request: ItemRequest) {
    if (saving) return
    setSaving(true)
    setMessage('')
    try {
      const result = await itemCancellation(orderId, request)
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
        {h.reconciled ? ' reconciled' : ' awaiting review'} &middot; Statutory accounting pending</>}
    </p>)}
    {pending && <p>Item cancellation awaiting staff approval. {pending.reason}</p>}
    {data && data.canChange && !pending && data.lines.length === 1 && data.history.length > 0 &&
      <p>One item remains. Use full cancellation below to remove it.</p>}
    {data && data.canChange && data.lines.length > 1 && !draft && <details>
      <summary className="cursor-pointer font-semibold">{pending ? 'Review customer request' : 'Remove unavailable product'}</summary>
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
        {pending && <button disabled={saving} type="button" onClick={() => void submit({ ...pending, reject: true })}>Reject request and keep items</button>}
      </form>
    </details>}
    {draft && q && <form className="grid gap-2 rounded border p-3" onSubmit={e => {
      e.preventDefault()
      const form = new FormData(e.currentTarget)
      void submit({ ...draft.request, confirmation: q.confirmation, stopped: form.has('stopped'), saleable: form.get('condition') === 'saleable' })
    }}>
      <strong>{q.product} &times; {q.quantity} &middot; {money.format(q.value)}</strong>
      <p>Discount adjustment {money.format(q.discountChange)} &middot; Delivery adjustment {money.format(q.deliveryChange)}</p>
      {q.deliveryChange < 0 && <p>Free delivery no longer applies.</p>}
      <p>Change in included GST {money.format(q.includedTaxChange)} &middot; Remaining {money.format(q.remaining)}</p>
      <strong>Refund {money.format(q.refund)} &middot; subject to reconciliation</strong>
      {q.approvalRequired && <>
        <label><input type="checkbox" required name="stopped" /> Preparation stopped and booking resolved</label>
        <select required name="condition" defaultValue="" aria-label="Condition">
          <option value="">Verify condition</option><option value="hold">Do not return prepared stock</option>
          <option value="saleable">Inspected and saleable</option>
        </select>
      </>}
      <button type="button" disabled={saving} onClick={() => setDraft(undefined)}>Keep items</button>
      <button type="submit" disabled={saving}>Confirm cancellation</button>
    </form>}
  </div>
}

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
    <ItemCancellation key={orderId} orderId={orderId} refresh={onChanged} />
    <p>{view.message.startsWith('Contact support') ? view.adminCanInitiate
      ? 'Review the delivery state and stop fulfillment before approving cancellation.'
      : 'Preserve the recorded fulfillment state. Review any payment or delivery discrepancy separately.' : view.message}</p>
    <dl className="flex flex-wrap gap-x-5 gap-y-2">
      <div><dt>Payment</dt><dd className="font-semibold">{paymentStates[view.paymentStatus]}</dd></div>
      <div><dt>Refund status</dt><dd className="font-semibold">{view.refundState === 1 && active?.state !== 1
        ? 'No refund due' : refundStates[view.refundState]}</dd></div>
      <div><dt>Available to refund</dt><dd className="font-semibold">{view.refundableAmount == null ? 'Requires reconciliation' : money.format(view.refundableAmount)}</dd></div>
      {!!view.requestedRefund && <div><dt>Requested</dt><dd>{money.format(view.requestedRefund)}</dd></div>}
      {view.processedRefund > 0 && <div><dt>Processed</dt><dd>{money.format(view.processedRefund)}</dd></div>}
      {view.pendingRefund > 0 && <div><dt>Pending</dt><dd>{money.format(view.pendingRefund)}</dd></div>}
    </dl>
    {view.manualHistory?.map(r => <div key={r.id} className="break-words rounded border p-2">
      <strong>Returned {money.format(r.amount)} by {methods[r.method]} on {r.refundDate}</strong>
      <p>Receipt {view.manualReceipts?.find(p => p.id === r.paymentInvoiceId)?.number} · Reference {r.reference}</p>
      <p>{r.reason} · Confirmed {orderDateTime(r.confirmedUtc)}</p>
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
        <strong>{statuses[entry.state]}</strong> · {reasons[entry.reason]} · Requested {orderDateTime(entry.requestedAtUtc)}
        {entry.decidedAtUtc && <p>{entry.state === 2 ? 'Rejected' : 'Approved'} {orderDateTime(entry.decidedAtUtc)}{entry.decidedByName && ' · ' + entry.decidedByName}</p>}
        {entry.completedAtUtc && <p>Completed {orderDateTime(entry.completedAtUtc)}</p>}
        {entry.comment && <p>{entry.comment}</p>}{entry.decisionNote && <p>{entry.decisionNote}</p>}
      </li>)}
    </ul>}
    {!intent && <div className="flex flex-wrap justify-end gap-2">
      {view.adminCanInitiate && <button type="button" className={destructive} onClick={() => setIntent('start')}>Cancel order</button>}
      {active?.state === 0 && <>
        <button type="button" className={destructive} onClick={() => setIntent('approve')}>Approve cancellation</button>
        <button type="button" className={button} onClick={() => setIntent('reject')}>Reject</button>
      </>}
      {view.canComplete && <button type="button" className={button} onClick={() => setIntent('complete')}>Finish Cancellation</button>}
    </div>}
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
      {intent !== 'reject' && view.requiresStoppedConfirmation && <label className="flex items-start gap-2">
        <input type="checkbox" name="stopped" required className="mt-1" /> Fulfillment has stopped and any delivery booking has been resolved.
      </label>}
      <div className="flex flex-wrap justify-end gap-2">
        <button type="button" disabled={busy} onClick={() => setIntent(undefined)} className={button}>{approvals ? 'Keep Order' : 'Back'}</button>
        <button type="submit" disabled={busy} className={intent === 'reject' ? button : destructive}>{busy ? 'Saving…' : 'Confirm'}</button>
      </div>
    </form>}
    {error && <p role="alert" className="text-red-700">{error}</p>}
  </section>
}
