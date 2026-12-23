'use client'

import Link from 'next/link'
import { useEffect, useRef, useState } from 'react'
import { useRouter } from 'next/navigation'
import { pendingCheckouts, recoverPayment, verifyRazorpayCheckout, type PendingCheckout } from '@/lib/api'
import { getToken, getUser } from '@/lib/auth'
import { openRazorpayCheckout } from '@/lib/razorpay'
import { clearAppliedCoupon } from './StorefrontCoupon'
import { canOpenPayment, canResumePayment, paymentMessage, previousCheckout, rememberCheckout } from '@/lib/payment-recovery'
import { clearCart, readCart, sameCart } from '@/lib/cart'

const money = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR', minimumFractionDigits: 0 })

function finishCart(userId: string, checkoutId: string) {
  const saved = previousCheckout(userId)
  if (saved?.checkoutId !== checkoutId) return
  rememberCheckout(userId)
  try {
    if (sameCart(readCart(), saved.cart)) clearCart()
    clearAppliedCoupon(saved.couponCode)
  } catch { /* Order access does not depend on browser storage. */ }
}

export default function PaymentRecovery({ userId, onReady, initialId }: {
  userId: string; onReady?: (owner: string) => void; initialId?: string
}) {
  const lastPayment = useRef(initialId)
  const [rows, setRows] = useState<PendingCheckout[]>()
  const [version, refresh] = useState(0)
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const submitting = useRef(false)
  const router = useRouter()

  useEffect(() => {
    const controller = new AbortController()
    const token = getToken()
    async function load() {
      if (!token || getUser()?.id !== userId) throw new Error()
      const data = await pendingCheckouts(token, controller.signal)
      if (controller.signal.aborted || getToken() !== token) return
      const saved = previousCheckout(userId)
      const open = data.filter(row => row.status !== 'refunded')
      const previousId = lastPayment.current ?? saved?.checkoutId
      if (previousId && data.some(row => row.id === previousId && row.status === 'refunded')) {
        if (saved?.checkoutId === previousId) rememberCheckout(userId)
        lastPayment.current = undefined
      } else if (onReady && previousId && !open.length) {
        // A webhook may have completed the order since the browser last saw it.
        const result = await recoverPayment(previousId, 'check', token)
        if (controller.signal.aborted || getToken() !== token) return
        if (result.checkoutId !== previousId) throw new Error()
        if (result.status === 'completed' && result.orderId) {
          finishCart(userId, previousId)
          router.replace('/order/' + result.orderId)
          return
        }
        if (result.status !== 'refunded') throw new Error()
        if (saved?.checkoutId === previousId) rememberCheckout(userId)
        lastPayment.current = undefined
      }
      setRows(onReady ? open : data)
      if (!open.length) onReady?.(userId)
    }
    load().catch(() => {
      if (!controller.signal.aborted) setNotice(token && getUser()?.id === userId
        ? 'We could not check earlier payments. Refresh before continuing.'
        : 'Please sign in again to review your payments.')
    })
    return () => controller.abort()
  }, [userId, version, onReady, router])

  async function recover(row: PendingCheckout, action: 'check' | 'resume' | 'release') {
    const token = getToken()
    if (!token || getUser()?.id !== userId || submitting.current) return
    if (row.status !== 'unsent') lastPayment.current = row.id
    submitting.current = true
    setBusy(true)
    setNotice('')
    let completed = false
    try {
      let result = await recoverPayment(row.id, action, token)
      if (result.checkoutId !== row.id || getToken() !== token) throw new Error()
      if (action === 'resume' && canOpenPayment(result, row.amountPaise, row.id) && result.razorpayOrderId) {
        const proof = await openRazorpayCheckout({
          name: 'FreshMooz', key: result.keyId, order_id: result.razorpayOrderId, amount: result.amountPaise,
          currency: result.currency, prefill: { name: '', email: '' }, theme: { color: '#6FAF3D' }
        })
        if (typeof proof === 'string') {
          setNotice('Payment window closed. Check the payment status before continuing.')
          return
        }
        if (getToken() !== token) throw new Error()
        result = await verifyRazorpayCheckout(row.id, proof, token)
        if (result.checkoutId !== row.id || getToken() !== token) throw new Error()
      }
      if (result.status === 'completed' && result.orderId) {
        completed = true
        finishCart(userId, row.id)
        router.replace('/order/' + result.orderId)
        return
      }
      setNotice(result.status === 'released' ? 'Checkout released.' : paymentMessage[result.status] || 'Check payment status.')
    } catch {
      setNotice('Payment could not be confirmed. Please check again or contact support. Do not pay again.')
    } finally {
      if (!completed) {
        submitting.current = false
        setBusy(false)
        setRows(undefined)
        refresh(n => n + 1)
      }
    }
  }

  if (rows?.length === 0 && (!notice || onReady)) return null
  return <section className="storefront-surface space-y-3 p-4 sm:p-6" aria-label="Payment recovery">
    <h2 className="text-lg font-bold">Payment status</h2>
    <p role="status" className="text-sm">{notice || (!rows ? 'Checking previous payments…' : '')}</p>
    {rows?.map(row => <article key={row.id} className="space-y-2 border-t border-[var(--color-border)] pt-3 text-sm">
      <div className="flex flex-wrap justify-between gap-2 font-semibold">
        <span>{paymentMessage[row.status] || 'Check payment status'}</span><span>{money.format(row.amountPaise / 100)}</span>
      </div>
      <p className="break-words">{row.items}</p>
      {row.hasFailedRefund && row.status !== 'refunded' && <p>A refund attempt failed. We still need to confirm the remaining refund.</p>}
      {row.requestedPaise != null && <p>Original refund request {money.format(row.requestedPaise / 100)}</p>}
      {row.pendingPaise > 0 && <p>Refund pending {money.format(row.pendingPaise / 100)}</p>}
      {row.refundedPaise > 0 && <p>Refund processed {money.format(row.refundedPaise / 100)}</p>}
      {row.requestedPaise != null && row.status !== 'refunded' && <p>Remaining after pending refunds {money.format((row.amountPaise - row.refundedPaise - row.pendingPaise) / 100)}</p>}
      <p className="break-all text-xs text-[var(--color-text-muted)]">{new Date(row.createdUtc).toLocaleString('en-IN')} · {row.id}</p>
      {row.status !== 'refunded' && <>
        <p>If you have been charged, do not pay again. Check the original payment here.</p>
        <div className="flex flex-wrap items-center gap-2">
          <button type="button" className="storefront-button-secondary" disabled={busy} onClick={() => recover(row, 'check')}>Check status</button>
          {canResumePayment(row.status) && <button type="button" className="storefront-button-primary" disabled={busy}
            onClick={() => recover(row, 'resume')}>Resume original checkout</button>}
          {row.status === 'unsent' && <button type="button" className="storefront-button-secondary" disabled={busy}
            onClick={() => recover(row, 'release')}>Discard unpaid checkout</button>}
          <Link className="underline" href="/contact">Get help</Link>
        </div>
      </>}
    </article>)}
    {notice && <button type="button" className="underline" disabled={busy} onClick={() => { setNotice(''); refresh(n => n + 1) }}>Refresh</button>}
  </section>
}
