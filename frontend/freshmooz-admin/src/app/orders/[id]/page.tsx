"use client"

import Link from 'next/link'
import { use, useCallback, useEffect, useState, type FormEvent, type ReactNode } from 'react'
import LoadingState from '@/components/LoadingState'
import OrderOperations from '@/components/OrderOperations'
import OrderFulfillmentAction, { OrderActionDialog, operationalOrderAction, orderActionButton } from '@/components/OrderFulfillmentAction'
import OrderCancellationPanel from '@/components/OrderCancellationPanel'
import OrderRefundPanel from '@/components/OrderRefundPanel'
import { cancellationReasons, fulfillmentFilters, fulfillmentLabel, orderPresentation, orderDateTime, orderItemCount, orderMoney } from '@/lib/order-fulfillment'
import { useClientUser } from '@/lib/auth'
import {
  apiAdminDownloadInvoicePdf, apiAdminCreateOrderAdjustment, apiAdminOrderDetails, apiAdminRecordDeliveryBooking,
  apiAdminCancellation, apiAdminRefunds, orderOperations, fetchProducts, type AdminOrderDetail,
  type AdminCancellation, type AdminOrderRefund,
} from '@/lib/api'
import { showError } from '@/lib/alert'
import { fieldClass } from '@/lib/form-ui'

const secondary = orderActionButton + ' border border-slate-300 bg-white hover:bg-slate-50'
const money = (amount: number) => orderMoney.format(amount)
type Dialog = 'delivery' | 'cancellation' | 'refund' | 'operations' | 'adjustment'

export default function AdminOrderDetailsPage({ params, searchParams }: {
  params: Promise<{ id: string }>; searchParams: Promise<{ filter?: string }>
}) {
  const id = Number(use(params).id)
  const { filter } = use(searchParams)
  const back = filter && (filter === 'Cancellations' || filter === 'Refunds' || fulfillmentFilters.some(([value]) => value === filter))
    ? '/orders?filter=' + filter : '/orders'
  const user = useClientUser()
  const admin = user?.role?.toLowerCase() === 'admin'
  const [data, setData] = useState<{ order: AdminOrderDetail; cancellation: AdminCancellation | null; refund: AdminOrderRefund | null; hold: boolean }>()
  const [error, setError] = useState('')
  const [dialog, setDialog] = useState<Dialog>()
  const [refresh, setRefresh] = useState(0)
  const [busy, setBusy] = useState(false)
  const [formError, setFormError] = useState('')
  const [photos, setPhotos] = useState<Record<string, string>>({})

  const setOperationHold = useCallback((hold: boolean) => setData(current =>
    current && current.hold !== hold ? { ...current, hold } : current), [])
  const readOrder = useCallback(async () => {
    const order = await apiAdminOrderDetails(id)
    const [cancellation, refund, hold] = await Promise.all([
      apiAdminCancellation(id).catch(() => null),
      order.paymentMethod === 'Razorpay' ? apiAdminRefunds(id).catch(() => null) : Promise.resolve(null),
      orderOperations(id).then(result => !!result.hold).catch(() => true),
    ])
    return { order, cancellation, refund, hold }
  }, [id])

  const loadOrder = useCallback(async () => {
    try {
      setData(await readOrder())
      setRefresh(version => version + 1)
      setError('')
    } catch { setError('Could not refresh this order. Reload before taking another action.') }
  }, [readOrder])

  useEffect(() => {
    if (!admin) return
    let current = true
    readOrder().then(result => { if (current) { setData(result); setError('') } })
      .catch(cause => { if (current) setError(cause.message) })
    return () => { current = false }
  }, [admin, readOrder])

  useEffect(() => {
    if (!admin) return
    let current = true
    fetchProducts().then(products => {
      if (current) setPhotos(Object.fromEntries(products.flatMap(product => product.image ? [[product.id, product.image]] : [])))
    }).catch(() => {})
    return () => { current = false }
  }, [admin])

  if (user === undefined) return <main className="p-4"><LoadingState /></main>
  if (!admin) return <main className="p-4 text-red-800">Not authorized.</main>
  if (data?.order.id !== id || error) return <main className="p-4">{error ? <p role="alert">{error}</p> : <LoadingState />}</main>

  const { order, cancellation, refund, hold } = data
  const razorpay = order.paymentMethod === 'Razorpay'
  const active = cancellation?.history.find(entry => entry.state < 2)
  const lastRefund = order.refunds[0]
  const provider = lastRefund?.status === 'pending' ? 0 : lastRefund?.status === 'failed' ? 1 : lastRefund?.status === 'processed' ? 2 : null
  const view = orderPresentation(order.status, order.invoiceStatus, active?.state, refund?.intents[0]?.state, provider)
  const held = !cancellation || hold || !!active
  const number = order.orderNumber || '#' + order.id
  const refunded = order.refunds.reduce((sum, entry) => sum + (entry.status === 'processed' ? entry.amount : 0), order.manualRefunded)
  const gst = (order.merchandiseCgst ?? 0) + (order.merchandiseSgst ?? 0) + (order.merchandiseIgst ?? 0) + (order.delivery?.includedGst ?? 0)
  const receipts = order.payments.filter(payment => payment.isReceipt)
  const verifiedPayment = order.payments.find(payment => payment.isRecordedPayment && payment.paymentMethod)
  const method = verifiedPayment?.paymentMethod
  const paymentLabel = method === 'Razorpay' ? 'Razorpay · ' + (verifiedPayment?.paymentInstrument ?? 'Online') : method
  const delivered = order.statusHistory.find(change => change.newStatus === 'Delivered')
  const activity = [
    { text: 'Order placed', date: order.createdAt, staff: undefined },
    ...order.payments.filter(payment => payment.isRecordedPayment && payment.createdAt).map(payment => ({
      text: 'Payment received' + (payment.paymentMethod ? ' · ' + payment.paymentMethod : ''), date: payment.createdAt, staff: undefined })),
    ...order.statusHistory.map(change => ({ text: change.newStatus === 'Preparing' ? 'Order accepted' : fulfillmentLabel(change.newStatus),
      date: change.changedAtUtc, staff: change.changedByName })),
    ...(cancellation?.history ?? []).flatMap(entry => [
      { text: 'Cancellation requested' + (entry.reason ? ' · ' + cancellationReasons[entry.reason] : ''), date: entry.requestedAtUtc, staff: undefined },
      { text: entry.state === 2 ? 'Cancellation rejected' : 'Cancellation approved', date: entry.decidedAtUtc, staff: entry.decidedByName },
      { text: 'Cancellation completed', date: entry.completedAtUtc, staff: undefined },
    ]),
    ...(refund?.intents ?? []).map(entry => ({ text: entry.state === 0 ? 'Refund queued' : 'Refund requested', date: entry.createdUtc, staff: undefined })),
    ...order.refunds.map(entry => ({ text: 'Razorpay refund ' + entry.status, date: entry.observedUtc, staff: undefined })),
  ].filter(entry => entry.date).sort((a, b) => Date.parse(b.date!) - Date.parse(a.date!))

  function open(target: Dialog) { setFormError(''); setDialog(target) }
  function close() { if (!busy) setDialog(undefined) }

  async function downloadDocument(documentId: number, kind: 'Invoice' | 'Receipt') {
    try {
      const pdf = await apiAdminDownloadInvoicePdf(documentId)
      const url = URL.createObjectURL(pdf)
      const link = document.createElement('a')
      link.href = url
      link.download = 'FreshMooz-' + kind + '-' + documentId + '.pdf'
      link.click()
      window.setTimeout(() => URL.revokeObjectURL(url), 1000)
    } catch { showError('Unable to download this document.') }
  }

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy) return
    const fields = new FormData(event.currentTarget)
    const value = (name: string) => String(fields.get(name) || '').trim()
    setBusy(true)
    setFormError('')
    try {
      if (dialog === 'operations') {
        const bookedAt = value('bookedAt')
        await apiAdminRecordDeliveryBooking(id, value('reference'), bookedAt ? new Date(bookedAt).toISOString() : undefined)
      } else {
        const amount = Number(value('amount'))
        if (!Number.isFinite(amount) || amount <= 0 || !value('reason')) throw new Error('Enter a positive amount and a reason.')
        await apiAdminCreateOrderAdjustment(id, { amount, type: Number(value('type')), reason: value('reason'), note: value('note') || undefined })
      }
      await loadOrder()
      setDialog(undefined)
    } catch (cause) { setFormError(cause instanceof Error ? cause.message : 'Could not save. Check the order before retrying.') }
    finally { setBusy(false) }
  }

  const primary = view.action
    ? <button type="button" className={operationalOrderAction} onClick={() => open(view.action === 'Review Request' || !razorpay ? 'cancellation' : 'refund')}>{view.action}</button>
    : !held && order.status === 'Pending' && (!razorpay || order.invoiceStatus === 'Paid')
      ? <OrderFulfillmentAction id={id} status={order.status} onUpdated={loadOrder} />
      : !held && (order.status === 'Preparing' || order.status === 'OutForDelivery')
        ? <button type="button" className={operationalOrderAction} onClick={() => open('delivery')}>{order.status === 'Preparing' ? 'Dispatch' : 'Mark Delivered'}</button>
        : order.status === 'Delivered' && order.invoiceStatus === 'Paid' && order.downloadableInvoiceId
          ? <button type="button" className={secondary} onClick={() => downloadDocument(order.downloadableInvoiceId!, 'Invoice')}>View Invoice</button>
          : !held && order.balanceDue > 0 ? <Link className={secondary} href={'/invoices?orderId=' + id}>Add Payment</Link> : null

  return <main className="mx-auto min-w-0 max-w-7xl space-y-4 px-4 py-4 text-slate-900">
    <nav aria-label="Breadcrumb" className="flex items-center gap-2 text-sm text-slate-600">
      <Link href={back} className="inline-flex items-center gap-2 font-semibold hover:underline"><i className="fa-solid fa-arrow-left" aria-hidden="true" /> Orders</Link>
      <i className="fa-solid fa-chevron-right text-[10px]" aria-hidden="true" /><span aria-current="page">{number}</span>
    </nav>
    <header className="flex flex-wrap items-start justify-between gap-3">
      <div className="min-w-0 space-y-2">
        <div className="flex flex-wrap items-center gap-2">
          <h1 className="mr-2 break-words text-2xl font-semibold text-slate-950 sm:text-3xl">Order {number}</h1>
          <Badge tone={active ? 'amber' : order.status === 'Delivered' ? 'green' : 'blue'}>{view.status}</Badge>
          {view.refund ? <Badge tone={view.refund === 'Refund Completed' ? 'green' : 'amber'}>{view.refund}</Badge>
            : <Badge tone={order.invoiceStatus === 'Paid' ? 'green' : 'gray'}>{order.invoiceStatus === 'PartiallyPaid' ? 'Partially paid' : order.invoiceStatus}</Badge>}
        </div>
        <p className="break-words text-sm text-slate-600">{[order.clientName, order.createdAt && orderDateTime(order.createdAt),
          order.items.length > 0 && orderItemCount(order.items.reduce((sum, item) => sum + item.quantity, 0))].filter(Boolean).join(' · ')}</p>
      </div>
      <div className="flex items-start gap-2">{primary}
        <details className="relative" onKeyDown={event => {
          if (event.key !== 'Escape') return
          event.currentTarget.open = false
          event.currentTarget.querySelector('summary')?.focus()
        }}>
          <summary className={secondary + ' min-w-9 cursor-pointer list-none'} aria-label="More order actions"><i className="fa-solid fa-ellipsis" aria-hidden="true" /></summary>
          <div className="absolute right-0 z-20 mt-1 grid w-48 gap-1 rounded-lg border bg-white p-1.5 text-sm shadow-md"
            onClick={event => {
              const menu = event.currentTarget.parentElement
              if (menu instanceof HTMLDetailsElement) { menu.open = false; menu.querySelector('summary')?.focus() }
            }}>
            {cancellation?.adminCanInitiate && <MenuAction onClick={() => open('cancellation')} danger>Cancel order</MenuAction>}
            {cancellation && <MenuAction onClick={() => open('cancellation')}>Items and cancellation history</MenuAction>}
            {razorpay && <MenuAction onClick={() => open('refund')}>View Refund</MenuAction>}
            {view.action && !held && order.status === 'Pending' && (!razorpay || order.invoiceStatus === 'Paid') &&
              <MenuAction onClick={() => open('delivery')}>Accept</MenuAction>}
            {view.action && !held && order.status === 'Preparing' && <MenuAction onClick={() => open('delivery')}>Dispatch</MenuAction>}
            {(order.status === 'Delivered' || !held && order.status === 'OutForDelivery') &&
              <MenuAction onClick={() => open('delivery')}>{order.status === 'Delivered' ? 'Delivery history' : 'Reassign delivery'}</MenuAction>}
            <MenuAction onClick={() => open('operations')}>Fulfillment operations</MenuAction>
            {order.status === 'Delivered' && <MenuAction onClick={() => open('adjustment')}>Add adjustment</MenuAction>}
          </div>
        </details>
      </div>
    </header>

    {active && <div role="status" className="rounded-lg border border-amber-200 bg-amber-50 px-4 py-3 text-sm text-amber-950">
      <strong>{active.state === 1 ? 'Fulfillment on hold' : 'Cancellation awaiting review'}{active.reason ? ' · ' + cancellationReasons[active.reason] : ''}</strong>
      {view.refund === 'Refund Queued' && <p className="mt-1">
        {cancellation?.requestedRefund != null ? money(cancellation.requestedRefund) + ' refund queued.' : 'Refund queued.'}
        {refund?.submissionEnabled === false && ' Submission is paused. The queued request has not been sent to Razorpay.'}
      </p>}
      {active.decidedAtUtc && <p className="mt-1">{[active.decidedByName, orderDateTime(active.decidedAtUtc)].filter(Boolean).join(' · ')}</p>}
    </div>}
    {!cancellation && <p role="alert" className="text-sm text-red-800">Could not verify cancellation status. Refresh before updating fulfillment.</p>}

    <div className="grid items-start gap-4 lg:grid-cols-[minmax(0,13fr)_minmax(0,7fr)]">
      <div className="min-w-0 space-y-4">
        <Section title="Order items" icon="box">
          {order.items.length ? <table className="w-full text-sm sm:table-fixed">
            <thead className="hidden bg-slate-50 text-slate-600 sm:table-header-group"><tr>
              <th scope="col" className="w-[44%] px-2 py-2 text-left">Product</th>
              <th scope="col" className="w-[12%] px-2 py-2 text-right">Qty</th>
              <th scope="col" className="w-[20%] px-2 py-2 text-right">Unit price</th>
              <th scope="col" className="w-[24%] px-2 py-2 text-right">Amount</th>
            </tr></thead>
            <tbody>{order.items.map(item => <tr key={item.id} className="grid grid-cols-3 gap-x-2 border-b border-slate-200 py-1.5 sm:table-row">
              <td className="col-span-3 min-w-0 break-words px-2 py-2"><div className="flex items-center gap-2">
                {photos[item.productId] ? (
                  // eslint-disable-next-line @next/next/no-img-element -- existing catalogue thumbnails are already sized by the media service
                  <img src={photos[item.productId]} width={36} height={36} loading="lazy" alt="" className="size-9 shrink-0 rounded-md object-cover" />
                ) : <i aria-hidden="true" className="fa-solid fa-box grid size-9 shrink-0 place-content-center rounded-md bg-green-50 text-green-800" />}
                <div className="min-w-0"><p className="font-semibold">{item.productName || 'Product #' + item.productId}</p>
                  {item.sku && <p className="text-xs text-slate-600">{item.sku}</p>}</div>
              </div></td>
              <td className="break-words px-2 py-1.5 tabular-nums sm:text-right"><span className="block text-xs text-slate-600 sm:hidden">Qty</span>{item.quantity.toLocaleString('en-IN')}</td>
              <td className="break-words px-2 py-1.5 tabular-nums sm:text-right"><span className="block text-xs text-slate-600 sm:hidden">Unit price</span>{money(item.unitPrice)}</td>
              <td className="break-words px-2 py-1.5 font-semibold tabular-nums sm:text-right"><span className="block text-xs font-normal text-slate-600 sm:hidden">Amount</span>
                {money(item.lineTotal)}{item.discountAmount > 0 && <small className="block font-normal text-slate-600">−{money(item.discountAmount)} discount</small>}
              </td>
            </tr>)}</tbody>
          </table> : <p className="text-sm text-slate-600">No itemized snapshot available.</p>}
          <div className="space-y-2 pt-3">
            {order.merchandiseSubtotal != null && <Row label="Merchandise subtotal" value={money(order.merchandiseSubtotal)} />}
            {!!order.merchandiseDiscount && <Row label={order.couponCode ? 'Discount · ' + order.couponCode : 'Merchandise discount'} value={'−' + money(order.merchandiseDiscount)} />}
            {order.delivery && <Row label={order.delivery.method ? order.delivery.method + ' delivery' : 'Delivery fee'} value={order.delivery.deliveryCharge ? money(order.delivery.deliveryCharge) : 'FREE'} />}
            <div className="border-t border-slate-200 pt-2"><Row strong label="Order total" value={money(order.totalAmount)} /></div>
            {order.adjustmentTotal > 0 && <><Row label="Commercial adjustments" value={'−' + money(order.adjustmentTotal)} />
              <Row label="Adjusted total" strong value={money(order.adjustedTotalAmount)} /></>}
            {gst > 0 && <details className="rounded-md bg-slate-50 px-3 py-2">
              <summary className="cursor-pointer text-sm font-semibold text-green-800">Included GST <span className="float-right tabular-nums">{money(gst)}</span></summary>
              <div className="mt-2 space-y-1 break-words">
                {!!order.merchandiseCgst && <Row label="Merchandise CGST" value={money(order.merchandiseCgst)} />}
                {!!order.merchandiseSgst && <Row label="Merchandise SGST" value={money(order.merchandiseSgst)} />}
                {!!order.merchandiseIgst && <Row label="Merchandise IGST" value={money(order.merchandiseIgst)} />}
                {order.delivery?.taxLines.map((line, index) => <Row key={index} label={'Delivery GST · ' + line.gstRate + '%' + (line.sacCode ? ' · SAC ' + line.sacCode : '')}
                  value={line.igstAmount ? 'IGST ' + money(line.igstAmount) : 'CGST ' + money(line.cgstAmount) + ' · SGST ' + money(line.sgstAmount)} />)}
              </div>
            </details>}
          </div>
        </Section>

        <Section title="Order activity" icon="clock">
          <ol className="space-y-3 border-l border-slate-200 pl-4 text-sm">
            {view.status === 'Confirmed' && <li className="font-semibold text-amber-900">Awaiting acceptance</li>}
            {activity.map((entry, index) => <li key={index} className="relative flex flex-wrap justify-between gap-x-3 gap-y-1">
              <i className="fa-solid fa-check absolute -left-[23px] top-0.5 rounded-full bg-green-50 p-0.5 text-[10px] text-green-800" aria-hidden="true" />
              <span>{entry.text}{entry.staff && ' · ' + entry.staff}</span><time className="text-xs text-slate-600" dateTime={entry.date}>{orderDateTime(entry.date)}</time>
            </li>)}
          </ol>
        </Section>
        {order.adjustments.length > 0 && <Section title="Commercial adjustments" icon="receipt">
          <ul className="space-y-2 text-sm">{order.adjustments.map(entry => <li key={entry.id} className="break-words border-b pb-2 last:border-0">
            <Row strong label={entry.type} value={money(entry.amount)} />
            <p>{entry.reason} · {orderDateTime(entry.createdUtc)}</p>{entry.note && <p>{entry.note}</p>}
            {entry.invoiceNumber && <p>Invoice {entry.invoiceNumber}</p>}
          </li>)}</ul>
        </Section>}
      </div>

      <div className="min-w-0 space-y-4">
        <Section title="Customer & delivery" icon="truck">
          <div className="space-y-1 break-words text-sm">
            {order.shippingAddress?.phone && <a className="text-green-800 underline" href={'tel:' + order.shippingAddress.phone}>{order.shippingAddress.phone}</a>}
            <AddressBlock address={order.shippingAddress} customer={order.clientName} />
            {order.billingSameAsShipping ? <p className="text-slate-600">Billing address · Same as shipping address</p>
              : order.billingAddress && <details><summary className="cursor-pointer">Billing address</summary><AddressBlock address={order.billingAddress} /></details>}
            {order.clientEmail && <details><summary className="cursor-pointer">Customer contact</summary><p>{order.clientEmail}</p>{order.clientPhone && <p>{order.clientPhone}</p>}</details>}
            {order.notes && <p>{order.notes}</p>}
          </div>
          <div className="mt-3 space-y-1 border-t border-slate-200 pt-3 text-sm">
            <p className="font-semibold">{order.delivery?.method ? order.delivery.method + ' delivery' : 'Delivery'}</p>
            {active ? <p className="text-amber-900">On hold · {view.status}</p>
              : delivered ? <p>Delivered {orderDateTime(delivered.changedAtUtc)}</p>
              : order.delivery?.window ? <p>{order.delivery.window}</p> : <p className="text-slate-600">Window not recorded</p>}
            {order.deliveryBooking && <p>Booking {order.deliveryBooking.reference} · {orderDateTime(order.deliveryBooking.bookedAtUtc)}</p>}
          </div>
        </Section>
        <Section title="Payment & documents" icon="credit-card">
          <div className="space-y-2">
            <Row label="Payment method" value={paymentLabel ?? 'Not recorded'} />
            <Row label="Amount received" value={money(order.amountPaid)} strong />
            {order.appliedCreditAmount > 0 && <Row label={order.status === 'Cancelled' ? 'Credit restored' : 'Credit applied'} value={money(order.appliedCreditAmount)} />}
            <Row label="Balance due" value={money(order.balanceDue)} />
            {cancellation?.requestedRefund != null && view.refund === 'Refund Queued' && <Row label="Refund queued" value={money(cancellation.requestedRefund)} />}
            {refunded > 0 && <Row label="Completed refunds" value={money(refunded)} />}
          </div>
          {(order.downloadableInvoiceId || receipts.length > 0) && <div className="mt-3 space-y-1 border-t border-slate-200 pt-2">
            {order.downloadableInvoiceId && <Row label="Invoice" value={<button type="button" aria-label="Download original invoice"
              className="min-h-9 font-semibold text-green-800 hover:underline" onClick={() => downloadDocument(order.downloadableInvoiceId!, 'Invoice')}>
              {order.invoiceNumber || 'Download'} <i className="fa-solid fa-download" aria-hidden="true" />
            </button>} />}
            {receipts.map(receipt => <Row key={receipt.invoiceId} label="Payment receipt" value={<button type="button"
              className="min-h-9 font-semibold text-green-800 hover:underline" onClick={() => downloadDocument(receipt.invoiceId, 'Receipt')}>
              {receipt.invoiceNumber} <i className="fa-solid fa-download" aria-hidden="true" />
            </button>} />)}
          </div>}
          {order.payments.some(payment => payment.isRecordedPayment) && <details className="mt-3 border-t border-slate-200 pt-2 text-sm">
            <summary className="cursor-pointer py-1 font-semibold text-green-800">Payment details</summary>
            {order.payments.filter(payment => payment.isRecordedPayment).map(payment => <div className="mt-2 space-y-1 break-words" key={payment.invoiceId}>
              <Row label={[payment.paymentMethod ?? 'Payment', payment.paymentInstrument].filter(Boolean).join(' · ')} value={money(payment.amount)} />
              {payment.invoiceDate && <Row label="Payment date" value={orderDateTime(payment.invoiceDate).split(',')[0]} />}
              {payment.referenceNumber && <p>Reference <span className="break-all">{payment.referenceNumber}</span></p>}
              {payment.note && <p>{payment.note}</p>}
            </div>)}
          </details>}
        </Section>
      </div>
    </div>

    {dialog && <OrderActionDialog orderNumber={number} onClose={close}
      title={dialog === 'refund' ? 'Refund details' : dialog === 'cancellation' ? 'Cancellation' : dialog === 'operations' ? 'Fulfillment operations'
        : dialog === 'adjustment' ? 'Add adjustment' : order.status === 'Pending' ? 'Accept order'
          : order.status === 'Preparing' ? 'Dispatch order' : order.status === 'OutForDelivery' ? 'Confirm delivery' : 'Delivery history'}>
      {dialog === 'delivery' && (!held || order.status === 'Delivered') && <OrderFulfillmentAction id={id} status={order.status} onUpdated={loadOrder} onClose={close} />}
      {dialog === 'operations' && <>
        <OrderOperations key={refresh} order={order} onHold={setOperationHold} />
        {!order.deliveryBooking && !held && (order.status === 'Pending' || order.status === 'Preparing') && <details className="mt-3">
          <summary className="cursor-pointer text-sm font-semibold">Record delivery booking</summary>
          <form onSubmit={save} className="grid gap-2 pt-2 text-sm">
            <label>Booking reference<input name="reference" className={fieldClass(false)} required maxLength={100} /></label>
            <label>Booking time (optional)<input name="bookedAt" className={fieldClass(false)} type="datetime-local" /></label>
            <footer className="flex justify-end"><button type="submit" className={operationalOrderAction} disabled={busy}>Save booking</button></footer>
          </form>
        </details>}
      </>}
      {dialog === 'refund' && <OrderRefundPanel orderId={id} orderNumber={number} onChanged={loadOrder} refreshVersion={refresh} />}
      {dialog === 'cancellation' && <OrderCancellationPanel orderId={id} onChanged={loadOrder} refreshVersion={refresh} />}
      {dialog === 'refund' && active && <details className="mt-3 border-t pt-3">
        <summary className="cursor-pointer text-sm font-semibold">Cancellation details</summary>
        <OrderCancellationPanel orderId={id} onChanged={loadOrder} refreshVersion={refresh} />
      </details>}
      {dialog === 'adjustment' && <form className="grid gap-3 text-sm" onSubmit={save}>
        <p>Commercial adjustments only. Statutory GST credit notes require separate approval.</p>
        <label>Type<select name="type" className={fieldClass(false)}><option value="1">Discount</option>
          <option value="2">Commercial credit (non-statutory)</option><option value="3">Adjustment</option></select></label>
        <label>Amount (₹)<input name="amount" className={fieldClass(false)} type="number" required min="0.01" step="0.01" /></label>
        <label>Reason<input name="reason" className={fieldClass(false)} required /></label>
        <label>Note<textarea name="note" className={fieldClass(false)} rows={3} /></label>
        <footer className="flex justify-end gap-2"><button type="button" disabled={busy} className={secondary} onClick={close}>Cancel</button>
          <button type="submit" disabled={busy} className={operationalOrderAction}>{busy ? 'Saving…' : 'Save adjustment'}</button></footer>
      </form>}
      {formError && <p role="alert" className="mt-2 text-sm text-red-800">{formError}</p>}
    </OrderActionDialog>}
  </main>
}

function AddressBlock({ address, customer }: { address?: AdminOrderDetail['shippingAddress']; customer?: string | null }) {
  if (!address) return <p className="text-slate-600">Address not recorded.</p>
  const lines = address as typeof address & { line1?: string; line2?: string }
  return <address className="break-words not-italic">{address.name && address.name.trim().toLowerCase() !== customer?.trim().toLowerCase() && <p>{address.name}</p>}
    <p>{[lines.line1 || address.addressLine1, lines.line2 || address.addressLine2].filter(Boolean).join(', ')}</p>
    <p>{[address.city, address.state, address.postalCode, address.country].filter(Boolean).join(', ')}</p>
  </address>
}

function Section({ title, icon, children }: { title: string; icon: string; children: ReactNode }) {
  return <section className="min-w-0 rounded-xl border border-slate-200 bg-white p-4 text-left">
    <h2 className="mb-3 flex items-center gap-2 text-left text-base font-semibold text-slate-950 sm:text-lg">
      <i className={'fa-solid fa-' + icon + ' text-sm text-green-800'} aria-hidden="true" />{title}</h2>
    {children}
  </section>
}

function Row({ label, value, strong }: { label: string; value: ReactNode; strong?: boolean }) {
  return <div className={'flex items-baseline justify-between gap-3 text-sm ' + (strong ? 'font-semibold' : '')}>
    <span className={strong ? '' : 'text-slate-600'}>{label}</span><span className="min-w-0 break-words text-right tabular-nums">{value}</span>
  </div>
}

function Badge({ children, tone }: { children: ReactNode; tone: 'amber' | 'green' | 'blue' | 'gray' }) {
  const colors = { amber: 'bg-amber-100 text-amber-900', green: 'bg-green-100 text-green-900',
    blue: 'bg-blue-100 text-blue-900', gray: 'bg-slate-100 text-slate-700' }
  return <span className={'rounded-full px-2.5 py-1 text-xs font-semibold ' + colors[tone]}>{children}</span>
}

function MenuAction({ children, onClick, danger }: { children: ReactNode; onClick: () => void; danger?: boolean }) {
  return <button type="button" onClick={onClick} className={'rounded-md px-2 py-2 text-left hover:bg-slate-100' + (danger ? ' text-red-800' : '')}>{children}</button>
}
