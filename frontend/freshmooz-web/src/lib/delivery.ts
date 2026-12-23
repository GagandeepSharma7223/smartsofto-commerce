import type { CartPrice, DeliveryMethod } from './api'

const deliveryPinKey = 'freshmooz:delivery-pin'

export function formatDeliveryWindow(value?: string | null) {
  const label = value?.trim()
  const hours = /^(?:within\s+)?(\d+)\s*(?:h|hrs?|hours?)[.]?$/i.exec(label ?? '')
  return hours ? 'Within ' + Number(hours[1]) + (Number(hours[1]) === 1 ? ' hour' : ' hours') : label
}

export function checkoutEligibility(quote: CartPrice | null | undefined) {
  if (!quote) return 'unpriced'
  if (!quote.delivery) return 'address'
  return quote.delivery.canCheckout ? 'ready' : 'delivery'
}

export function normalizeDeliveryPin(value: string | null | undefined) {
  const pin = value?.replace(/[\s-]/g, '') ?? ''
  return /^[0-9]{6}$/.test(pin) ? pin : ''
}

const sessionKey = deliveryPinKey + ':account'
const lifetime = 30 * 86400000

export function readDeliveryPin(account?: string) {
  try {
    if (account) {
      const saved = JSON.parse(sessionStorage.getItem(sessionKey) || 'null')
      return saved?.account === account ? normalizeDeliveryPin(saved.pin) : ''
    }
    const saved = JSON.parse(localStorage.getItem(deliveryPinKey) || 'null')
    if (saved?.expires > Date.now() && saved.expires <= Date.now() + lifetime)
      return normalizeDeliveryPin(saved.pin)
  } catch { /* No usable preference. */ }
  return ''
}

export function rememberDeliveryPin(pin: string, account?: string) {
  try {
    if (account) sessionStorage.setItem(sessionKey, JSON.stringify({ account, pin }))
    else localStorage.setItem(deliveryPinKey, JSON.stringify({ pin, expires: Date.now() + lifetime }))
  } catch { /* In-memory selection still works. */ }
}

export function clearDeliveryPin() {
  try { sessionStorage.removeItem(sessionKey) } catch {}
  try { localStorage.removeItem(deliveryPinKey) } catch {}
}

const deliveryMethodKey = 'freshmooz:delivery-method'

export function readDeliveryMethod(): DeliveryMethod {
  try { if (sessionStorage.getItem(deliveryMethodKey) === 'Priority') return 'Priority' } catch {}
  return 'Flexible'
}

export function rememberDeliveryMethod(method: DeliveryMethod) {
  try { sessionStorage.setItem(deliveryMethodKey, method) } catch {}
}

export function deliveryCheckoutMessage(quote: CartPrice | null | undefined) {
  if (!quote) return 'Wait for your cart prices to be confirmed.'
  if (!quote.delivery) return 'Enter a delivery address or PIN code.'
  if (!quote.delivery.serviceable) return 'Delivery is unavailable for this PIN code.'
  if (quote.delivery.minimumOrderShortfall > 0) return 'Add more merchandise to meet the delivery minimum shown above.'
  if (!quote.delivery.canCheckout) return 'Choose an available delivery option.'
  return ''
}
