'use client'

import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react'
import { apiAdminRefunds, RefundRequestRejected, type AdminOrderRefund } from '@/lib/api'
import { orderDateTime, orderMoney } from '@/lib/order-fulfillment'
import { OrderActionDialog, operationalOrderAction, orderActionButton } from './OrderFulfillmentAction'

const states = ['Queued', 'Submitting to Razorpay', 'Processing at Razorpay', 'Submission uncertain',
  'Reconciliation required', 'Processed by Razorpay', 'Failed at Razorpay', 'Reconciled with existing refunds']
const money = orderMoney
const button = orderActionButton + ' border'

export default function OrderRefundPanel({ orderId, orderNumber, onChanged, refreshVersion }: {
  orderId: number; orderNumber?: string; onChanged: () => Promise<void>; refreshVersion: number
}) {
  const [view, setView] = useState<AdminOrderRefund>()
  const [confirm, setConfirm] = useState(false)
  const [busy, setBusy] = useState(false)
  const [feedback, setFeedback] = useState('')
  const [error, setError] = useState('')
  const request = useRef<{ requestId: string; amount: number | null; reason: string } | undefined>(undefined)
  const refresh = useCallback(async () => setView(await apiAdminRefunds(orderId)), [orderId])

  useEffect(() => { refresh().catch(error => setError(error.message)) }, [refresh, refreshVersion])

  async function update(recheckId?: string) {
    setError('')
    setFeedback('')
    setBusy(true)
    try {
      setView(await apiAdminRefunds(orderId, undefined, recheckId))
      if (recheckId) setFeedback('Recheck scheduled. Refresh to view the provider result.')
      await onChanged()
    } catch (error) {
      setError(error instanceof Error ? error.message : 'Could not refresh refund information.')
    } finally { setBusy(false) }
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy) return
    const values = new FormData(event.currentTarget)
    const amount = values.get('amount')
    const reason = String(values.get('reason') || '').trim()
    if (!reason) { setError('Enter a refund reason.'); return }
    request.current ??= { requestId: crypto.randomUUID(), amount: amount ? Number(amount) : null, reason }
    setBusy(true)
    setError('')
    try {
      setView(await apiAdminRefunds(orderId, request.current))
      request.current = undefined
      setConfirm(false)
      setFeedback('Refund request recorded.')
      await onChanged()
    } catch (error) {
      if (error instanceof RefundRequestRejected) request.current = undefined
      setError(error instanceof Error ? error.message : 'Could not save the refund request.')
    } finally { setBusy(false) }
  }

  const queued = view?.intents.filter(intent => intent.state === 0) ?? []
  const latest = view?.intents[0]
  const queuedAmount = queued.reduce((total, intent) => total + (intent.amount ?? 0), 0)
  return <section aria-label="Razorpay refund management" className="space-y-3 text-sm">
    {!view && !error && <p role="status">Loading refund status…</p>}
    {error && !confirm && <p role="alert" className="text-red-700">{error}</p>}
    {feedback && <p role="status">{feedback}</p>}
    {view && <>
      <dl className="grid grid-cols-2 gap-x-4 gap-y-2 rounded-lg border p-3 tabular-nums">
        <div><dt>Original capture</dt><dd>{view.capturedAmount == null ? 'Requires reconciliation' : money.format(view.capturedAmount)}</dd></div>
        {latest && <div><dt>Refund requested</dt><dd>{latest.amount == null ? 'Full eligible balance' : money.format(latest.amount)}</dd></div>}
        <div><dt>Internally queued</dt><dd>{queued.some(intent => intent.amount == null) ? 'Amount pending' : money.format(queuedAmount)}</dd></div>
        <div><dt>Processing at Razorpay</dt><dd>{money.format(view.pendingAmount)}</dd></div>
        <div><dt>Completed refunds</dt><dd>{money.format(view.processedAmount)}</dd></div>
        <div><dt>Available for additional refunds</dt><dd>{view.remainingAmount == null ? 'Requires reconciliation' : money.format(view.remainingAmount)}</dd></div>
      </dl>
      {queued.length > 0 && <p className="rounded-md bg-amber-50 p-2 text-amber-900">
        {view.submissionEnabled
          ? 'The queued request is awaiting submission. It is not included in the Razorpay processing amount.'
          : 'Submission is paused. The queued request has not been sent to Razorpay. The provider total only includes requests Razorpay is processing.'}
      </p>}
      {!view.submissionEnabled && !queued.length && <p>Automatic submission is paused. Previously submitted refunds can still reconcile.</p>}
      {view.pendingAmount > 0 && <p>Wait for the pending provider refund to resolve before submitting another.</p>}
      {view.processedAmount > 0 && <p>Send the processed refund and original invoice to accounting to review any GST credit note. For a partial refund, confirm the items, delivery and tax allocation first.</p>}
      <ol className="space-y-2 border-l-2 border-slate-200 pl-3" aria-label="Refund activity">
        {view.intents.map(intent => <li key={intent.id} className="flex flex-wrap items-center gap-x-2 break-words">
          <strong>{states[intent.state]}</strong>
          {intent.amount != null && <span>{money.format(intent.amount)}</span>}
          <span className="basis-full text-xs text-slate-600">Requested {orderDateTime(intent.createdUtc)}
            {intent.lastCheckedUtc && ` · Checked ${orderDateTime(intent.lastCheckedUtc)}`}</span>
          {intent.providerRefundId && <span className="break-all">{intent.providerRefundId}</span>}
          {intent.state <= 4 && <button disabled={busy} className={button} type="button" onClick={() => update(intent.id)}>Recheck</button>}
        </li>)}
      </ol>
      {view.intents.some(intent => intent.state === 3 || intent.state === 4) &&
        <p>Recheck the existing request before starting another refund.</p>}
      {latest?.state === 6 && <p>Check the provider result and payment record before deciding whether to retry.</p>}
    </>}
    <div className="flex flex-wrap justify-end gap-2">
      {view?.canRequest && <button type="button" className={button} disabled={busy} onClick={() => {
        setError(''); setFeedback(''); setConfirm(true)
      }}>Request refund</button>}
      <button type="button" className={button} disabled={busy} onClick={() => update()}>Refresh Status</button>
    </div>
    {confirm && <OrderActionDialog title="Confirm Razorpay refund" orderNumber={orderNumber ?? 'Order #' + orderId}
      onClose={() => { if (!busy) setConfirm(false) }}>
      <form onSubmit={submit} className="space-y-3">
        <p>Leave the amount blank to refund the full eligible balance when the request is submitted.</p>
        {!view?.cancellationApproved && <label className="grid gap-1">Partial refund amount (INR)
          <input name="amount" type="number" min="0.01" step="0.01" max={view?.remainingAmount ?? undefined}
            readOnly={!!request.current} defaultValue={request.current?.amount ?? undefined} className="rounded border p-2" />
        </label>}
        <label className="grid gap-1">Refund reason
          <textarea name="reason" required maxLength={200} readOnly={!!request.current}
            defaultValue={request.current?.reason} className="rounded border p-2" />
        </label>
        {error && <p role="alert" className="text-red-700">{error}</p>}
        <div className="flex flex-wrap justify-end gap-2">
          <button type="button" className={button} disabled={busy} onClick={() => setConfirm(false)}>Cancel</button>
          <button type="submit" className={operationalOrderAction} disabled={busy}>{busy ? 'Recording…' : 'Confirm refund'}</button>
        </div>
      </form>
    </OrderActionDialog>}
  </section>
}
