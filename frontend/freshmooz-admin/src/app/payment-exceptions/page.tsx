'use client'

import Link from 'next/link'
import { useEffect, useRef, useState } from 'react'
import { paymentExceptions, resolvePayment, type PaymentException } from '@/lib/api'
import { useClientUser } from '@/lib/auth'

const label: Record<string, string> = {
  requestRefund: 'Request remaining refund', refundRequested: 'Refund requested · awaiting provider evidence',
  pending: 'Awaiting payment', verifying: 'Verification in progress', captured: 'Captured • no order',
  completed: 'Order created', refunded: 'Refunded', refundPending: 'Refund pending', unsent: 'Never sent to gateway',
  failed: 'Unsuccessful payment', assistance: 'Needs investigation', financialReview: 'Financial review • fulfillment held',
  stock: 'Insufficient stock', released: 'Reservation released', check: 'Recheck', retry: 'Retry fulfillment',
  resume: 'Resume checkout', payable: 'Original checkout available', release: 'Release reservation'
}
const button = 'min-h-11 rounded-md border px-3 py-2 text-sm font-medium disabled:opacity-50'
const money = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR' })

export default function PaymentExceptions() {
  const user = useClientUser()
  const admin = user?.role?.toLowerCase() === 'admin'
  const [search, setSearch] = useState('')
  const [resolved, setResolved] = useState(false)
  const [offset, setOffset] = useState(0)
  const [version, refresh] = useState(0)
  const [rows, setRows] = useState<PaymentException[]>()
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState('')
  const locked = useRef(false)
  useEffect(() => {
    if (!admin) return
    const controller = new AbortController()
    paymentExceptions(search, resolved, offset, controller.signal)
      .then(data => { if (!controller.signal.aborted) setRows(data) })
      .catch(() => { if (!controller.signal.aborted) setMessage('Could not load payment exceptions. Refresh to retry.') })
    return () => controller.abort()
  }, [admin, search, resolved, offset, version])

  async function act(row: PaymentException, action: Parameters<typeof resolvePayment>[1]) {
    if (locked.current) return
    if (action === 'financialReview' && !window.confirm('Hold fulfillment for this capture and refer it for financial review? This does not submit a refund. The hold cannot be undone here.')) return
    if (action === 'requestRefund' && !window.confirm('Record a request for the full verified remaining amount? The case stays on hold. No money is sent by this action.')) return
    if (action === 'retry' && !window.confirm('Retry creating the order using the original paid checkout?')) return
    locked.current = true
    setBusy(true)
    setMessage('')
    try {
      const result = await resolvePayment(row.id, action)
      setMessage(result.orderId ? 'Recovered order #' + result.orderId + '. View it under Resolved.' : label[result.status] || 'Payment updated.')
    } catch (error) { setMessage(error instanceof Error ? error.message : 'Recheck payment before continuing.') }
    finally { locked.current = false; setBusy(false); refresh(v => v + 1) }
  }

  if (!admin) return <main className="p-6">Administrator access required.</main>
  return <main className="mx-auto max-w-5xl space-y-4 p-4 sm:p-6">
    <Link className="text-sm underline" href="/orders">Back to orders</Link>
    <h1 className="text-2xl font-semibold">Payment exceptions</h1>
    <p className="text-sm text-slate-600">Review captured payments first. Recheck verifies the gateway record. Only retry fulfillment when the order can be supplied.</p>
    <form className="flex flex-wrap gap-2" onSubmit={e => {
      e.preventDefault()
      const form = new FormData(e.currentTarget)
      setSearch(String(form.get('search')).trim())
      setResolved(form.get('view') === 'resolved')
      setRows(undefined); setOffset(0); setMessage(''); refresh(v => v + 1)
    }}>
      <input className="min-w-0 flex-1 rounded-md border px-3" name="search" aria-label="Customer or reference" placeholder="Customer or reference" maxLength={100} />
      <select className={button} name="view" aria-label="Status"><option>Open</option><option value="resolved">Resolved</option></select>
      <button className={button} disabled={busy}>Search / refresh</button>
    </form>
    <p role="status">{message || (!rows ? 'Loading…' : !rows.length ? 'No matching payments.' : '')}</p>
    {rows?.map(row => <article key={row.id} className="space-y-2 rounded-xl border bg-white p-4 text-sm">
      <div className="flex flex-wrap justify-between gap-2 font-semibold">
        <h2>{row.customer || 'Customer'} · {money.format(row.amountPaise / 100)}</h2>
        <span>{label[row.status] || row.status}</span>
      </div>
      <p>{new Date(row.createdUtc).toLocaleString('en-IN')} · Checkout <span className="break-all">{row.id}</span></p>
      <p className="break-all">{row.gatewayOrderId} {row.paymentId && ' · Capture ' + row.paymentId}</p>
      {row.paymentId && <p>Processed {money.format(row.refundedPaise / 100)} · Pending {money.format(row.pendingPaise / 100)} · Remaining after pending {money.format((row.amountPaise - row.refundedPaise - row.pendingPaise) / 100)}</p>}
      {row.hasFailedRefund && row.status !== 'refunded' && <p>A refund attempt failed. Recheck Razorpay before any further action.</p>}
      {!!row.requestedPaise && <p>Original refund request {money.format(row.requestedPaise / 100)}</p>}
      {row.status === 'refundRequested' && <p>Fulfillment held. Verify the current balance in Razorpay before an authorized external refund. If a submission is uncertain, recheck it before taking further action.</p>}
      {row.orderId && <Link className="underline" href={'/orders/' + row.orderId}>{row.orderNumber || 'View order'}</Link>}
      {row.history.length > 0 && <details><summary className="cursor-pointer">History · {label[row.history[0].outcome]}</summary>
        {row.history.map((step, index) => <p key={index} className="break-words py-1">{new Date(step.createdUtc).toLocaleString('en-IN')} · {label[step.action]} · {label[step.outcome]} · {step.actorId}</p>)}
      </details>}
      {row.status === 'financialReview' && <p>Keep on hold pending verified financial resolution. No automated refund has been requested.</p>}
      {!resolved && <div className="flex flex-wrap gap-2">
        <button disabled={busy} className={button} onClick={() => act(row, 'check')}>Recheck payment</button>
        {row.status === 'unsent' && <button disabled={busy} className={button} onClick={() => act(row, 'release')}>Release unsent reservation</button>}
        {row.status === 'financialReview' && <button disabled={busy} className={button} onClick={() => act(row, 'requestRefund')}>Request remaining refund</button>}
        {row.paymentId && !['financialReview', 'refundRequested', 'refundPending'].includes(row.status) && <>
          <button disabled={busy} className={button + ' bg-[#264924] text-white'} onClick={() => act(row, 'retry')}>Retry fulfillment</button>
          <button disabled={busy} className={button} onClick={() => act(row, 'financialReview')}>Refer for financial review</button>
        </>}
      </div>}
    </article>)}
    <div className="flex gap-2">
      {offset > 0 && <button className={button} onClick={() => setOffset(offset - 50)}>Previous</button>}
      {rows?.length === 50 && <button className={button} onClick={() => setOffset(offset + 50)}>Next</button>}
    </div>
  </main>
}
