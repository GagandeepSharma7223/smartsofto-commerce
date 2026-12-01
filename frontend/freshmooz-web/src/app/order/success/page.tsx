"use client"
import { Suspense, useEffect, useState } from 'react'
import Link from 'next/link'
import { useSearchParams } from 'next/navigation'
import { useClientUser } from '@/lib/auth'
import { checkoutConfirmationKey } from '@/lib/razorpay'

function OrderSuccessContent() {
  const sp = useSearchParams()
  const orderId = sp.get('orderId')
  const user = useClientUser()
  const [confirmation, setConfirmation] = useState<{ userId: string; orderId: number; total: string } | null>()

  useEffect(() => {
    try {
      setConfirmation(JSON.parse(sessionStorage.getItem(checkoutConfirmationKey) || 'null'))
    } catch {
      setConfirmation(null)
    }
  }, [])

  if (user === undefined || confirmation === undefined) {
    return <div className="landing"><main className="max-w-3xl mx-auto px-4 py-12 text-center">Checking order confirmation…</main></div>
  }
  if (!user || confirmation?.userId !== user.id || String(confirmation.orderId) !== orderId) {
    return (
      <div className="landing"><main className="max-w-3xl mx-auto px-4 py-12 space-y-4 text-center">
        <p>Order confirmation is unavailable.</p>
        <Link href="/orders" className="underline">View your orders</Link>
      </main></div>
    )
  }
  const total = confirmation.total

  return (
    <div className="landing">
      <main className="max-w-3xl mx-auto px-4 py-12 space-y-6 text-center">
        <h1 className="text-3xl font-extrabold">Thank you!</h1>
        <div className="text-slate-700">Your order has been placed successfully.</div>
        <div className="inline-block text-left border rounded-xl bg-white px-6 py-4 shadow-sm">
          <div className="font-semibold">Order Details</div>
          <div className="mt-2 text-sm">
            <div><span className="text-slate-500">Order ID:</span> <span className="font-medium">{orderId}</span></div>
            {total && (
              <div><span className="text-slate-500">Total:</span> <span className="font-medium">{String.fromCharCode(8377)}{total}</span></div>
            )}
          </div>
        </div>
        <div className="flex items-center gap-3 justify-center">
          <Link href={`/order/${encodeURIComponent(orderId)}`} className="border px-4 py-2 rounded-full">View Order</Link>
          <Link href="/products" className="bg-[#6FAF3D] hover:bg-[#5F9B34] text-white px-4 py-2 rounded-full">Continue Shopping</Link>
          <Link href="/" className="border px-4 py-2 rounded-full">Home</Link>
        </div>
      </main>
    </div>
  )
}

export default function OrderSuccessPage() {
  return (
    <Suspense fallback={<div className="landing"><main className="max-w-3xl mx-auto px-4 py-12 text-center">Loading...</main></div>}>
      <OrderSuccessContent />
    </Suspense>
  )
}
