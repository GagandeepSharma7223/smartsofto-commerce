"use client"
import { Suspense, useEffect, useState } from 'react'
import Link from 'next/link'
import { useSearchParams } from 'next/navigation'
import CheckoutProgress from '@/components/CheckoutProgress'
import OrderStatusBadge from '@/components/OrderStatusBadge'
import { apiGetOrder, type StoreOrder } from '@/lib/api'
import { getToken, useClientUser } from '@/lib/auth'
import { checkoutConfirmationKey } from '@/lib/razorpay'
import { formatStorefrontPrice } from '@/lib/storefront'

const currency = { format: (amount: number) => formatStorefrontPrice(amount, 'INR') }

function OrderSuccessContent() {
  const orderId = useSearchParams().get('orderId')
  const user = useClientUser()
  const [confirmation, setConfirmation] = useState<{ userId: string; orderId: number } | null>()
  const [result, setResult] = useState<{ key: string; order: StoreOrder | null }>()

  useEffect(() => {
    try {
      setConfirmation(JSON.parse(sessionStorage.getItem(checkoutConfirmationKey) || 'null'))
    } catch {
      setConfirmation(null)
    }
  }, [])

  const key = user && orderId && confirmation?.userId === user.id && String(confirmation.orderId) === orderId
    ? `${user.id}:${orderId}` : null

  useEffect(() => {
    if (!key || !orderId) return
    const token = getToken()
    if (!token) {
      setResult({ key, order: null })
      return
    }
    const controller = new AbortController()
    apiGetOrder(orderId, token, controller.signal)
      .then(order => {
        if (!controller.signal.aborted) setResult({ key, order: String(order.id) === orderId ? order : null })
      })
      .catch(() => {
        if (!controller.signal.aborted) setResult({ key, order: null })
      })
    return () => controller.abort()
  }, [key, orderId])

  const current = result?.key === key ? result : undefined
  const loading = user === undefined || confirmation === undefined || (!!key && !current)
  const order = current?.order

  return (
    <main id="main-content" className="storefront-shell space-y-6 py-6 sm:space-y-8 sm:py-10">
      <CheckoutProgress current="confirmation" />
      <section className="storefront-surface mx-auto max-w-2xl space-y-6 px-5 py-8 text-center sm:px-10 sm:py-12">
        {loading ? (
          <p role="status" className="text-[var(--color-text-muted)]">Checking order confirmation…</p>
        ) : !order ? (
          <>
            <h1 className="text-xl font-bold">Order confirmation is unavailable</h1>
            <Link href="/orders" className="storefront-button-secondary">View your orders</Link>
          </>
        ) : (
          <>
            <div className="mx-auto grid size-16 place-items-center rounded-full bg-[var(--color-primary)] text-white sm:size-20">
              <svg aria-hidden="true" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round" className="size-9">
                <path d="m5 12 4 4L19 6" />
              </svg>
            </div>
            <h1 className="storefront-heading">Thank you for your order!</h1>
            <dl className="mx-auto max-w-md space-y-3 rounded-[var(--radius-md)] border border-[var(--color-border)] bg-[var(--color-page)] p-4 text-sm sm:p-5">
              {order.orderNumber?.trim() && (
                <div className="flex flex-wrap justify-between gap-x-3 gap-y-1">
                  <dt className="text-[var(--color-text-muted)]">Order number</dt>
                  <dd className="min-w-0 break-words font-bold">{order.orderNumber}</dd>
                </div>
              )}
              <div className="flex items-center justify-between gap-3">
                <dt className="text-[var(--color-text-muted)]">Payment status</dt>
                <dd><OrderStatusBadge status={order.invoiceStatus} kind="payment" /></dd>
              </div>
              {Number.isFinite(order.totalAmount) && (
                <div className="flex justify-between gap-3 border-t border-[var(--color-border)] pt-3">
                  <dt className="font-semibold">Order total</dt>
                  <dd className="font-bold tabular-nums">{currency.format(order.totalAmount)}</dd>
                </div>
              )}
            </dl>
            <div className="flex flex-col justify-center gap-3 sm:flex-row">
              <Link href={`/order/${order.id}`} className="storefront-button-primary">View my order</Link>
              <Link href="/products" className="storefront-button-secondary">Continue shopping</Link>
            </div>
            <Link href="/contact" className="inline-block text-sm font-semibold text-[var(--color-primary)] underline underline-offset-4">Contact us</Link>
          </>
        )}
      </section>
    </main>
  )
}

export default function OrderSuccessPage() {
  return (
    <Suspense fallback={<main id="main-content" className="storefront-shell py-10 text-center"><p role="status">Checking order confirmation…</p></main>}>
      <OrderSuccessContent />
    </Suspense>
  )
}
