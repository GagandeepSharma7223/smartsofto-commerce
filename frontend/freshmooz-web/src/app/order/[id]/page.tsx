"use client"

import Link from 'next/link'
import { useRouter } from 'next/navigation'
import { use, useEffect, useState } from 'react'
import OrderStatusBadge from '@/components/OrderStatusBadge'
import OrderCancellation from '@/components/OrderCancellation'
import ImageWithFallback from '@/components/ImageWithFallback'
import { apiDownloadOrderInvoice, apiGetOrder, fetchProducts, type StoreOrder, type StoreOrderAddress } from '@/lib/api'
import { getToken, useClientUser } from '@/lib/auth'
import { fulfillmentProgress } from '@/lib/order-fulfillment'

const inr = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR', minimumFractionDigits: 0 })
const orderDate = new Intl.DateTimeFormat('en-IN', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'Asia/Kolkata' })
const paymentLabels = ['','Cash','UPI','Cheque','Razorpay']

export default function OrderViewPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = use(params)
  const router = useRouter()
  const user = useClientUser()
  const [retry, setRetry] = useState(0)
  const key = user ? `${user.id}:${id}:${retry}` : null
  const [result, setResult] = useState<{ key: string; order: StoreOrder } | { key: string; error: string }>()
  const [download, setDownload] = useState<{ key: string; busy: boolean; error?: string }>()
  const [thumbnails, setThumbnails] = useState<Record<number, string>>({})

  useEffect(() => {
    if (!key) return
    const token = getToken()
    if (!token) {
      setResult({ key, error: 'Please sign in again to view this order.' })
      return
    }
    const controller = new AbortController()
    apiGetOrder(id, token, controller.signal)
      .then(order => {
        if (!controller.signal.aborted) setResult({ key, order })
      })
      .catch(error => {
        if (!controller.signal.aborted) setResult({ key, error: error instanceof Error ? error.message : 'Could not load this order.' })
      })
    return () => controller.abort()
  }, [id, key])

  const current = result?.key === key ? result : undefined
  const order = current && 'order' in current ? current.order : undefined
  const progress = order && fulfillmentProgress(order.status, order.invoiceStatus)
  const invoiceDownload = download?.key === key ? download : undefined
  useEffect(() => {
    if (order?.downloadableInvoiceId && window.location.hash === '#invoice')
      document.getElementById('invoice')?.scrollIntoView()
  }, [order])
  const hasItems = !!order?.items?.length
  useEffect(() => {
    if (!hasItems) return
    const controller = new AbortController()
    fetchProducts({ signal: controller.signal }).then(products => {
      if (!controller.signal.aborted) setThumbnails(Object.fromEntries(products.flatMap(product => {
        const image = product.primaryImageUrl ?? product.image
        return image ? [[product.id, image]] : []
      })))
    }).catch(() => {})
    return () => controller.abort()
  }, [hasItems])

  const downloadInvoice = async (receiptId?: number) => {
    if (!key || !order || (!receiptId && !order.downloadableInvoiceId) || invoiceDownload?.busy) return
    const token = getToken()
    if (!token) {
      setDownload({ key, busy: false, error: 'Please sign in again to download your invoice.' })
      return
    }
    setDownload({ key, busy: true })
    try {
      const pdf = await apiDownloadOrderInvoice(order.id, token, receiptId)
      const url = URL.createObjectURL(pdf)
      const link = document.createElement('a')
      link.href = url
      link.download = `FreshMooz-${receiptId ? "Receipt" : "Invoice"}-${receiptId ?? order.downloadableInvoiceId}.pdf`
      document.body.appendChild(link)
      link.click()
      link.remove()
      window.setTimeout(() => URL.revokeObjectURL(url), 1000)
      setDownload(previous => previous?.key === key ? { key, busy: false } : previous)
    } catch (error) {
      const message = error instanceof Error ? error.message : 'Could not download your invoice.'
      setDownload(previous => previous?.key === key ? { key, busy: false, error: message } : previous)
    }
  }

  const items = order?.items?.length ? order.items : order && order.quantity > 0 ? [{
    id: undefined,
    productId: order.productId,
    productName: order.productName,
    quantity: order.quantity,
    unitPrice: order.unitPrice,
    lineTotal: order.totalAmount,
  }] : []
  const number = order?.orderNumber?.trim()
  const date = order ? Date.parse(order.orderDate) || Date.parse(order.createdAt) : NaN
  const refunded = order?.refunds?.reduce((sum, refund) => sum + (refund.status === 'processed' ? refund.amount : 0), 0) ?? 0

  return (
    <main id="main-content" className="storefront-shell space-y-5 py-6 sm:space-y-6 sm:py-8">
      <nav aria-label="Breadcrumb" className="flex flex-wrap items-center gap-2 text-sm text-[var(--color-text-muted)]">
        <Link href="/" className="hover:underline">Home</Link>
        <span aria-hidden="true">/</span>
        <Link href="/orders" className="hover:underline">My Orders</Link>
        <span aria-hidden="true">/</span>
        <span aria-current="page">Order details</span>
      </nav>

      <div className="flex flex-wrap items-end justify-between gap-3">
        <div className="min-w-0 space-y-2">
          <h1 className="storefront-heading break-words">{number ? `Order #${number}` : 'Order details'}</h1>
          {Number.isFinite(date) && (
            <p className="text-sm text-[var(--color-text-muted)]">Placed on <time dateTime={new Date(date).toISOString()}>{orderDate.format(date)}</time></p>
          )}
        </div>
        <Link href="/orders" className="text-sm font-semibold text-[var(--color-primary)] underline underline-offset-4">Back to My Orders</Link>
      </div>

      {user === null ? (
        <section className="storefront-surface space-y-4 p-6 text-center">
          <p>Sign in to view this order.</p>
          <Link href={`/login?order=${encodeURIComponent(id)}`}
            onClick={event => {
              if (window.location.hash === '#invoice') {
                event.preventDefault()
                router.push(`/login?order=${encodeURIComponent(id)}&invoice=1`)
              }
            }}
            className="storefront-button-primary">Sign in</Link>
        </section>
      ) : !current ? (
        <p role="status" className="storefront-surface p-6 text-[var(--color-text-muted)]">Loading order details…</p>
      ) : 'error' in current ? (
        <section className="storefront-surface space-y-4 p-6">
          <p role="alert" className="text-[var(--color-error)]">{current.error}</p>
          <button type="button" className="storefront-button-secondary" onClick={() => setRetry(attempt => attempt + 1)}>Try again</button>
        </section>
      ) : (
        <>
          <dl className="storefront-surface grid grid-cols-2 gap-4 p-4 text-sm sm:grid-cols-3 sm:p-5">
            <div className="space-y-1">
              <dt className="text-[var(--color-text-muted)]">Delivery status</dt>
              <dd><OrderStatusBadge status={current.order.status} invoiceStatus={current.order.invoiceStatus} /></dd>
            </div>
            <div className="space-y-1">
              <dt className="text-[var(--color-text-muted)]">Payment status</dt>
              <dd><OrderStatusBadge status={current.order.invoiceStatus} kind="payment" /></dd>
            </div>
            <div className="col-span-2 space-y-1 border-t border-[var(--color-border)] pt-3 sm:col-span-1 sm:border-0 sm:pt-0">
              <dt className="text-[var(--color-text-muted)]">Order total</dt>
              <dd className="font-bold tabular-nums text-[var(--color-primary-strong)]">{inr.format(current.order.totalAmount)}</dd>
            </div>
          </dl>
          {progress && (progress.cancelled || progress.steps.length > 0) && (
            <section aria-labelledby="order-progress" className="storefront-surface space-y-3 p-4 sm:p-5">
              <h2 id="order-progress" className="text-lg font-bold">Order progress</h2>
              {progress.cancelled ? <p className="text-sm font-semibold">This order was cancelled.</p> : (
                <ol className="grid grid-cols-1 sm:grid-cols-4">
                  {progress.steps.map(step => {
                    const stageDate = step.status === 1 ? current.order.createdAt :
                      current.order.statusHistory?.find(entry => entry.newStatus === step.status)?.changedAtUtc
                    return (
                    <li key={step.label} aria-current={step.current ? 'step' : undefined}
                      className={`relative border-l-2 px-3 pb-3 pl-5 text-sm last:border-transparent sm:border-l-0 sm:border-t-2 sm:pb-0 sm:pl-0 sm:pt-3 sm:last:border-t-transparent ${step.completed
                        ? 'border-[var(--color-primary)] font-semibold text-[var(--color-primary)]'
                        : 'border-[var(--color-border)] text-[var(--color-text-muted)]'}`}>
                      <span aria-hidden="true" className="absolute top-1 -left-[6px] size-2.5 rounded-full bg-current sm:-top-[6px] sm:left-0" />
                      {step.label}{step.completed && stageDate && Number.isFinite(Date.parse(stageDate)) &&
                        <time className="block text-xs font-normal" dateTime={stageDate}>{orderDate.format(Date.parse(stageDate))}</time>}
                    </li>
                  )})}
                </ol>
              )}
            </section>
          )}
          <div className="grid items-start gap-5 lg:grid-cols-[minmax(0,1.75fr)_minmax(18rem,1fr)] lg:gap-8">
            <div className="min-w-0 space-y-4">
              <section aria-labelledby="order-items" className="storefront-surface p-4 sm:p-6">
                <h2 id="order-items" className="text-lg font-bold">Order items</h2>
                {items.length ? (
                  <ul className="divide-y divide-[var(--color-border)]">
                    {items.map((line, index) => (
                      <li key={line.id ?? index} className="flex flex-wrap items-start justify-between gap-x-4 gap-y-2 py-3 last:pb-0">
                        <ImageWithFallback src={thumbnails[line.productId] ?? '/media/placeholder.svg'} alt="" width={48} height={48}
                          loading="lazy" className="size-12 rounded-md object-cover" />
                        <div className="min-w-0 flex-1 basis-36">
                          <p className="break-words text-sm font-semibold">{line.productName || `Product #${line.productId}`}</p>
                          <p className="mt-1 text-sm text-[var(--color-text-muted)]">Qty {line.quantity} · {inr.format(line.unitPrice)} each</p>
                        </div>
                        <div className="text-right text-sm">
                          <p className="text-xs text-[var(--color-text-muted)]">Line total</p>
                          <p className="font-bold tabular-nums">{inr.format(line.lineTotal)}</p>
                        </div>
                      </li>
                    ))}
                  </ul>
                ) : <p className="mt-2 text-sm text-[var(--color-text-muted)]">Item details are unavailable.</p>}
              </section>
              <section aria-labelledby="order-delivery" className="storefront-surface space-y-2 p-4 text-sm sm:p-6">
                <h2 id="order-delivery" className="text-lg font-bold">Delivery address</h2>
                <AddressView address={current.order.shippingAddress} />
              </section>
            </div>

            <aside aria-label="Order summary and support" className="min-w-0 space-y-4">
              <section aria-labelledby="order-summary" className="storefront-surface space-y-4 p-4 sm:p-6">
                <h2 id="order-summary" className="text-lg font-bold">Order summary</h2>
                <dl className="space-y-3 text-sm">
                  {current.order.merchandiseSubtotal != null && (
                    <div className="flex justify-between gap-3">
                      <dt>Merchandise subtotal</dt><dd className="tabular-nums">{inr.format(current.order.merchandiseSubtotal)}</dd>
                    </div>
                  )}
                  {!!current.order.merchandiseDiscount && (
                    <div className="flex justify-between gap-3 text-[var(--color-primary)]">
                      <dt>You saved{current.order.couponCode ? ` · ${current.order.couponCode}` : ''}</dt>
                      <dd>−{inr.format(current.order.merchandiseDiscount)}</dd>
                    </div>
                  )}
                  {current.order.delivery?.deliveryCharge != null && (
                    <div className="flex justify-between gap-3">
                      <dt>{current.order.delivery.method ? current.order.delivery.method + ' delivery' : 'Delivery'}</dt>
                      <dd className="tabular-nums">{current.order.delivery.deliveryCharge === 0 ? 'FREE' : inr.format(current.order.delivery.deliveryCharge)}</dd>
                    </div>
                  )}
                  <div className="flex justify-between gap-3 border-t border-[var(--color-border)] pt-3 font-bold text-[var(--color-primary-strong)]">
                    <dt>Original order total</dt><dd className="tabular-nums">{inr.format(current.order.totalAmount)}</dd>
                  </div>
                  <div className="flex justify-between gap-3"><dt>Amount paid</dt><dd>{inr.format(current.order.amountPaid)}</dd></div>
                  {current.order.appliedCreditAmount > 0 && <div className="flex justify-between gap-3">
                    <dt>{current.order.status === 3 ? 'Applied credit restored' : 'Credit applied'}</dt><dd>{inr.format(current.order.appliedCreditAmount)}</dd>
                  </div>}
                  {current.order.adjustmentTotal > 0 && <div className="flex justify-between gap-3">
                    <dt>Commercial adjustments</dt><dd>−{inr.format(current.order.adjustmentTotal)}</dd>
                  </div>}
                  {current.order.adjustmentTotal > 0 && current.order.adjustedTotalAmount != null && <div className="flex justify-between gap-3">
                    <dt>Revised order total</dt><dd>{inr.format(current.order.adjustedTotalAmount)}</dd>
                  </div>}
                  {refunded > 0 && <div className="flex justify-between gap-3"><dt>Refunded</dt><dd>{inr.format(refunded)}</dd></div>}
                  {current.order.balanceDue > 0 && <div className="flex justify-between gap-3"><dt>Balance due</dt><dd>{inr.format(current.order.balanceDue)}</dd></div>}
                </dl>
                {current.order.payments?.filter(payment => payment.isRecordedPayment).map(payment => {
                  const method = paymentLabels[Number(payment.paymentMethod)] ||
                    paymentLabels.find(label => label.toLowerCase() === String(payment.paymentMethod).toLowerCase())
                  const date = payment.invoiceDate && Date.parse(payment.invoiceDate)
                  return <div key={payment.invoiceId} className="space-y-1 border-t border-[var(--color-border)] pt-2 text-sm">
                    <p className="font-semibold">{inr.format(payment.amount)}{method && ` · ${method === 'Razorpay' ? 'Online via Razorpay' : method}`}</p>
                    {typeof date === 'number' && Number.isFinite(date) && <p>Payment date {orderDate.format(date)}</p>}
                    {payment.referenceNumber && <details>
                      <summary className="cursor-pointer underline">Transaction reference</summary>
                      <p className="break-all">{payment.referenceNumber}</p>
                    </details>}
                  </div>
                })}
                {!!current.order.downloadableInvoiceId && (
                  <div id="invoice" className="space-y-2 scroll-mt-24">
                    <button type="button" className="storefront-button-primary w-full disabled:cursor-not-allowed disabled:opacity-60"
                      disabled={invoiceDownload?.busy} onClick={() => downloadInvoice()}>
                      {invoiceDownload?.busy ? 'Downloading…' : 'Download invoice'}
                    </button>
                  </div>
                )}
                {current.order.payments?.filter(p => p.isReceipt).map(p => (
                  <button key={p.invoiceId} type="button" disabled={invoiceDownload?.busy} onClick={() => downloadInvoice(p.invoiceId)}
                    className="storefront-button-secondary w-full">Download receipt{current.order.payments.filter(row => row.isReceipt).length > 1 ? ` · ${inr.format(p.amount)}` : ''}</button>
                ))}
                {invoiceDownload?.error && <p role="alert" className="text-sm text-[var(--color-error)]">{invoiceDownload.error}</p>}
              </section>
              <OrderCancellation key={key} id={id} reloadOrder={() => setRetry(value => value + 1)} />
              <section aria-labelledby="order-support" className="storefront-surface space-y-2 p-4 sm:p-6">
                <h2 id="order-support" className="text-lg font-bold">Need help?</h2>
                <Link href={`/account-support?orderId=${encodeURIComponent(id)}`} className="inline-block text-sm font-semibold text-[var(--color-primary)] underline underline-offset-4">Get Help with This Order</Link>
              </section>
            </aside>
          </div>
        </>
      )}
    </main>
  )
}

function AddressView({ address }: { address?: StoreOrderAddress | null }) {
  if (!address) return <p className="text-[var(--color-text-muted)]">Delivery address is unavailable.</p>
  const { name, phone, line1, line2, city, state, postalCode, country } = address
  const locality = [[city, state].filter(Boolean).join(', '), postalCode].filter(Boolean).join(' ')
  return (
    <address className="space-y-1 break-words not-italic text-[var(--color-text-muted)]">
      {name && <p className="font-semibold text-[var(--color-text)]">{name}</p>}
      {line1 && <p>{line1}</p>}
      {line2 && <p>{line2}</p>}
      {locality && <p>{locality}</p>}
      {country && <p>{country}</p>}
      {phone?.startsWith('+91 •••••• ') && <p>{phone}</p>}
    </address>
  )
}

