"use client"
import Link from 'next/link'
import { useEffect, useState } from 'react'
import OrderStatusBadge from '@/components/OrderStatusBadge'
import { apiGetOrders, type StoreOrderSummary } from '@/lib/api'
import { getToken, useClientUser } from '@/lib/auth'

const inr = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR' })
const orderTime = (order: StoreOrderSummary) => Date.parse(order.createdAt || order.orderDate) || 0

export default function OrdersPage() {
  const user = useClientUser()
  const [retry, setRetry] = useState(0)
  const key = user ? `${user.id}:${retry}` : null
  const [result, setResult] = useState<{ key: string; rows: StoreOrderSummary[] } | { key: string; error: string }>()

  useEffect(() => {
    if (!key) return
    const token = getToken()
    if (!token) {
      setResult({ key, error: 'Please sign in again to view your orders.' })
      return
    }
    const controller = new AbortController()
    apiGetOrders(token, controller.signal)
      .then(rows => {
        if (controller.signal.aborted) return
        setResult({ key, rows: [...rows].sort((a, b) => orderTime(b) - orderTime(a) || b.id - a.id) })
      })
      .catch(error => {
        if (!controller.signal.aborted) setResult({ key, error: error instanceof Error ? error.message : 'Could not load your orders.' })
      })
    return () => controller.abort()
  }, [key])

  const current = result?.key === key ? result : undefined

  return (
    <div className="landing">
      <main id="main-content" className="max-w-5xl mx-auto px-4 py-8">
        <h1 className="text-2xl font-bold mb-4">My Orders</h1>
        {user === null ? (
          <p>Please <Link href="/login" className="underline">sign in</Link> to view your orders.</p>
        ) : !current ? (
          <p role="status">Loading your orders…</p>
        ) : 'error' in current ? (
          <div className="space-y-2">
            <p role="alert" className="text-red-600">{current.error}</p>
            <button type="button" className="underline" onClick={() => setRetry(attempt => attempt + 1)}>Try again</button>
          </div>
        ) : current.rows.length === 0 ? (
          <div className="text-slate-600">No orders to display.</div>
        ) : (
          <div className="divide-y">
            {current.rows.map(order => (
              <div key={order.id} className="py-3 flex flex-wrap items-center justify-between gap-3">
                <div>
                  <div className="font-medium">Order #{order.orderNumber || order.id}</div>
                  <div className="text-sm text-slate-600">{orderTime(order) ? new Date(orderTime(order)).toLocaleString() : 'Date unavailable'}</div>
                </div>
                <div className="flex flex-wrap items-center gap-3">
                  <div className="text-right">
                    <div className="font-semibold">{inr.format(order.totalAmount)}</div>
                    <OrderStatusBadge status={order.status} />
                  </div>
                  <Link href={`/order/${order.id}`} className="storefront-button-secondary" aria-label={`View order ${order.orderNumber || order.id}`}>View Order</Link>
                </div>
              </div>
            ))}
          </div>
        )}
      </main>
    </div>
  )
}
