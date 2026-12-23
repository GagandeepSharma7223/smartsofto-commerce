import type { RazorpayCheckoutResult } from './api'
import type { CartItem } from './cart'

export const paymentMessage: Record<string, string> = {
  pending: 'Payment pending',
  authorized: 'Payment authorized. Waiting for Razorpay to confirm it.',
  resumable: 'Your previous checkout is ready to resume.',
  failed: 'Payment unsuccessful',
  failedReleased: 'Payment failed. You can retry with your updated order.',
  verifying: 'Payment verification in progress',
  captured: 'Payment received. Your order is being processed.',
  completed: 'Order confirmed',
  assistance: 'We need to review this payment. Contact us for help.',
  financialReview: 'Your payment is with our team for review.',
  refundRequested: 'Refund requested. We are waiting for confirmation from Razorpay.',
  refundPending: 'Refund pending',
  refunded: 'Payment refunded',
  unsent: 'Checkout interrupted before payment'
}

export function checkoutPaymentIsOpen(status: string) {
  return status !== 'failedReleased' && status !== 'released' && status !== 'refunded' && status !== 'completed'
}

// The initial order and a provider-checked resume have different authorization states.
export function canOpenPayment(result: RazorpayCheckoutResult, amountPaise: number, resumeId?: string) {
  return !!result.checkoutId && !result.orderId && !!result.razorpayOrderId && !!result.keyId
    && result.currency === 'INR' && Number.isSafeInteger(amountPaise) && amountPaise > 0
    && result.amountPaise === amountPaise
    && (resumeId === undefined ? result.status === 'pending'
      : result.status === 'payable' && result.checkoutId === resumeId)
}

// Optional cart association only. Payment state always comes from the authenticated API.
type CartReceipt = { checkoutId: string; cart: CartItem[]; couponCode?: string }

export function rememberCheckout(userId: string, receipt?: CartReceipt) {
  try {
    const key = 'freshmooz:razorpay:' + userId
    if (receipt) sessionStorage.setItem(key, JSON.stringify(receipt))
    else sessionStorage.removeItem(key)
  } catch { /* Recovery also works without session storage. */ }
}

export function previousCheckout(userId: string): CartReceipt | undefined {
  try {
    const saved = JSON.parse(sessionStorage.getItem('freshmooz:razorpay:' + userId) || 'null')
    if (!saved) return
    const checkoutId = saved.checkoutId ?? saved.verification?.checkoutId
    if (typeof checkoutId === 'string' && /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(checkoutId)) {
      const receipt = { checkoutId, cart: Array.isArray(saved.cart) ? saved.cart : [],
        couponCode: saved.couponCode ?? saved.request?.couponCode }
      if (saved.request) rememberCheckout(userId, receipt)
      return receipt
    }
  } catch { /* Ignore malformed or unavailable browser data. */ }
  rememberCheckout(userId)
}
