const deliveryPinKey = 'freshmooz:delivery-pin'

export function normalizeDeliveryPin(value: string | null | undefined) {
  const pin = value?.replace(/[\s-]/g, '') ?? ''
  return /^[0-9]{6}$/.test(pin) ? pin : ''
}

export function readDeliveryPin() {
  try {
    return normalizeDeliveryPin(localStorage.getItem(deliveryPinKey))
  } catch {
    return ''
  }
}

export function rememberDeliveryPin(value: string) {
  const pin = normalizeDeliveryPin(value)
  try {
    if (pin) localStorage.setItem(deliveryPinKey, pin)
    else if (!value.trim()) localStorage.removeItem(deliveryPinKey)
  } catch {
    // Delivery quotes still work when browser storage is unavailable.
  }
}
