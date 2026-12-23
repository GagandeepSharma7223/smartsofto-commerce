export const deliveryPhoneError = 'Enter a valid Indian delivery mobile number.'

export function maskDeliveryPhone(value?: string | null) {
  const phone = normalizeDeliveryPhone(value)
  return phone ? `+91 •••••• ${phone.slice(-4)}` : undefined
}

export function savedCheckoutPhone(addressPhone?: string | null, profilePhone?: string | null) {
  return normalizeDeliveryPhone(addressPhone) ?? normalizeDeliveryPhone(profilePhone)
}

export function normalizeDeliveryPhone(value?: string | null): string | undefined {
  if (!value || value.length > 32) return undefined
  let digits = value.replace(/[\u0009-\u000d\u0020\u0085\u00a0\u1680\u2000-\u200a\u2028\u2029\u202f\u205f\u3000()-]/g, '')
  if (digits.startsWith('+91')) digits = digits.slice(3)
  else if (digits.length === 12 && digits.startsWith('91')) digits = digits.slice(2)
  else if (digits.length === 11 && digits.startsWith('0')) digits = digits.slice(1)
  return /^[6-9][0-9]{9}$/.test(digits) ? digits : undefined
}
