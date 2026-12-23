'use client'

import Link from 'next/link'
import { useEffect, useRef, useState } from 'react'
import { useRouter } from 'next/navigation'
import { pendingCheckouts, recoverPayment, requestSignal, type PendingCheckout } from '@/lib/api'
import { getToken, getUser } from '@/lib/auth'
import { clearAppliedCoupon } from './StorefrontCoupon'
import { canOpenPayment, checkoutPaymentIsOpen, paymentMessage, previousCheckout, rememberCheckout } from '@/lib/payment-recovery'
import { clearCart, readCart, remainingAfterPurchase, writeCart } from '@/lib/cart'
import { formatStorefrontPrice } from '@/lib/storefront'
import { payRazorpayOrder } from '@/lib/razorpay'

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

async function checkOrRelease(id: string, token: string, release = false, signal?: AbortSignal) {
  const result = await recoverPayment(id, release ? 'release' : 'check', token, signal)
  if (signal?.aborted || result.checkoutId !== id || getToken() !== token) throw new Error()
  if (result.status !== 'failed' || release) return result
  const retired = await recoverPayment(id, 'release', token, signal)
  if (retired.checkoutId !== id || getToken() !== token) throw new Error()
  return retired
}

export default function PaymentRecovery({ userId, onReady, initialId, onFailed, dismissed }: {
  userId: string; onReady?: (owner: string) => void; initialId?: string; onFailed?: (failed: boolean) => void; dismissed?: boolean
}) {
  const [rows, setRows] = useState<PendingCheckout[]>()
  const [version, refresh] = useState(0)
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const locked = useRef(false)
  const router = useRouter()

  useEffect(() => {
    const controller = new AbortController()
    const signal = requestSignal(controller.signal, 25000)
    const token = getToken()
    async function load() {
      if (!token || getUser()?.id !== userId) throw new Error()
      setNotice('')
      const listed = await pendingCheckouts(token, signal)
      if (controller.signal.aborted || getToken() !== token) return
      const open = listed.filter(row => checkoutPaymentIsOpen(row.status))
      if (!onReady) { setRows(listed); return }
      const original = initialId ?? (!open.length ? previousCheckout(userId)?.checkoutId : undefined)
      const candidates = new Set(original ? [original, ...open.map(row => row.id)] : open.map(row => row.id))
      let remaining = open
      for (const candidate of candidates) {
        const result = await checkOrRelease(candidate, token, false, signal)
        if (controller.signal.aborted || getToken() !== token) return
        if (result.status === 'completed' && result.orderId) {
          finishCart(userId, candidate)
          router.replace('/order/' + result.orderId)
          return
        }
        if (!checkoutPaymentIsOpen(result.status)) {
          if (previousCheckout(userId)?.checkoutId === candidate) rememberCheckout(userId)
          onFailed?.(result.status === 'failedReleased')
          remaining = remaining.filter(row => row.id !== candidate)
        } else {
          if (!remaining.some(row => row.id === candidate)) {
            setNotice('We are still checking your payment. Check its status before paying again.')
            return
          }
          remaining = remaining.map(row => row.id === candidate ? { ...row, status: result.status } : row)
        }
      }
      setRows(remaining)
      if (!remaining.length) onReady(userId)
    }
    load().catch(() => {
      if (!controller.signal.aborted && getToken() === token) {
        setRows(undefined)
        setNotice('We could not confirm the previous payment. Check its status before paying again.')
      }
    })
    return () => controller.abort()
  }, [userId, version, onReady, initialId, onFailed, router])

  async function check(row?: PendingCheckout, action: 'check' | 'release' | 'resume' = 'check') {
    if (locked.current) return
    const token = getToken()
    if (!token || getUser()?.id !== userId) return
    const id = row?.id ?? initialId ?? previousCheckout(userId)?.checkoutId
    setNotice('')
    if (!id) { setRows(undefined); refresh(n => n + 1); return }
    locked.current = true
    setBusy(true)
    try {
      let result = action === 'resume' ? await recoverPayment(id, 'resume', token)
        : await checkOrRelease(id, token, action === 'release')
      if (result.checkoutId !== id || getToken() !== token) return
      if (action === 'resume' && row && canOpenPayment(result, row.amountPaise, id)) {
        const user = getUser()
        const outcome = await payRazorpayOrder(result, token, { name: user?.displayName ?? '', email: user?.email ?? '' })
        if (getToken() !== token) return
        result = typeof outcome === 'object' && outcome.status === 'completed' ? outcome : await checkOrRelease(id, token)
      } else if (action === 'resume' && result.status === 'failed') {
        result = await checkOrRelease(id, token)
      }
      if (result.status === 'completed' && result.orderId) {
        finishCart(userId, id)
        router.replace('/order/' + result.orderId)
        return
      }
      if (!checkoutPaymentIsOpen(result.status)) {
        if (previousCheckout(userId)?.checkoutId === id) rememberCheckout(userId)
        onFailed?.(result.status === 'failedReleased')
        const remaining = rows?.filter(payment => payment.id !== id && checkoutPaymentIsOpen(payment.status))
        if (onReady && remaining && !remaining.length) onReady(userId)
        if (remaining && onReady) setRows(remaining)
        else refresh(n => n + 1)
      } else {
        setRows(previous => previous?.map(payment => payment.id === id ? { ...payment, status: result.status } : payment))
        setNotice(rows?.some(payment => payment.id === id) ? '' : paymentMessage[result.status] || 'We are still checking your payment.')
      }
    } catch {
      setNotice('We could not confirm your payment. Check its status before paying again.')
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
      <p className="font-semibold">{dismissed && row.status === 'resumable' ? 'The payment window was closed.' : paymentMessage[row.status] || 'Payment status'} · {money(row.amountPaise)}</p>
      {row.pendingPaise > 0 && <p>Refund processing · {money(row.pendingPaise)}</p>}
      {row.refundedPaise > 0 && <p>Refund completed · {money(row.refundedPaise)}</p>}
      {checkoutPaymentIsOpen(row.status) && <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
        {row.status === 'resumable' ? <>
          {row.items && <p className="basis-full">{row.items}</p>}
          <p className="basis-full text-[var(--color-text-muted)]">Resume to pay for the original checkout. Changes to your current cart apply to a new checkout.</p>
          <button type="button" className="storefront-button-primary" disabled={busy} onClick={() => check(row, 'resume')}>Resume payment</button>
        </> : <button type="button" className="storefront-button-secondary" disabled={busy} onClick={() => check(row)}>Check status</button>}
        {row.status === 'unsent' && <button type="button" className="underline" disabled={busy} onClick={() => check(row, 'release')}>Discard unpaid checkout</button>}
        <Link className="underline" href="/contact">Get Help</Link>
      </div>}
    </div>)}
    {notice && !rows?.length && <div className="flex gap-4">
      <button type="button" className="underline" disabled={busy} onClick={() => check()}>Check status</button>
      <Link className="underline" href="/contact">Get Help</Link>
    </div>}
  </section>
}
