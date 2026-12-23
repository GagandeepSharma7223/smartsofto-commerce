import { verifyRazorpayCheckout, type RazorpayCheckoutResult, type RazorpayPaymentProof } from './api'
import { getToken } from './auth'

type CheckoutOptions = {
  key: string
  order_id: string
  amount: number
  currency: string
  name: string
  prefill: { name: string; email: string }
  theme: { color: string }
}

type RazorpayConstructor = new (options: CheckoutOptions & {
  retry: { enabled: boolean }
  handler: (proof: RazorpayPaymentProof) => void
  modal: { ondismiss: () => void }
}) => {
  on: (event: 'payment.failed', callback: () => void) => void
  open: () => void
}

const sdkUrl = 'https://checkout.razorpay.com/v1/checkout.js'
let sdkLoad: Promise<RazorpayConstructor> | undefined

function loadCheckout() {
  const browser = window as Window & { Razorpay?: RazorpayConstructor }
  if (browser.Razorpay) return Promise.resolve(browser.Razorpay)
  return sdkLoad ??= new Promise<RazorpayConstructor>((resolve, reject) => {
    const script = document.createElement('script')
    const fail = () => {
      window.clearTimeout(timeout)
      script.remove()
      reject(new Error('The payment window could not load. Please try again.'))
    }
    const timeout = window.setTimeout(fail, 15000)
    script.src = sdkUrl
    script.async = true
    script.onerror = fail
    script.onload = () => {
      if (!browser.Razorpay) return fail()
      window.clearTimeout(timeout)
      resolve(browser.Razorpay)
    }
    document.head.appendChild(script)
  }).catch(error => {
    sdkLoad = undefined
    throw error
  })
}

async function openRazorpayCheckout(options: CheckoutOptions, canOpen: () => boolean) {
  const Razorpay = await loadCheckout()
  if (!canOpen()) return 'changed' as const
  return new Promise<RazorpayPaymentProof | 'cancelled' | 'failed'>(resolve => {
    let failed = false
    const checkout = new Razorpay({
      ...options,
      retry: { enabled: false },
      handler: resolve,
      modal: { ondismiss: () => resolve(failed ? 'failed' : 'cancelled') }
    })
    checkout.on('payment.failed', () => { failed = true })
    checkout.open()
  })
}

export async function payRazorpayOrder(
  order: RazorpayCheckoutResult, token: string, prefill: CheckoutOptions['prefill'], checkoutIsCurrent: () => boolean
) {
  if (!order.razorpayOrderId || getToken() !== token) return
  const outcome = await openRazorpayCheckout({
    key: order.keyId, order_id: order.razorpayOrderId,
    amount: order.amountPaise, currency: order.currency, name: 'FreshMooz',
    prefill, theme: { color: '#6FAF3D' }
  }, () => getToken() === token && checkoutIsCurrent())
  if (getToken() !== token) return
  if (typeof outcome === 'string') return outcome
  const verified = await verifyRazorpayCheckout(order.checkoutId, outcome, token)
  if (getToken() !== token) return
  if (verified.checkoutId !== order.checkoutId) throw new Error('The payment could not be matched to this checkout.')
  return verified
}

export const checkoutConfirmationKey = 'freshmooz:checkout-confirmation'
