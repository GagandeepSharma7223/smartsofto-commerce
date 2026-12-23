'use client'

import Link from 'next/link'
import { useEffect, useRef, useState } from 'react'
import { useRouter } from 'next/navigation'
import { pendingCheckouts, recoverPayment, type PendingCheckout } from '@/lib/api'
import { getToken, getUser } from '@/lib/auth'
import { clearAppliedCoupon } from './StorefrontCoupon'
import { checkoutPaymentIsOpen, paymentMessage, previousCheckout, rememberCheckout } from '@/lib/payment-recovery'
import { clearCart, readCart, remainingAfterPurchase, writeCart } from '@/lib/cart'
import { formatStorefrontPrice } from '@/lib/storefront'

const money = (paise: number) => formatStorefrontPrice(paise / 100, 'INR')

function finishCart(userId: string, checkoutId: string) {
  const saved = previousCheckout(userId)
  if (saved?.checkoutId !== checkoutId) return
  rememberCheckout(userId)
  try {
    const remaining = remainingAfterPurchase(readCart(), saved.cart)
    if (remaining.length) writeCart(remaining)
    else clearCart()
    clearAppliedCoupon(saved.couponCode)
  } catch { /* Order access does not depend on browser storage. */ }
}

async function checkOrRelease(id: string, token: string, release = false) {
  const result = await recoverPayment(id, release ? 'release' : 'check', token)
  if (result.checkoutId !== id || getToken() !== token) throw new Error()
  if (result.status !== 'failed' || release) return result
  const retired = await recoverPayment(id, 'release', token)
  if (retired.checkoutId !== id || getToken() !== token) throw new Error()
  return retired
}

export default function PaymentRecovery({ userId, onReady, initialId, onFailed }: {
  userId: string; onReady?: (owner: string) => void; initialId?: string; onFailed?: (failed: boolean) => void
}) {
  const [rows, setRows] = useState<PendingCheckout[]>()
  const [version, refresh] = useState(0)
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const locked = useRef(false)
  const router = useRouter()

  useEffect(() => {
    const controller = new AbortController()
    const token = getToken()
    async function load() {
      if (!token || getUser()?.id !== userId) throw new Error()
      const listed = await pendingCheckouts(token, controller.signal)
      if (controller.signal.aborted || getToken() !== token) return
      const open = listed.filter(row => checkoutPaymentIsOpen(row.status))
      setRows(onReady ? open : listed)
      const saved = previousCheckout(userId)
      const original = initialId ?? saved?.checkoutId
      // Check a just-dismissed payment, a previously reported failure, or a checkout
      // that disappeared because a webhook completed it.
      const candidate = initialId ?? open.find(row => row.status === 'failed')?.id ?? (!open.length ? original : undefined)
      if (onReady && candidate) {
        const result = await checkOrRelease(candidate, token)
        if (controller.signal.aborted || getToken() !== token) return
        if (result.status === 'completed' && result.orderId) {
          finishCart(userId, candidate)
          router.replace('/order/' + result.orderId)
          return
        }
        if (!checkoutPaymentIsOpen(result.status)) {
          if (saved?.checkoutId === candidate) rememberCheckout(userId)
          if (result.status === 'failedReleased') onFailed?.(true)
          const remaining = open.filter(row => row.id !== candidate)
          setRows(remaining)
          if (!remaining.length) onReady(userId)
          return
        }
        setRows(open.map(row => row.id === candidate ? { ...row, status: result.status } : row))
        if (!open.length) setNotice('We are still checking your payment. Check My Orders before paying again.')
        return
      }
      if (!open.length) onReady?.(userId)
    }
    load().catch(() => {
      if (!controller.signal.aborted) setNotice('We could not confirm the previous payment. Check Status or Get Help.')
    })
    return () => controller.abort()
  }, [userId, version, onReady, initialId, onFailed, router])

  async function check(row?: PendingCheckout, discard = false) {
    if (locked.current) return
    const token = getToken()
    if (!token || getUser()?.id !== userId) return
    const id = row?.id ?? initialId ?? previousCheckout(userId)?.checkoutId
    setNotice('')
    if (!id) { refresh(n => n + 1); return }
    locked.current = true
    setBusy(true)
    try {
      const result = await checkOrRelease(id, token, discard)
      if (result.status === 'completed' && result.orderId) {
        finishCart(userId, id)
        router.replace('/order/' + result.orderId)
        return
      }
      if (!checkoutPaymentIsOpen(result.status)) {
        if (previousCheckout(userId)?.checkoutId === id) rememberCheckout(userId)
        if (result.status === 'failedReleased') onFailed?.(true)
        const remaining = rows?.filter(payment => payment.id !== id && checkoutPaymentIsOpen(payment.status))
        if (onReady && remaining && !remaining.length) onReady(userId)
        if (remaining && onReady) setRows(remaining)
        else refresh(n => n + 1)
      } else {
        setRows(previous => previous?.map(payment => payment.id === id ? { ...payment, status: result.status } : payment))
        setNotice(paymentMessage[result.status] || 'We are still checking your payment.')
      }
    } catch {
      setNotice('We could not confirm your payment. Check Status or Get Help before paying again.')
    } finally {
      locked.current = false
      setBusy(false)
    }
  }

  if (rows?.length === 0 && !notice) return null
  return <section className="space-y-2 rounded-lg border border-[var(--color-border)] bg-[var(--color-surface)] p-3 text-sm"
    aria-label="Payment status">
    {notice && <p role="status">{notice}</p>}
    {!rows && !notice && <p role="status">Checking payment status…</p>}
    {rows?.map(row => <div key={row.id} className="space-y-2">
      <p className="font-semibold">{paymentMessage[row.status] || 'Payment status'} · {money(row.amountPaise)}</p>
      {row.pendingPaise > 0 && <p>Refund processing · {money(row.pendingPaise)}</p>}
      {row.refundedPaise > 0 && <p>Refund completed · {money(row.refundedPaise)}</p>}
      {checkoutPaymentIsOpen(row.status) && <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
        <button type="button" className="storefront-button-secondary" disabled={busy} onClick={() => check(row)}>Check Status</button>
        {row.status === 'unsent' && <button type="button" className="underline" disabled={busy} onClick={() => check(row, true)}>Discard unpaid checkout</button>}
        <Link className="underline" href="/contact">Get Help</Link>
      </div>}
    </div>)}
    {notice && !rows?.length && <div className="flex gap-4">
      <button type="button" className="underline" disabled={busy} onClick={() => check()}>Check Status</button>
      <Link className="underline" href="/contact">Get Help</Link>
    </div>}
  </section>
}
