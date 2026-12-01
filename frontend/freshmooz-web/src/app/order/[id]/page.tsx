"use client"

import Link from 'next/link'
import { useEffect, useState } from 'react'
import OrderStatusBadge from '@/components/OrderStatusBadge'
import { apiDownloadOrderInvoice, apiGetOrder, type StoreOrder, type StoreOrderAddress } from '@/lib/api'
import { getToken, useClientUser } from '@/lib/auth'

const inr = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR' })

export default function OrderViewPage({ params: { id } }: { params: { id: string } }) {
  const user = useClientUser()
  const [retry, setRetry] = useState(0)
  const key = user ? `${user.id}:${id}:${retry}` : null
  const [result, setResult] = useState<{ key: string; order: StoreOrder } | { key: string; error: string }>()
  const [download, setDownload] = useState<{ key: string; busy: boolean; error?: string }>()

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
  const invoiceDownload = download?.key === key ? download : undefined

  const downloadInvoice = async () => {
    if (!key || !order?.downloadableInvoiceId || invoiceDownload?.busy) return
    const token = getToken()
    if (!token) {
      setDownload({ key, busy: false, error: 'Please sign in again to download your invoice.' })
      return
    }
    setDownload({ key, busy: true })
    try {
      const pdf = await apiDownloadOrderInvoice(order.id, token)
      const url = URL.createObjectURL(pdf)
      const link = document.createElement('a')
      link.href = url
      link.download = `FreshMooz-Invoice-${order.downloadableInvoiceId}.pdf`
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

  const items = order?.items.length ? order.items : order && order.quantity > 0 ? [{
    id: undefined,
    productId: order.productId,
    productName: order.productName,
    quantity: order.quantity,
    unitPrice: order.unitPrice,
    lineTotal: order.totalAmount,
  }] : []

  return (
    <div className="landing">
      <main id="main-content" className="max-w-4xl mx-auto px-4 py-10 space-y-6">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <h1 className="text-2xl font-bold">{order ? `Order #${order.orderNumber || order.id}` : 'Order Details'}</h1>
          <Link href="/orders" className="storefront-button-secondary">Back to My Orders</Link>
        </div>
        {user === null ? (
          <p>Please <Link href="/login" className="underline">sign in</Link> to view this order.</p>
        ) : !current ? (
          <p role="status">Loading order details…</p>
        ) : 'error' in current ? (
          <div className="space-y-2">
            <p role="alert" className="text-red-600">{current.error}</p>
            <button type="button" className="underline" onClick={() => setRetry(attempt => attempt + 1)}>Try again</button>
          </div>
        ) : (
          <div className="grid md:grid-cols-3 gap-6">
            <section className="md:col-span-2 min-w-0 space-y-4">
              <div className="border rounded-xl bg-white p-4">
                <div className="flex flex-wrap items-center justify-between gap-3">
                  <div>
                    <div className="text-slate-500 text-sm">Delivery status</div>
                    <OrderStatusBadge status={current.order.status} />
                  </div>
                  <div>
                    <div className="text-slate-500 text-sm">Payment status</div>
                    <OrderStatusBadge status={current.order.invoiceStatus} kind="payment" />
                  </div>
                  <div className="text-right">
                    <div className="text-slate-500 text-sm">Order total</div>
                    <div className="font-semibold">{inr.format(current.order.totalAmount)}</div>
                  </div>
                </div>
              </div>
              <div className="border rounded-xl bg-white p-4 overflow-auto">
                <h2 className="font-semibold mb-2">Items</h2>
                {items.length ? <table className="min-w-full text-sm">
                  <thead className="text-slate-600">
                    <tr>
                      <th className="text-left py-2">Product</th>
                      <th className="text-right py-2">Qty</th>
                      <th className="text-right py-2">Unit price</th>
                      <th className="text-right py-2">Line Total</th>
                    </tr>
                  </thead>
                  <tbody>
                    {items.map((line, index) => (
                      <tr key={line.id ?? index} className="border-t">
                        <td className="py-2">{line.productName || `Product #${line.productId}`}</td>
                        <td className="py-2 text-right">{line.quantity}</td>
                        <td className="py-2 text-right">{inr.format(line.unitPrice)}</td>
                        <td className="py-2 text-right">{inr.format(line.lineTotal)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table> : <p className="text-sm text-slate-600">Item details are unavailable.</p>}
              </div>
            </section>
            <aside className="space-y-4">
              <div className="border rounded-xl bg-white p-4 text-sm">
                <h2 className="font-semibold mb-2">Shipping Address</h2>
                <AddressView address={current.order.shippingAddress} />
              </div>
              {!!current.order.downloadableInvoiceId && (
                <div className="space-y-2">
                  <button type="button" className="storefront-button-secondary w-full disabled:opacity-60"
                    disabled={invoiceDownload?.busy} onClick={downloadInvoice}>
                    {invoiceDownload?.busy ? 'Downloading…' : 'Download Invoice'}
                  </button>
                  {invoiceDownload?.error && <p role="alert" className="text-sm text-red-700">{invoiceDownload.error}</p>}
                </div>
              )}
            </aside>
          </div>
        )}
      </main>
    </div>
  )
}

function AddressView({ address }: { address?: StoreOrderAddress | null }) {
  if (!address) return <p className="text-slate-600">Not available</p>
  const { name, phone, line1, line2, city, state, postalCode, country } = address
  const locality = [[city, state].filter(Boolean).join(', '), postalCode].filter(Boolean).join(' ')
  return (
    <div className="text-slate-700 space-y-1">
      {name && <div>{name}</div>}
      {line1 && <div>{line1}</div>}
      {line2 && <div>{line2}</div>}
      {locality && <div>{locality}</div>}
      {country && <div>{country}</div>}
      {phone && <div className="text-slate-500">{phone}</div>}
    </div>
  )
}

