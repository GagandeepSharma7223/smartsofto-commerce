"use client"
import Link from 'next/link'
import { useEffect, useState } from 'react'
import PaymentRecovery from '@/components/PaymentRecovery'
import AccountNavigation from '@/components/AccountNavigation'
import OrderStatusBadge, { orderDeliveryStatuses } from '@/components/OrderStatusBadge'
import { apiGetOrders, type StoreOrderSummary } from '@/lib/api'
import { getToken, useClientUser } from '@/lib/auth'

const inr = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR', minimumFractionDigits: 0 })
const orderDate = new Intl.DateTimeFormat('en-IN', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'Asia/Kolkata' })
const orderTime = (order: StoreOrderSummary) => Date.parse(order.createdAt || order.orderDate) || 0
const filters = [{ value: '', label: 'All orders' }, ...Object.entries(orderDeliveryStatuses).map(([value, status]) => ({ value, label: status.label }))]

export default function OrdersPage() {
  const user = useClientUser()
  const [retry, setRetry] = useState(0)
  const [filter, setFilter] = useState('')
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
  const rows = current && 'rows' in current ? current.rows : []
  const visibleOrders = rows.filter(order => !filter || String(order.status) === filter)

  return (
      <main id="main-content" className="storefront-shell space-y-6 py-6 sm:space-y-8 sm:py-10">
        <nav aria-label="Breadcrumb" className="flex items-center gap-2 text-sm text-[var(--color-text-muted)]">
          <Link href="/" className="hover:underline">Home</Link>
          <span aria-hidden="true">/</span>
          <span aria-current="page">My Orders</span>
        </nav>
        <div className="space-y-2">
          <h1 className="storefront-heading">My Orders</h1>
          <p className="text-sm text-[var(--color-text-muted)] sm:text-base">Find your order details and check delivery and payment status.</p>
        </div>
        <AccountNavigation current="/orders" />
        {user && <PaymentRecovery key={user.id} userId={user.id} />}
        {user === null ? (
          <section className="storefront-surface space-y-4 p-6 text-center">
            <p>Sign in to view your orders.</p>
            <Link href="/login" className="storefront-button-primary">Sign in</Link>
          </section>
        ) : !current ? (
          <p role="status" className="storefront-surface p-6 text-[var(--color-text-muted)]">Loading your orders…</p>
        ) : 'error' in current ? (
          <section className="storefront-surface space-y-4 p-6">
            <p role="alert" className="text-[var(--color-error)]">{current.error}</p>
            <button type="button" className="storefront-button-secondary" onClick={() => setRetry(attempt => attempt + 1)}>Try again</button>
          </section>
        ) : rows.length === 0 ? (
          <section className="storefront-surface space-y-4 px-5 py-12 text-center">
            <h2 className="text-xl font-bold">You haven’t placed any orders yet</h2>
            <Link href="/products" className="storefront-button-primary">Browse products</Link>
          </section>
        ) : (
          <section aria-label="Order history" className="space-y-4">
            <div role="group" aria-label="Filter by delivery status" className="flex flex-wrap gap-2">
              {filters.map(option => (
                <button key={option.value} type="button" aria-pressed={filter === option.value} onClick={() => setFilter(option.value)}
                  className="rounded-full border border-[var(--color-border)] bg-white px-4 py-2 text-sm font-semibold text-[var(--color-primary-strong)] hover:border-[var(--color-primary)] aria-pressed:border-[var(--color-primary)] aria-pressed:bg-[var(--color-primary)] aria-pressed:text-white">
                  {option.label}
                </button>
              ))}
            </div>
            <p aria-live="polite" className="sr-only">{visibleOrders.length} {visibleOrders.length === 1 ? 'order' : 'orders'}</p>
            {visibleOrders.length ? (
              <ul className="space-y-3">
                {visibleOrders.map(order => {
                  const number = order.orderNumber?.trim()
                  const date = Date.parse(order.orderDate) || orderTime(order)
                  const itemSummary = order.items?.length
                    ? order.items.flatMap(item => item.productName?.trim() ? [{ name: item.productName, quantity: item.quantity }] : [])
                    : order.productName?.trim() ? [{ name: order.productName, quantity: order.quantity }] : []
                  return (
                    <li key={order.id} className="storefront-surface grid gap-4 p-4 sm:grid-cols-[minmax(0,1fr)_auto] sm:items-center sm:p-5">
                      <div className="min-w-0 space-y-2">
                        <h2 className="break-words text-lg font-bold">{number ? `Order #${number}` : 'Order'}</h2>
                        <p className="text-sm text-[var(--color-text-muted)]">{date ? <time dateTime={new Date(date).toISOString()}>{orderDate.format(date)}</time> : 'Date unavailable'}</p>
                        {itemSummary.length > 0 && (
                          <p className="break-words text-sm text-[var(--color-text-muted)]">
                            {itemSummary.slice(0, 2).map(item => item.quantity ? `${item.name} × ${item.quantity}` : item.name).join(' · ')}
                            {itemSummary.length > 2 && ` · +${itemSummary.length - 2} more`}
                          </p>
                        )}
                        <dl className="flex flex-wrap gap-x-4 gap-y-2 text-sm">
                          <div className="flex items-center gap-2"><dt>Delivery</dt><dd><OrderStatusBadge status={order.status} invoiceStatus={order.invoiceStatus} /></dd></div>
                          {typeof order.invoiceStatus === 'number' && (
                            <div className="flex items-center gap-2"><dt>Payment</dt><dd><OrderStatusBadge status={order.invoiceStatus} kind="payment" /></dd></div>
                          )}
                        </dl>
                      </div>
                      <div className="flex flex-wrap items-center justify-between gap-3 border-t border-[var(--color-border)] pt-3 sm:border-0 sm:pt-0">
                        <div className="sm:text-right">
                          <p className="text-xs text-[var(--color-text-muted)]">Order total</p>
                          <p className="font-bold tabular-nums text-[var(--color-primary-strong)]">{inr.format(order.totalAmount)}</p>
                        </div>
                        <Link href={`/order/${order.id}`} className="storefront-button-primary" aria-label={number ? `View order ${number}` : undefined}>View order</Link>
                      </div>
                    </li>
                  )
                })}
              </ul>
            ) : (
              <div className="storefront-surface space-y-3 p-6 text-center">
                <p>No orders match this delivery status.</p>
                <button type="button" className="storefront-button-secondary" onClick={() => setFilter('')}>Show all orders</button>
              </div>
            )}
          </section>
        )}
      </main>
  )
}
