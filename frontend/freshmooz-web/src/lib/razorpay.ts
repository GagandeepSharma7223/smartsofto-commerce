import type { RazorpayPaymentProof } from './api'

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

export async function openRazorpayCheckout(options: CheckoutOptions) {
  const Razorpay = await loadCheckout()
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

export const checkoutConfirmationKey = 'freshmooz:checkout-confirmation'
