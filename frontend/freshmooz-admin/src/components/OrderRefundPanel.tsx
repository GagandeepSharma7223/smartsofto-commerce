'use client'

import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react'
import { apiAdminRefunds, RefundRequestRejected, type AdminOrderRefund } from '@/lib/api'

const states = ['Queued', 'Submitting to Razorpay', 'Processing at Razorpay', 'Submission uncertain',
  'Reconciliation required', 'Processed by Razorpay', 'Failed at Razorpay', 'Reconciled with existing refunds']
const money = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR' })
const button = 'min-h-11 rounded-md border px-3 text-sm font-semibold disabled:opacity-60'

export default function OrderRefundPanel({ orderId, onChanged, refreshVersion }: {
  orderId: number; onChanged: () => Promise<void>; refreshVersion: number
}) {
  const [view, setView] = useState<AdminOrderRefund>()
  const [confirm, setConfirm] = useState(false)
  const [busy, setBusy] = useState(false)
  const [feedback, setFeedback] = useState('')
  const [error, setError] = useState('')
  const dialog = useRef<HTMLDialogElement>(null)
  const request = useRef<{ requestId: string; amount: number | null; reason: string } | undefined>(undefined)
  const refresh = useCallback(async () => setView(await apiAdminRefunds(orderId)), [orderId])

  useEffect(() => { refresh().catch(error => setError(error.message)) }, [refresh, refreshVersion])
  useEffect(() => { if (confirm) dialog.current?.showModal() }, [confirm])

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

  return <section aria-label="Razorpay refund management" className="space-y-3 border-t pt-3 text-sm">
    <h3 className="font-semibold">Razorpay refund management</h3>
    {error && !confirm && <p role="alert" className="text-red-700">{error}</p>}
    {feedback && <p role="status">{feedback}</p>}
    {view && <>
      <dl className="flex flex-wrap gap-x-5 gap-y-2">
        <div><dt>Original capture</dt><dd>{view.capturedAmount == null ? 'Requires reconciliation' : money.format(view.capturedAmount)}</dd></div>
        <div><dt>Refunded</dt><dd>{money.format(view.processedAmount)}</dd></div>
        <div><dt>Pending</dt><dd>{money.format(view.pendingAmount)}</dd></div>
        <div><dt>Remaining</dt><dd>{view.remainingAmount == null ? 'Requires reconciliation' : money.format(view.remainingAmount)}</dd></div>
      </dl>
      {!view.submissionEnabled && <p>Outbound submission is paused. Provider reconciliation continues.</p>}
      {view.pendingAmount > 0 && <p>Wait for the pending provider refund to resolve before submitting another.</p>}
      {view.processedAmount > 0 && <p>Send the processed refund and original invoice to accounting to review any GST credit note. For a partial refund, confirm the items, delivery and tax allocation first.</p>}
      <ul className="space-y-1" aria-label="Refund requests">
        {view.intents.map(intent => <li key={intent.id} className="flex flex-wrap items-center gap-x-2 break-all">
          <strong>{states[intent.state]}</strong>
          {intent.amount != null && <span>{money.format(intent.amount)}</span>}
          {intent.providerRefundId && <span>{intent.providerRefundId}</span>}
          {intent.state <= 4 && <button disabled={busy} className={button} type="button" onClick={() => update(intent.id)}>Recheck</button>}
        </li>)}
      </ul>
      {view.intents.some(intent => intent.state === 3 || intent.state === 4) &&
        <p>Recheck the existing request before starting another refund.</p>}
    </>}
    <div className="flex flex-wrap gap-2">
      {view?.canRequest && <button type="button" className={button} disabled={busy} onClick={() => {
        setError(''); setFeedback(''); setConfirm(true)
      }}>Request refund</button>}
      <button type="button" className={button} disabled={busy} onClick={() => update()}>Refresh refunds</button>
    </div>
    {confirm && <dialog ref={dialog} aria-labelledby="refund-confirmation" className="m-auto w-[min(92vw,28rem)] rounded-xl p-4 backdrop:bg-black/40"
      onCancel={event => { event.preventDefault(); if (!busy) setConfirm(false) }}>
      <form onSubmit={submit} className="space-y-3">
        <h4 id="refund-confirmation" className="font-semibold">Confirm Razorpay refund</h4>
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
        <div className="flex flex-wrap gap-2">
          <button type="button" className={button} disabled={busy} onClick={() => setConfirm(false)}>Close</button>
          <button type="submit" className={button} disabled={busy}>{busy ? 'Recording…' : 'Confirm refund'}</button>
        </div>
      </form>
    </dialog>}
  </section>
}
