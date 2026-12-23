"use client"

import Link from 'next/link'
import { use, useCallback, useEffect, useState } from 'react'
import LoadingState from '@/components/LoadingState'
import OrderOperations from '@/components/OrderOperations'
import OrderFulfillmentAction, { OrderActionDialog, operationalOrderAction, orderActionButton } from '@/components/OrderFulfillmentAction'
import OrderCancellationPanel from '@/components/OrderCancellationPanel'
import OrderRefundPanel from '@/components/OrderRefundPanel'
import { fulfillmentLabel } from '@/lib/order-fulfillment'
import { useClientUser, getToken } from '@/lib/auth'
import { apiAdminDownloadInvoicePdf, apiAdminCreateOrderAdjustment, apiAdminOrderDetails, apiAdminRecordDeliveryBooking, type AdminOrderDetail } from '@/lib/api'
import { showError, showSuccess } from '@/lib/alert'
import { FieldError, fieldClass } from '@/lib/form-ui'

const adjustmentTypes = [
  { value: '1', label: 'Discount' },
  { value: '2', label: 'Commercial credit (non-statutory)' },
  { value: '3', label: 'Adjustment' },
] as const
const inr = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR', minimumFractionDigits: 0 })
const businessDate = new Intl.DateTimeFormat('en-IN', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'Asia/Kolkata' })
const businessTime = new Intl.DateTimeFormat('en-IN', { day: 'numeric', month: 'short', year: 'numeric',
  hour: '2-digit', minute: '2-digit', timeZone: 'Asia/Kolkata' })

type AdjustmentForm = {
  amount: string
  type: string
  reason: string
  note: string
}

type AdjustmentErrors = {
  amount?: string
  reason?: string
}

const emptyAdjustmentForm: AdjustmentForm = {
  amount: '',
  type: '1',
  reason: '',
  note: '',
}

export default function AdminOrderDetailsPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = use(params)
  const user = useClientUser()
  const [order, setOrder] = useState<AdminOrderDetail | null>(null)
  const [err, setErr] = useState<string | null>(null)
  const [cancellationActive, setCancellationActive] = useState(false)
  const [held, setHeld] = useState(true)
  const [orderRefresh, setOrderRefresh] = useState(0)
  const [deliveryOpen, setDeliveryOpen] = useState(false)
  const [bookingSaving, setBookingSaving] = useState(false)
  const [bookingError, setBookingError] = useState('')
  const [adjustmentOpen, setAdjustmentOpen] = useState(false)
  const [adjustmentSaving, setAdjustmentSaving] = useState(false)
  const [adjustmentForm, setAdjustmentForm] = useState<AdjustmentForm>(emptyAdjustmentForm)
  const [adjustmentErrors, setAdjustmentErrors] = useState<AdjustmentErrors>({})

  const loadOrder = useCallback(async () => {
    try {
      setErr(null)
      const data = await apiAdminOrderDetails(Number(id), getToken() || undefined)
      setOrder(data)
      setOrderRefresh(value => value + 1)
    } catch (e: any) {
      setErr(e?.message || 'Failed to load order details')
      setOrder(null)
    }
  }, [id])

  useEffect(() => {
    let active = true
    async function load() {
      try {
        setErr(null)
        const data = await apiAdminOrderDetails(Number(id), getToken() || undefined)
        if (active) setOrder(data)
      } catch (e: any) {
        if (active) {
          setErr(e?.message || 'Failed to load order details')
          setOrder(null)
        }
      }
    }
    if (user && user.role?.toLowerCase() === 'admin') {
      load()
    }
    return () => {
      active = false
    }
  }, [id, user])

  if (user === undefined) {
    return <Shell><LoadingState /></Shell>
  }

  if (!user || user.role?.toLowerCase() !== 'admin') {
    return <Shell><div className="text-red-600">Not authorized.</div></Shell>
  }

  if (err) {
    return <Shell><div className="text-red-600">{err}</div></Shell>
  }

  if (!order) {
    return <Shell><LoadingState /></Shell>
  }

  async function downloadDocument(id: number, kind: 'Invoice' | 'Receipt') {
    try {
      const pdf = await apiAdminDownloadInvoicePdf(id)
      const url = URL.createObjectURL(pdf)
      const link = document.createElement('a')
      link.href = url
      link.download = `FreshMooz-${kind}-${id}.pdf`
      link.click()
      window.setTimeout(() => URL.revokeObjectURL(url), 1000)
    } catch { showError('Unable to download this document.') }
  }

  const syntheticOrderPayment = !order.payments.length && order.amountPaid > 0
    ? [{
        isReceipt: false,
        invoiceId: order.invoiceId || 0,
        invoiceNumber: order.invoiceNumber || '',
        amount: order.amountPaid,
        paymentMethod: order.paymentMethod,
        status: order.invoiceStatus,
        referenceNumber: '',
        note: '',
        isRecordedPayment: false,
        invoiceDate: order.orderDate,
        createdAt: order.createdAt,
      }]
    : []
  const paymentList = order.payments.length > 0 ? order.payments : syntheticOrderPayment
  const hasPayments = paymentList.length > 0
  const refundedAmount = order.refunds.reduce((total, refund) =>
    refund.status === 'processed' ? total + refund.amount : total, order.manualRefunded)
  const settledWithoutPayments = !hasPayments && order.settledAmount > 0
  const itemCount = order.items.length
  const totalQty = order.items.reduce((sum, item) => sum + Number(item.quantity || 0), 0)


  const openAdjustmentModal = () => {
    if (order.status !== 'Delivered') return
    setAdjustmentForm(emptyAdjustmentForm)
    setAdjustmentErrors({})
    setAdjustmentOpen(true)
  }

  const closeAdjustmentModal = () => {
    if (adjustmentSaving) return
    setAdjustmentOpen(false)
    setAdjustmentErrors({})
  }

  const saveAdjustment = async () => {
    const amount = Number(adjustmentForm.amount)
    const nextErrors: AdjustmentErrors = {}
    if (!Number.isFinite(amount) || amount <= 0) {
      nextErrors.amount = 'Amount must be greater than 0.'
    }
    if (!adjustmentForm.reason.trim()) {
      nextErrors.reason = 'Reason is required.'
    }
    setAdjustmentErrors(nextErrors)
    if (Object.keys(nextErrors).length > 0) return

    try {
      setAdjustmentSaving(true)
      await apiAdminCreateOrderAdjustment(
        order.id,
        {
          amount,
          type: Number(adjustmentForm.type),
          reason: adjustmentForm.reason.trim(),
          note: adjustmentForm.note.trim() || undefined,
        },
        getToken() || undefined
      )
      await loadOrder()
      setAdjustmentOpen(false)
      setAdjustmentForm(emptyAdjustmentForm)
      setAdjustmentErrors({})
      await showSuccess('Adjustment recorded successfully')
    } catch (e: any) {
      await showError(e?.message || 'Failed to create adjustment', 'Adjustment failed')
    } finally {
      setAdjustmentSaving(false)
    }
  }

  return (
    <Shell>
      <div className="space-y-3">
        <div className="rounded-lg border bg-white px-3 py-3">
          <div className="flex flex-col gap-4 lg:flex-row lg:items-start lg:justify-between">
            <div className="min-w-0">
              <h1 className="text-xl font-semibold text-slate-950">Order {order.orderNumber || `#${order.id}`}</h1>
              <div className="mt-2 flex flex-col gap-1 text-sm text-slate-600 sm:flex-row sm:flex-wrap sm:items-center sm:gap-4">
                <span><strong className="text-slate-900">Client:</strong> {order.clientName || '-'}</span>
                <span><strong className="text-slate-900">Business date:</strong> {formatDate(order.orderDate)}</span>
                <span><strong className="text-slate-900">Created:</strong> {formatDateTime(order.createdAt)}</span>
              </div>
            </div>

            <div className="flex flex-col items-stretch gap-3 lg:items-end">
              <div className="flex flex-wrap gap-2 lg:justify-end">
                <Badge tone={getOrderTone(order.status)}>{fulfillmentLabel(order.status, order.invoiceStatus)}</Badge>
                <Badge tone={getInvoiceTone(order.invoiceStatus)}>{order.invoiceStatus}</Badge>
              </div>
              {!held && !cancellationActive && order.status === 'Pending' &&
                <OrderFulfillmentAction id={order.id} status={order.status} onUpdated={loadOrder} />}
              {!held && !cancellationActive && (order.status === 'Preparing' || order.status === 'OutForDelivery') &&
                <button type="button" className={operationalOrderAction} onClick={() => setDeliveryOpen(true)}>
                  {order.status === 'Preparing' ? 'Dispatch' : 'Mark Delivered'}
                </button>}
              {order.status === 'Delivered' && <button type="button" className={orderActionButton + ' border'}
                onClick={() => setDeliveryOpen(true)}>Delivery history</button>}
              <div className="flex flex-wrap gap-2 lg:justify-end">
                {!cancellationActive && order.balanceDue > 0 && <Link href={`/invoices?orderId=${order.id}`} className="inline-flex items-center justify-center rounded-lg border border-[#cfe8f6] px-3 py-2 text-sm font-medium text-[#2B7CBF] hover:bg-[#e8f6fd]">
                  Add Payment
                </Link>}
              </div>
            </div>
          </div>
        </div>

        {deliveryOpen && <OrderActionDialog orderNumber={order.orderNumber || '#' + order.id} onClose={() => setDeliveryOpen(false)}
          title={order.status === 'Preparing' ? 'Dispatch order' : order.status === 'OutForDelivery' ? 'Confirm delivery' : 'Delivery history'}>
          <OrderFulfillmentAction id={order.id} status={order.status} onUpdated={loadOrder} onClose={() => setDeliveryOpen(false)} />
        </OrderActionDialog>}
        <div id="cancellation-and-refund" className="scroll-mt-28">
        <SummaryCard title="Cancellation">
          <OrderCancellationPanel key={order.id} orderId={order.id} onChanged={loadOrder} onActive={setCancellationActive} refreshVersion={orderRefresh} />
          {order.paymentMethod?.toLowerCase() === 'razorpay' && <OrderRefundPanel key={`refund-${order.id}`} orderId={order.id}
            onChanged={loadOrder} refreshVersion={orderRefresh} />}
        </SummaryCard>
        </div>

        <SummaryCard title="Fulfillment">
          <OrderOperations key={orderRefresh} order={order} onHold={setHeld} />
          {order.deliveryBooking ? (
            <p className="text-sm text-slate-700">Booking {order.deliveryBooking.reference} · {formatDateTime(order.deliveryBooking.bookedAtUtc)}</p>
          ) : !held && !cancellationActive && (order.status === 'Pending' || order.status === 'Preparing') && (
            <details>
              <summary className="cursor-pointer py-2 text-sm font-semibold">Record delivery booking</summary>
              <form className="mt-2 flex flex-wrap items-end gap-3" onSubmit={async event => {
                event.preventDefault()
                const data = new FormData(event.currentTarget)
                const bookedAt = String(data.get('bookedAt') || '')
                setBookingSaving(true)
                setBookingError('')
                try {
                  await apiAdminRecordDeliveryBooking(order.id, String(data.get('reference')).trim(),
                    bookedAt ? new Date(bookedAt).toISOString() : undefined)
                  await loadOrder()
                } catch (error) {
                  setBookingError(error instanceof Error ? error.message : 'Could not save delivery booking.')
                } finally {
                  setBookingSaving(false)
                }
              }}>
                <label className="grid gap-1 text-sm">Booking reference
                  <input className={fieldClass(false)} name="reference" required maxLength={100} />
                </label>
                <label className="grid gap-1 text-sm">Booking time (optional)
                  <input className={fieldClass(false)} name="bookedAt" type="datetime-local" />
                </label>
                <button type="submit" disabled={bookingSaving} className="min-h-11 rounded-md border px-3 text-sm font-semibold disabled:opacity-60">
                  {bookingSaving ? 'Saving…' : 'Save booking'}
                </button>
                {bookingError && <p role="alert" className="w-full text-sm text-red-700">{bookingError}</p>}
              </form>
            </details>
          )}
          {order.statusHistory.length > 0 ? (
            <ol aria-label="Fulfillment history" className="space-y-2 border-l-2 border-slate-200 pl-3 text-sm text-slate-700">
              {order.statusHistory.map(change => (
                <li key={change.newStatus}>{fulfillmentLabel(change.previousStatus)} → {fulfillmentLabel(change.newStatus)}
                  {' · '}<time dateTime={change.changedAtUtc}>{formatDateTime(change.changedAtUtc)}</time>
                  {change.changedByName && <span> · {change.changedByName}</span>}
                </li>
              ))}
            </ol>
          ) : <p className="text-sm text-slate-500">No fulfillment updates recorded.</p>}
        </SummaryCard>

        <div className="grid items-start gap-3 lg:grid-cols-3">
          <SummaryCard title="Order Summary">
            <StatRow label="Items" value={`${itemCount} lines`} />
            <StatRow label="Total quantity" value={formatQty(totalQty)} />
            {order.merchandiseSubtotal != null && <StatRow label="Merchandise subtotal" value={formatInr(order.merchandiseSubtotal)} />}
            {order.couponCode && <StatRow label="Coupon" value={order.couponCode} />}
            {!!order.merchandiseDiscount && <StatRow label="Merchandise discount" value={`−${formatInr(order.merchandiseDiscount)}`} />}
            {!!order.merchandiseCgst && <StatRow label="Merchandise CGST (included)" value={formatInr(order.merchandiseCgst)} />}
            {!!order.merchandiseSgst && <StatRow label="Merchandise SGST (included)" value={formatInr(order.merchandiseSgst)} />}
            {!!order.merchandiseIgst && <StatRow label="Merchandise IGST (included)" value={formatInr(order.merchandiseIgst)} />}
            {order.delivery && <>
              <StatRow label={order.delivery.method ? order.delivery.method + ' delivery (GST inclusive)' : 'Delivery (GST inclusive)'} value={formatInr(order.delivery.deliveryCharge)} />
              {order.delivery.window && <StatRow label="Delivery window" value={order.delivery.window} />}
              {order.delivery.taxLines.map(line => (
                <StatRow key={line.gstRate} label={`Delivery GST ${line.gstRate}%${line.sacCode ? ' · SAC ' + line.sacCode : ' · proportional'}`}
                  value={line.igstAmount ? `IGST ${formatInr(line.igstAmount)}`
                    : `CGST ${formatInr(line.cgstAmount)} · SGST ${formatInr(line.sgstAmount)}`} />
              ))}
            </>}
            <StatRow label="Original total" value={formatInr(order.totalAmount)} strong />
            {order.adjustmentTotal > 0 && <StatRow label="Commercial adjustments" value={`−${formatInr(order.adjustmentTotal)}`} />}
            {order.adjustmentTotal > 0 && <StatRow label="Adjusted total" value={formatInr(order.adjustedTotalAmount)} strong />}
          </SummaryCard>

          <SummaryCard title="Payment Summary">
            <StatRow label="Payments received" value={formatInr(order.amountPaid)} />
            {refundedAmount > 0 && <StatRow label="Processed refunds" value={formatInr(refundedAmount)} />}
            {refundedAmount > 0 && <StatRow label="Net received" value={formatInr(order.amountPaid - refundedAmount)} />}
            <StatRow label={order.status === 'Cancelled' ? 'Credit restored' : 'Credit applied'} value={formatInr(order.appliedCreditAmount)} />
            <StatRow label="Original settlement" value={formatInr(order.settledAmount)} strong />
            <StatRow label="Balance" value={formatInr(order.balanceDue)} strong />
          </SummaryCard>

          <SummaryCard title="Client Summary">
            <StatRow label="Name" value={order.clientName || '-'} />
            <StatRow label="Phone" value={order.clientPhone || '-'} />
            <StatRow label="Email" value={order.clientEmail || '-'} />
            <StatRow label="Notes" value={order.notes || '-'} multiline />
          </SummaryCard>
        </div>

        <div className="grid items-start gap-3 xl:grid-cols-[minmax(0,1.7fr)_minmax(0,1fr)]">
          <Section title="Items">
            <div className="min-w-0">
              <table className="w-full text-sm sm:table-fixed">
                <thead className="hidden bg-slate-50 text-slate-700 sm:table-header-group">
                  <tr>
                    <th className="px-3 py-2 text-left font-semibold">Product</th>
                    <th className="px-3 py-2 text-left font-semibold">SKU</th>
                    <th className="px-3 py-2 text-right font-semibold">Qty</th>
                    <th className="px-3 py-2 text-right font-semibold">Unit Price</th>
                    <th className="px-3 py-2 text-right font-semibold">Discount</th>
                    <th className="px-3 py-2 text-right font-semibold">Line Total</th>
                  </tr>
                </thead>
                <tbody>
                  {order.items.map((item) => (
                    <tr key={item.id} className="grid grid-cols-2 border-t border-slate-100 py-1 align-top sm:table-row sm:py-0">
                      <td className="min-w-0 break-words px-2 py-1.5 font-medium text-slate-900">{item.productName || `Product #${item.productId}`}</td>
                      <td className="min-w-0 break-words px-2 py-1.5 text-slate-500"><span className="sm:hidden">SKU </span>{item.sku || '-'}</td>
                      <td className="px-2 py-1.5 font-medium tabular-nums sm:text-right"><span className="sm:hidden">Qty </span>{formatQty(item.quantity)}</td>
                      <td className="break-words px-2 py-1.5 font-medium tabular-nums sm:text-right"><span className="sm:hidden">Each </span>{formatInr(item.unitPrice)}</td>
                      <td className="break-words px-2 py-1.5 text-slate-600 tabular-nums sm:text-right"><span className="sm:hidden">Discount </span>{formatInr(item.discountAmount)}</td>
                      <td className="break-words px-2 py-1.5 font-semibold tabular-nums sm:text-right"><span className="sm:hidden">Total </span>{formatInr(item.lineTotal)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </Section>

          <div className="space-y-4">
            <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-1">
              <Section title="Shipping Address" compact>
                <AddressBlock address={order.shippingAddress} />
                <StatRow label="Delivery phone" value={order.shippingAddress?.phone || 'Not recorded'} />
              </Section>
              <Section title="Billing Address" compact>
                {order.billingSameAsShipping ? <p className="text-sm text-slate-600">Same as shipping address</p>
                  : <AddressBlock address={order.billingAddress} />}
              </Section>
            </div>

            <Section title="Invoice Summary" compact>
              <StatRow label="Invoice" value={order.invoiceNumber || '-'} />
              <StatRow label="Invoice date" value={formatDate(order.invoiceDate)} />
              <StatRow label="Original total" value={formatInr(order.totalAmount)} strong />
              {order.downloadableInvoiceId && <button className="min-h-10 text-sm font-semibold underline" onClick={() => downloadDocument(order.downloadableInvoiceId!, 'Invoice')}>Download original invoice</button>}
              <StatRow label="Original settlement" value={formatInr(order.settledAmount)} />
              <StatRow label="Balance" value={formatInr(order.balanceDue)} strong />
            </Section>
          </div>
        </div>

        <div className="grid items-start gap-3 xl:grid-cols-2">
          <Section title="Payments">
            {hasPayments ? (
              <div className="space-y-3">
                {paymentList.map((payment) => (
                  <div key={payment.invoiceId} className="rounded-lg border border-slate-200 px-3 py-3 text-sm">
                    <div className="flex flex-col gap-1 sm:flex-row sm:items-center sm:justify-between">
                      <div className="font-semibold text-slate-900">{formatInr(payment.amount)}
                        {payment.paymentMethod && ` · ${payment.paymentMethod === 'Razorpay' ? 'Online via Razorpay' : payment.paymentMethod}`}
                      </div>
                      {payment.isRecordedPayment && payment.createdAt && <div className="text-xs text-slate-500">Recorded {formatDateTime(payment.createdAt)}</div>}
                    </div>
                    {payment.isReceipt ? <button type="button" className="min-h-10 font-medium underline" onClick={() => downloadDocument(payment.invoiceId, 'Receipt')}>
                      Payment receipt {payment.invoiceNumber}
                    </button> : <p>Settlement record · {payment.invoiceNumber}</p>}
                    {payment.isRecordedPayment && payment.invoiceDate && <div className="mt-1 text-slate-500">Payment date {formatDate(payment.invoiceDate)}</div>}
                    {payment.referenceNumber && <div className="mt-1 text-slate-500">Reference {payment.referenceNumber}</div>}
                    {payment.note && <div className="mt-1 text-slate-500">{payment.note}</div>}
                  </div>
                ))}
              </div>
            ) : (
              <div className="rounded-lg border border-dashed border-slate-200 bg-slate-50 px-4 py-4 text-sm text-slate-600">
                <div>No payment records found for this order.</div>
                {settledWithoutPayments && (
                  <div className="mt-2 text-slate-500">Settlement recorded on the order.</div>
                )}
                {!cancellationActive && order.balanceDue > 0 && <div className="mt-3">
                  <Link href={`/invoices?orderId=${order.id}`} className="inline-flex rounded-lg border border-[#cfe8f6] px-3 py-2 text-sm font-medium text-[#2B7CBF] hover:bg-[#e8f6fd]">
                    Add Payment
                  </Link>
                </div>}
              </div>
            )}
          </Section>

          {order.refunds.length > 0 && (
            <Section title="Razorpay refunds">
              <div className="space-y-3">
                {order.refunds.map((refund) => (
                  <div key={refund.reference} className="rounded-lg border border-slate-200 px-3 py-3 text-sm">
                    <div className="flex flex-wrap justify-between gap-2 font-semibold text-slate-900">
                      <span>{formatInr(refund.amount)}</span>
                      <span className="capitalize">{refund.status}</span>
                    </div>
                    <div className="mt-1 text-slate-500">{refund.reference}</div>
                    <div className="mt-1 text-xs text-slate-500">Status recorded {formatDateTime(refund.observedUtc)}</div>
                  </div>
                ))}
              </div>
            </Section>
          )}

          <Section title="Adjustments">
            <div className="mb-3 flex items-center justify-between gap-3">
              <div className="text-sm text-slate-500">Commercial adjustments only. Statutory GST credit notes require separate approval.</div>
              <button type="button" onClick={openAdjustmentModal} disabled={order.status !== 'Delivered'} className="inline-flex rounded-lg border border-amber-300 px-3 py-2 text-sm font-medium text-amber-700 hover:bg-amber-50 disabled:cursor-not-allowed disabled:opacity-50">
                Add Adjustment
              </button>
            </div>
            {order.adjustments.length === 0 ? (
              <div className="text-sm text-slate-500">No adjustments recorded.</div>
            ) : (
              <div className="space-y-3">
                {order.adjustments.map((adjustment) => (
                  <div key={adjustment.id} className="rounded-lg border border-slate-200 px-3 py-3 text-sm">
                    <div className="flex flex-col gap-1 sm:flex-row sm:items-center sm:justify-between">
                      <div className="font-semibold text-slate-900">{adjustment.type} {formatInr(adjustment.amount)}</div>
                      <div className="text-xs text-slate-500">{formatDateTime(adjustment.createdUtc)}</div>
                    </div>
                    <div className="mt-1 text-slate-600">{adjustment.reason}</div>
                    {adjustment.note && <div className="mt-1 text-slate-500">{adjustment.note}</div>}
                    {adjustment.invoiceNumber && <div className="mt-1 text-slate-500">Invoice {adjustment.invoiceNumber}</div>}
                  </div>
                ))}
              </div>
            )}
          </Section>
        </div>


        {adjustmentOpen && (
          <div className="fixed inset-0 z-50 overflow-y-auto bg-black/40 px-4 py-6" onClick={closeAdjustmentModal}>
            <div className="mx-auto mt-10 w-full max-w-xl rounded-xl border bg-white p-5 shadow-xl" onClick={(e) => e.stopPropagation()}>
              <div className="flex items-start justify-between gap-4">
                <div>
                  <div className="text-lg font-semibold text-slate-950">Add adjustment</div>
                  <p className="mt-1 text-sm text-slate-600">{order.orderNumber || `Order #${order.id}`}</p>
                </div>
                <button type="button" aria-label="Close" onClick={closeAdjustmentModal} className="text-slate-500 hover:text-slate-700 text-2xl leading-none">&times;</button>
              </div>

              <div className="mt-4 grid gap-3 sm:grid-cols-2">
                <div>
                  <label className="mb-1 block text-sm font-medium text-slate-700">Type</label>
                  <select
                    className="w-full rounded-md border px-3 py-2"
                    value={adjustmentForm.type}
                    onChange={(e) => setAdjustmentForm((prev) => ({ ...prev, type: e.target.value }))}
                    disabled={adjustmentSaving}
                  >
                    {adjustmentTypes.map((option) => (
                      <option key={option.value} value={option.value}>{option.label}</option>
                    ))}
                  </select>
                </div>
                <div>
                  <label className="mb-1 block text-sm font-medium text-slate-700">Amount</label>
                  <input
                    type="number"
                    step="0.01"
                    className={fieldClass(!!adjustmentErrors.amount)}
                    value={adjustmentForm.amount}
                    onChange={(e) => setAdjustmentForm((prev) => ({ ...prev, amount: e.target.value }))}
                    disabled={adjustmentSaving}
                  />
                  <FieldError error={adjustmentErrors.amount} />
                </div>
                <div className="sm:col-span-2">
                  <label className="mb-1 block text-sm font-medium text-slate-700">Reason</label>
                  <input
                    className={fieldClass(!!adjustmentErrors.reason)}
                    value={adjustmentForm.reason}
                    onChange={(e) => setAdjustmentForm((prev) => ({ ...prev, reason: e.target.value }))}
                    disabled={adjustmentSaving}
                  />
                  <FieldError error={adjustmentErrors.reason} />
                </div>
                <div className="sm:col-span-2">
                  <label className="mb-1 block text-sm font-medium text-slate-700">Note</label>
                  <textarea
                    rows={3}
                    className="w-full rounded-md border px-3 py-2"
                    value={adjustmentForm.note}
                    onChange={(e) => setAdjustmentForm((prev) => ({ ...prev, note: e.target.value }))}
                    disabled={adjustmentSaving}
                  />
                </div>
              </div>

              <div className="mt-5 flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
                <button type="button" onClick={closeAdjustmentModal} disabled={adjustmentSaving} className="rounded-md border px-4 py-2 text-sm text-slate-700">Cancel</button>
                <button type="button" onClick={saveAdjustment} disabled={adjustmentSaving} className="rounded-md bg-[#6FAF3D] px-4 py-2 text-sm text-white hover:bg-[#5F9B34] disabled:opacity-60">{adjustmentSaving ? 'Saving...' : 'Save adjustment'}</button>
              </div>
            </div>
          </div>
        )}
      </div>
    </Shell>
  )
}

function Shell({ children }: { children: React.ReactNode }) {
  return (
    <div className="landing">
      <main className="mx-auto max-w-7xl px-4 py-4">
        <div className="mb-5 flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
          <div>
            <div className="text-sm text-slate-500">Admin order details</div>
          </div>
          <Link href="/orders" className="text-[#2B7CBF]">Back to orders</Link>
        </div>
        {children}
      </main>
    </div>
  )
}

function Section({ title, children, compact = false }: { title: string; children: React.ReactNode; compact?: boolean }) {
  return (
    <section className="min-w-0 rounded-lg border bg-white p-3">
      <h2 className={`mb-2 font-semibold leading-tight text-slate-950 ${compact ? 'text-sm' : 'text-base'}`}>{title}</h2>
      {children}
    </section>
  )
}

function SummaryCard({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <div className="min-w-0 rounded-lg border bg-white p-3">
      <h2 className="mb-2 text-sm font-semibold text-slate-950">{title}</h2>
      <div className="space-y-1.5">{children}</div>
    </div>
  )
}

function StatRow({ label, value, strong = false, multiline = false }: { label: string; value: React.ReactNode; strong?: boolean; multiline?: boolean }) {
  return (
    <div className={`flex gap-3 ${multiline ? 'flex-col items-start' : 'items-start justify-between'}`}>
      <span className="text-sm text-slate-500">{label}</span>
      <div className={`text-sm tabular-nums ${strong ? 'font-semibold text-slate-950' : 'font-medium text-slate-900'} ${multiline ? 'w-full text-left' : 'text-right'}`}>{value}</div>
    </div>
  )
}

function AddressBlock({ address }: { address?: any | null }) {
  if (!address) return <div className="text-sm text-slate-500">Not available.</div>
  return (
    <div className="space-y-1 text-sm text-slate-700">
      {address.name && <div className="font-medium text-slate-900">{address.name}</div>}
      {address.addressLine1 || address.line1 ? <div>{address.addressLine1 || address.line1}</div> : null}
      {address.addressLine2 || address.line2 ? <div>{address.addressLine2 || address.line2}</div> : null}
      <div>{[address.city, address.state].filter(Boolean).join(', ') || [address.City, address.State].filter(Boolean).join(', ')}</div>
      <div>{address.postalCode || address.PostalCode || '-'}</div>
      {(address.country || address.Country) && <div>{address.country || address.Country}</div>}
    </div>
  )
}

function Badge({ children, tone = 'gray' }: { children: React.ReactNode; tone?: 'gray' | 'green' | 'amber' | 'red' }) {
  const colors = tone === 'green' ? 'bg-green-100 text-green-800' : tone === 'red' ? 'bg-red-100 text-red-800' : tone === 'amber' ? 'bg-amber-100 text-amber-800' : 'bg-slate-100 text-slate-700'
  return <span className={`inline-flex rounded-full px-2.5 py-1 text-xs font-medium ${colors}`}>{children}</span>
}

function getOrderTone(status?: string) {
  const value = String(status || '').toLowerCase()
  if (value === 'delivered') return 'green'
  if (value === 'cancelled' || value === 'canceled') return 'red'
  return 'gray'
}

function getInvoiceTone(status?: string) {
  const value = String(status || '').toLowerCase()
  if (value === 'paid') return 'green'
  if (value === 'partially paid' || value === 'partiallypaid') return 'amber'
  return 'gray'
}

function formatInr(value: number) {
  return inr.format(value)
}

function formatDate(value?: string) {
  if (!value) return '-'
  const parsed = new Date(value)
  return Number.isNaN(parsed.getTime()) ? '-' : businessDate.format(parsed)
}

function formatDateTime(value?: string) {
  if (!value) return '-'
  const parsed = new Date(value)
  return Number.isNaN(parsed.getTime()) ? '-' : businessTime.format(parsed)
}

function formatQty(value: number) {
  return Number.isInteger(value) ? String(value) : value.toFixed(3).replace(/\.0+$/, '').replace(/(\.\d*?)0+$/, '$1')
}
