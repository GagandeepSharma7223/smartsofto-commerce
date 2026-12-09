"use client"

import { useEffect, useRef, useState } from 'react'
import Link from 'next/link'
import ImageWithFallback from '@/components/ImageWithFallback'
import CheckoutProgress from '@/components/CheckoutProgress'
import ContactVerification, { useContactVerification } from '@/components/ContactVerification'
import { DeliveryChargeRow, DeliveryProgress } from '@/components/DeliveryQuoteDetails'
import StorefrontCoupon, { CouponSavingsRow, useStorefrontCoupon } from '@/components/StorefrontCoupon'
import { clearCart, readCart, writeCart, type CartItem } from '@/lib/cart'
import { priceCart, fetchProducts, apiGetMyClientProfile, apiUpsertMyClientProfile, apiListMyAddresses, apiDeleteMyAddress, checkDeliveryPin, startRazorpayCheckout, verifyRazorpayCheckout, type ApiProduct, type CartPrice, type ClientAddress, type RazorpayCheckoutRequest, type RazorpayCheckoutResult, type RazorpayPaymentProof } from '@/lib/api'
import { AddAddressInline, EditAddressInline } from '@/components/CustomerAddressForms'
import { useClientUser, getToken } from '@/lib/auth'
import { checkoutConfirmationKey, openRazorpayCheckout } from '@/lib/razorpay'
import { useRouter } from 'next/navigation'
import { normalizeDeliveryPin, readDeliveryPin, rememberDeliveryPin } from '@/lib/delivery'
import { emailError, FieldError, requiredField, useFieldValidation } from '@/components/FieldValidation'

const checkoutInput = 'storefront-input min-w-0 !rounded-xl !px-3 !py-2 text-base sm:text-sm'
const checkoutCurrency = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR' })
const nameError = requiredField('Enter your full name.')
const checkoutEmailError = (value: string) => emailError(value) ?? (/.+@.+\..+/.test(value) ? undefined : 'Enter a valid email address.')
const phoneError = (value: string) => /^\d{10}$/.test(value.trim()) ? undefined : 'Enter a 10-digit delivery phone number.'
const line1Error = requiredField('Enter address line 1.')
const cityError = requiredField('Enter your city.')
const stateError = requiredField('Enter your state.')
const pinError = (value: string) => normalizeDeliveryPin(value) ? undefined : 'Enter a six-digit PIN code.'

type CheckoutAttempt = {
  key: string
  request: RazorpayCheckoutRequest
  cart: CartItem[]
  verification?: { checkoutId: string; proof: RazorpayPaymentProof }
  pending?: boolean
  opened?: boolean
}

export default function CheckoutPage() {
  const router = useRouter()
  const user = useClientUser()

  const [items, setItems] = useState<{ id: string; qty: number }[]>([])
  const [pricing, setPricing] = useState<{ key: string; quote: CartPrice } | null>(null)
  const coupon = useStorefrontCoupon()
  const couponCode = coupon.code
  const [products, setProducts] = useState<ApiProduct[]>([])
  const [loading, setLoading] = useState(false)
  const submitting = useRef(false)
  const [attempt, setAttempt] = useState<CheckoutAttempt | null>(null)
  const [attemptOwner, setAttemptOwner] = useState<string | null>(null)
  const [confirmed, setConfirmed] = useState(false)
  const [msg, setMsg] = useState<string | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const validation = useFieldValidation()
  const fieldError = (id: string) => <FieldError id={id} message={validation.errors[id]} />

  const [form, setForm] = useState({
    name: '',
    email: '',
    phone: '',
    shipping: {
      line1: '',
      line2: '',
      city: '',
      state: '',
      pincode: ''
    },
    billingSameAsShipping: true,
    billing: {
      line1: '',
      line2: '',
      city: '',
      state: '',
      pincode: ''
    }
  })

  // Saved/profile helpers
  const [saveProfile, setSaveProfile] = useState(true)
  const [savedAddresses, setSavedAddresses] = useState<ClientAddress[]>([])
  const [addressesReady, setAddressesReady] = useState(false)
  const [addressMode, setAddressMode] = useState<'saved' | 'add' | 'manual'>('saved')
  const [selectedAddrId, setSelectedAddrId] = useState<string>('')
  const selectedAddress = addressMode === 'saved' ? savedAddresses.find(x => String(x.id) === selectedAddrId) : undefined
  const savedAddressIncomplete = selectedAddress &&
    (!(selectedAddress.city ?? form.shipping.city).trim() || !(selectedAddress.state ?? form.shipping.state).trim())
  const [editing, setEditing] = useState<ClientAddress | null>(null)
  const [pinRetry, setPinRetry] = useState(0)
  const manualAddress = addressMode === 'manual'
  const shippingPin = (manualAddress ? form.shipping.pincode : selectedAddress?.postalCode ?? '').replace(/[\s-]/g, '')
  const validShippingPin = /^[0-9]{6}$/.test(shippingPin)
  const pinCheckKey = addressesReady && !editing && validShippingPin
    ? `${manualAddress ? 'manual' : selectedAddrId}:${shippingPin}:${pinRetry}`
    : null
  const [pinCheck, setPinCheck] = useState<{ key: string; status: 'available' | 'unavailable' | 'error' }>()
  const pinStatus = pinCheck?.key === pinCheckKey ? pinCheck.status : undefined
  const canDeliver = pinStatus === 'available'
  const recheckPin = () => setPinRetry(value => value + 1)

  useEffect(() => {
    const token = getToken()
    if (!user || !token || !pinCheckKey || attempt) return
    const controller = new AbortController()
    const timer = window.setTimeout(() => {
      checkDeliveryPin(shippingPin, token, controller.signal)
        .then(serviceable => {
          if (!controller.signal.aborted) {
            if (serviceable) rememberDeliveryPin(shippingPin)
            setPinCheck({ key: pinCheckKey, status: serviceable ? 'available' : 'unavailable' })
          }
        })
        .catch(() => {
          if (!controller.signal.aborted) setPinCheck({ key: pinCheckKey, status: 'error' })
        })
    }, 200)
    return () => {
      window.clearTimeout(timer)
      controller.abort()
    }
  }, [user, shippingPin, pinCheckKey, attempt])

  // Load cart
  useEffect(() => {
    setItems(readCart())
    const pin = readDeliveryPin()
    if (pin) setForm(current => ({ ...current, shipping: { ...current.shipping, pincode: pin } }))
  }, [])

  const userId = user?.id
  const verification = useContactVerification(userId)
  const requiredContacts = (['email', 'mobile'] as const).filter(channel => {
    const contact = verification.status?.[channel]
    return contact?.required && !contact.verifiedAtUtc
  })
  const attemptKey = userId ? `freshmooz:razorpay:${userId}` : null
  useEffect(() => {
    if (!attemptKey) return
    try {
      setAttempt(JSON.parse(sessionStorage.getItem(attemptKey) || 'null'))
      setAttemptOwner(attemptKey)
    } catch {
      setMsg('Checkout could not be restored. Check that browser storage is available.')
    }
  }, [attemptKey])

  // Prefill user and profile + saved addresses
  useEffect(() => {
    if (user && typeof user === 'object') {
      setForm(f => ({
        ...f,
        name: f.name || (user as any).username || '',
        email: f.email || (user as any).email || ''
      }))
      const token = getToken()
      if (token) {
        let active = true
        setAddressesReady(false)
        apiGetMyClientProfile(token)
          .then(profile => {
            if (!active || !profile) return
            setForm(f => ({
              ...f,
              name: f.name || (profile.name || ''),
              email: f.email || (profile.email || ''),
              phone: f.phone || profile.phoneNumber || profile.phone || '',
              shipping: {
                ...f.shipping,
                line1: f.shipping.line1 || (profile.addressLine1 || ''),
                line2: f.shipping.line2 || (profile.addressLine2 || ''),
                city: profile.city || f.shipping.city,
                state: profile.state || f.shipping.state,
                pincode: profile.postalCode || f.shipping.pincode
              }
            }))
          })
          .catch(() => {})
        apiListMyAddresses(token)
          .then(list => {
            if (!active) return
            const normalized = Array.isArray(list) ? list : []
            setSavedAddresses(normalized)
            const preferred = normalized.find(a => a.isDefault) || normalized[0]
            setSelectedAddrId(preferred ? String(preferred.id) : '')
          })
          .catch(() => { if (active) setSavedAddresses([]) })
          .finally(() => { if (active) setAddressesReady(true) })
        return () => { active = false }
      }
    }
  }, [user])

  const quoteAddressId = selectedAddress?.id
  const includeQuoteAddress = manualAddress && !!couponCode
  const line1 = includeQuoteAddress ? form.shipping.line1 : ''
  const line2 = includeQuoteAddress ? form.shipping.line2 : ''
  const city = includeQuoteAddress ? form.shipping.city : ''
  const state = includeQuoteAddress ? form.shipping.state : ''
  const quoteKey = JSON.stringify([pinCheckKey, userId, couponCode,
    ...(couponCode ? [verification.status?.email.verifiedAtUtc, verification.status?.mobile.verifiedAtUtc] : []),
    line1, line2, city, state])
  useEffect(() => {
    if (!items.length) { setPricing(null); return }
    const controller = new AbortController()
    const token = pinCheckKey || couponCode ? getToken() ?? undefined : undefined
    const delivery = pinCheckKey
      ? quoteAddressId && token ? { shippingAddressId: Number(quoteAddressId), token } : {
        pin: shippingPin, token,
        shippingAddress: includeQuoteAddress ? { line1, line2, city, state, pincode: shippingPin, country: 'India' } : undefined
      }
      : undefined
    const timer = window.setTimeout(() => {
      priceCart(items.map(i => ({ productId: i.id, qty: i.qty })), controller.signal, delivery, couponCode, token)
        .then(quote => { if (!controller.signal.aborted) setPricing({ key: quoteKey, quote }) })
        .catch(() => { if (!controller.signal.aborted) setPricing(null) })
    }, 200)
    return () => { window.clearTimeout(timer); controller.abort() }
  }, [items, pinCheckKey, quoteAddressId, shippingPin, couponCode, quoteKey, includeQuoteAddress, line1, line2, city, state])

  // Fetch products for summary lines
  useEffect(() => {
    fetchProducts()
      .then(list => setProducts(Array.isArray(list) ? list : []))
      .catch(() => setProducts([]))
  }, [])

  const candidate = pricing?.key === quoteKey ? pricing.quote : null
  const quote = candidate && Array.isArray(candidate.items) && candidate.items.length === items.length
    && Number.isFinite(candidate.total) && Number.isFinite(candidate.subtotal)
    && items.every(item => candidate.items.some(line => String(line.productId) === item.id && line.quantity === item.qty))
    ? candidate : null
  const payable = quote?.delivery?.canCheckout && (!couponCode || quote.promotion?.applied) ? quote.total : null
  const summaryLines = items.map(item => ({
    ...item,
    product: products.find(product => product.id === item.id),
    line: quote?.items.find(line => String(line.productId) === item.id),
  }))

  const placeOrder = async (e: React.FormEvent) => {
    e.preventDefault()
    if (submitting.current || confirmed || !attemptKey || attemptOwner !== attemptKey) return
    if (!attempt && requiredContacts.length) {
      setMsg('Complete account verification before continuing to payment.')
      return
    }
    const token = getToken()
    if (!token || !userId) { setMsg('Sign in to continue checkout.'); return }
    submitting.current = true
    setLoading(true)
    setMsg(null)
    setNotice(null)
    let active = attempt
    let fulfilled = false
    const saveAttempt = (value: CheckoutAttempt) => {
      active = value
      setAttempt(value)
      sessionStorage.setItem(attemptKey, JSON.stringify(value))
    }
    const confirmOrder = (result: RazorpayCheckoutResult, paidCart: CartItem[]) => {
      if (result.status !== 'completed' || !result.orderId) return false
      sessionStorage.setItem(checkoutConfirmationKey, JSON.stringify({
        userId, orderId: result.orderId, total: (result.amountPaise / 100).toFixed(2)
      }))
      const remaining = readCart().map(item => ({
        ...item, qty: item.qty - (paidCart.find(paid => paid.id === item.id)?.qty ?? 0)
      })).filter(item => item.qty > 0)
      if (remaining.length) writeCart(remaining)
      else clearCart()
      if (active?.request.couponCode && active.request.couponCode === couponCode) coupon.update('')
      sessionStorage.removeItem(attemptKey)
      fulfilled = true
      setConfirmed(true)
      router.replace(`/order/success?orderId=${encodeURIComponent(result.orderId)}`)
      return true
    }
    const verifyPayment = async (current: CheckoutAttempt, verification: NonNullable<CheckoutAttempt['verification']>) => {
      const result = await verifyRazorpayCheckout(verification.checkoutId, verification.proof, token)
      if (confirmOrder(result, current.cart)) return
      if (result.status === 'failed') {
        saveAttempt({ ...current, verification: undefined, pending: false })
        setMsg('Payment failed. You can retry the same checkout.')
      } else {
        setNotice('Payment is being verified. Check payment status before trying to pay again.')
      }
    }
    try {
      if (active?.verification) {
        await verifyPayment(active, active.verification)
        return
      }

      if (!active) {
      if (payable == null) {
        setMsg(couponCode && !quote?.promotion?.applied
          ? 'Resolve or remove the coupon before continuing to payment.'
          : 'Confirm your order total before continuing to payment.')
        return
      }
      if (!canDeliver) {
        setMsg(pinStatus === 'unavailable' ? 'Delivery is unavailable for this PIN code.' : 'Confirm delivery availability before continuing.')
        return
      }
      if (!validation.validate({
        'checkout-name': nameError(form.name),
        'checkout-email': checkoutEmailError(form.email),
        'checkout-phone': phoneError(form.phone),
        'checkout-edit-address': savedAddressIncomplete ? 'Edit the saved delivery address to add its city and state.' : undefined,
        ...(!selectedAddress && {
          'checkout-shipping-line1': line1Error(form.shipping.line1),
          'checkout-shipping-city': cityError(form.shipping.city),
          'checkout-shipping-state': stateError(form.shipping.state),
          'checkout-shipping-pin': pinError(form.shipping.pincode),
        }),
        ...(!form.billingSameAsShipping && {
          'checkout-billing-line1': line1Error(form.billing.line1),
          'checkout-billing-city': cityError(form.billing.city),
          'checkout-billing-state': stateError(form.billing.state),
          'checkout-billing-pin': pinError(form.billing.pincode),
        }),
      })) {
        return
      }

      const cart = readCart()
      if (!cart.length) { setMsg('Your cart is empty.'); return }
      const payload = cart.map(i => ({ productId: Number(i.id), quantity: i.qty }))
      const shipping = { ...form.shipping, country: 'India' }
      const saveShipping = manualAddress && saveProfile
      const profile = await apiGetMyClientProfile(token)
      if (!profile || selectedAddress || saveShipping) {
          await apiUpsertMyClientProfile({
            name: form.name,
            email: form.email,
            phoneNumber: form.phone,
            ...(saveShipping ? {
              addressLine1: shipping.line1, addressLine2: shipping.line2, city: shipping.city,
              state: shipping.state, postalCode: shipping.pincode, country: shipping.country
            } : {})
          }, token)
      }
      const checkoutPricing = { couponCode: couponCode || undefined, expectedAmountPaise: Math.round(payable * 100) }
      const request: RazorpayCheckoutRequest = selectedAddress
        ? { items: payload, shippingAddressId: Number(selectedAddress.id), ...checkoutPricing }
        : { items: payload, shippingAddress: { ...shipping, name: form.name.trim(), phone: form.phone.trim() }, ...checkoutPricing }
      active = { key: crypto.randomUUID(), request, cart }
      saveAttempt(active)
      }

      const result = await startRazorpayCheckout(active.request, active.key, token)
      if (confirmOrder(result, active.cart)) return
      if (result.status === 'captured' || active.pending) {
        saveAttempt({ ...active, pending: true })
        setNotice('Payment has been received and the order is awaiting fulfillment. Check again shortly.')
        return
      }
      if (!result.razorpayOrderId || !result.keyId || result.currency !== 'INR'
        || !Number.isSafeInteger(result.amountPaise) || result.amountPaise <= 0) {
        throw new Error('The payment order is unavailable. Please try again.')
      }

      active = { ...active, opened: true }
      saveAttempt(active)
      const outcome = await openRazorpayCheckout({
        key: result.keyId, order_id: result.razorpayOrderId,
        amount: result.amountPaise, currency: result.currency, name: 'FreshMooz',
        prefill: { name: form.name, email: form.email, contact: form.phone },
        theme: { color: '#6FAF3D' }
      })
      if (outcome === 'cancelled' || outcome === 'failed') {
        setMsg(outcome === 'failed'
          ? 'Payment failed. You can retry the same checkout.'
          : 'The payment window was closed. Resume checkout to continue.')
        return
      }
      const verification = { checkoutId: result.checkoutId, proof: outcome }
      active = { ...active, verification, pending: true }
      saveAttempt(active)
      await verifyPayment(active, verification)
    } catch (err) {
      if (active?.verification || active?.pending) {
        setNotice('The order is awaiting confirmation. Check payment status before trying to pay again.')
      } else {
        setMsg(err instanceof Error ? err.message : 'Checkout failed. Please try again.')
      }
    } finally {
      if (!fulfilled) submitting.current = false
      setLoading(false)
    }
  }

  return (
    <main id="main-content" className="storefront-shell space-y-6 py-6 sm:space-y-8 sm:py-10">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <CheckoutProgress current="checkout" />
        <Link href="/cart" className="text-sm font-semibold text-[var(--color-primary)] underline underline-offset-4">Back to cart</Link>
      </div>
      <h1 className="storefront-heading">Checkout</h1>
      <div className="grid items-start gap-5 lg:grid-cols-[minmax(0,1.75fr)_minmax(18rem,1fr)] lg:gap-8">
          <form id="checkoutForm" onSubmit={placeOrder} noValidate className="min-w-0 space-y-4">
            {!attempt && verification.status && requiredContacts.length > 0 && (
              <ContactVerification status={verification.status} channels={requiredContacts} onVerified={verification.update} />
            )}
            {!attempt && verification.error && (
              <p role="status" className="text-sm text-[var(--color-text-muted)]">
                {verification.error} <button type="button" className="underline" onClick={verification.reload}>Try again</button>
              </p>
            )}
            <fieldset disabled={loading || !!attempt || confirmed} className="min-w-0 space-y-4">
            <section aria-labelledby="checkout-contact-heading" className="storefront-surface space-y-4 p-4 sm:p-6">
              <h2 id="checkout-contact-heading" className="text-lg font-bold">Contact details</h2>
              <div className="grid gap-2.5 sm:grid-cols-2 sm:gap-x-3">
              <div className="min-w-0 sm:col-span-2">
                <label htmlFor="checkout-name" className="mb-1 block text-sm font-medium">Full name</label>
                <input {...validation.field('checkout-name', nameError)} autoComplete="name" className={checkoutInput} value={form.name} onChange={e => setForm({ ...form, name: e.target.value })} />
                {fieldError('checkout-name')}
              </div>
              <div className="min-w-0">
                <label htmlFor="checkout-email" className="mb-1 block text-sm font-medium">Email</label>
                <input {...validation.field('checkout-email', checkoutEmailError)} type="email" autoComplete="email" className={checkoutInput} value={form.email} onChange={e => setForm({ ...form, email: e.target.value })} />
                {fieldError('checkout-email')}
              </div>
              <div className="min-w-0">
                <label htmlFor="checkout-phone" className="mb-1 block text-sm font-medium">Delivery phone</label>
                <input {...validation.field('checkout-phone', phoneError)} type="tel" autoComplete="tel-national" placeholder="10-digit mobile" className={checkoutInput} value={form.phone} onChange={e => setForm({ ...form, phone: e.target.value })} />
                {fieldError('checkout-phone')}
              </div>
              </div>
            </section>

            <section aria-labelledby="delivery-address-heading" className="storefront-surface space-y-4 p-4 sm:p-6">
              <h2 id="delivery-address-heading" className="text-lg font-bold">Delivery address</h2>
              {user && !addressesReady && <p role="status" className="text-sm text-slate-600">Loading saved addresses…</p>}

              {addressMode === 'saved' && savedAddresses.length > 1 && !editing && (
                <label className="block text-sm">
                  <span className="mb-1 block font-medium">Choose a saved address</span>
                  <select className={checkoutInput} value={selectedAddrId}
                    onChange={e => { setSelectedAddrId(e.target.value); recheckPin() }}>
                    {savedAddresses.map(address => (
                      <option key={address.id} value={String(address.id)}>
                        {address.label || address.addressLine1}{address.postalCode ? ' · ' + address.postalCode : ''}
                      </option>
                    ))}
                  </select>
                </label>
              )}

              {selectedAddress && !editing && (
                <div className="w-full space-y-2 rounded-xl border border-[var(--color-primary)] bg-[var(--color-primary-soft)] p-4 text-sm">
                  <div className="break-words">
                    <p className="font-bold text-[var(--color-primary-strong)]">{selectedAddress.label || 'Saved address'}</p>
                    <address className="mt-1 not-italic leading-snug text-[var(--color-text-muted)]">
                      {selectedAddress.name && <p>{selectedAddress.name}</p>}
                      <p>{selectedAddress.addressLine1}</p>
                      {selectedAddress.addressLine2 && <p>{selectedAddress.addressLine2}</p>}
                      <p>{[selectedAddress.city, selectedAddress.state].filter(Boolean).join(', ')} {selectedAddress.postalCode}</p>
                    </address>
                  </div>
                  <div className="flex flex-wrap gap-x-4 gap-y-2">
                    <button type="button" id="checkout-edit-address"
                      aria-describedby={savedAddressIncomplete && validation.errors['checkout-edit-address'] ? 'checkout-edit-address-error' : undefined}
                      className="min-h-10 font-semibold text-[var(--color-primary)] underline underline-offset-4" onClick={() => setEditing(selectedAddress)}>Edit address</button>
                    <button type="button" className="min-h-10 font-semibold text-[var(--color-error)] underline underline-offset-4" onClick={async () => {
                      const token = getToken()
                      if (!token || !confirm('Delete this address?')) return
                      try {
                        await apiDeleteMyAddress(selectedAddress.id, token)
                        const remaining = savedAddresses.filter(x => x.id !== selectedAddress.id)
                        const preferred = remaining.find(x => x.isDefault) || remaining[0]
                        setSavedAddresses(list => list.filter(x => x.id !== selectedAddress.id))
                        setSelectedAddrId(current => current === String(selectedAddress.id) ? (preferred ? String(preferred.id) : '') : current)
                        recheckPin()
                      } catch {
                        alert('Delete failed')
                      }
                    }}>Delete</button>
                  </div>
                  {savedAddressIncomplete && fieldError('checkout-edit-address')}
                </div>
              )}

              {editing && (
                <EditAddressInline key={editing.id} address={editing} onSaved={address => {
                  setSavedAddresses(list => list.map(x => String(x.id) === String(address.id) ? address : x))
                  recheckPin()
                  setEditing(null)
                }} onCancel={() => setEditing(null)} />
              )}

              {user && addressesReady && !editing && (addressMode === 'add' || (addressMode === 'saved' && !savedAddresses.length)) && (
                <AddAddressInline
                  firstAddress={savedAddresses.length === 0}
                  initiallyOpen
                  customerName={form.name.trim() || user.username}
                  customerEmail={form.email.trim() || user.email}
                  onCancel={addressMode === 'add' ? () => setAddressMode('saved') : undefined}
                  onAdded={address => {
                    setSavedAddresses(list => [...list, address])
                    setAddressMode('saved')
                    setSelectedAddrId(String(address.id))
                    recheckPin()
                  }}
                />
              )}

              {manualAddress && (
                <div className="space-y-2">
                  <div>
                    <input {...validation.field('checkout-shipping-line1', line1Error)} aria-label="Shipping address line 1"
                      autoComplete="shipping address-line1" placeholder="Address line 1" value={form.shipping.line1} className={checkoutInput}
                      onChange={e => setForm({ ...form, shipping: { ...form.shipping, line1: e.target.value } })} />
                    {fieldError('checkout-shipping-line1')}
                  </div>
                  <input aria-label="Shipping address line 2" placeholder="Address line 2 (optional)" value={form.shipping.line2}
                    className={checkoutInput} autoComplete="shipping address-line2"
                    onChange={e => setForm({ ...form, shipping: { ...form.shipping, line2: e.target.value } })} />
                  <div className="grid gap-2 sm:grid-cols-3 sm:gap-3">
                    <div>
                      <label htmlFor="checkout-shipping-city" className="mb-1 block text-xs">City</label>
                      <input {...validation.field('checkout-shipping-city', cityError)} className={checkoutInput} autoComplete="shipping address-level2"
                        value={form.shipping.city} onChange={e => setForm({ ...form, shipping: { ...form.shipping, city: e.target.value } })} />
                      {fieldError('checkout-shipping-city')}
                    </div>
                    <div>
                      <label htmlFor="checkout-shipping-state" className="mb-1 block text-xs">State</label>
                      <input {...validation.field('checkout-shipping-state', stateError)} className={checkoutInput} autoComplete="shipping address-level1"
                        value={form.shipping.state} onChange={e => setForm({ ...form, shipping: { ...form.shipping, state: e.target.value } })} />
                      {fieldError('checkout-shipping-state')}
                    </div>
                    <div>
                      <label htmlFor="checkout-shipping-pin" className="mb-1 block text-xs">PIN code</label>
                      <input {...validation.field('checkout-shipping-pin', pinError)} className={checkoutInput} autoComplete="shipping postal-code" inputMode="numeric" placeholder="6-digit PIN"
                        value={form.shipping.pincode} onChange={e => {
                          setForm({ ...form, shipping: { ...form.shipping, pincode: e.target.value } })
                          recheckPin()
                        }} />
                      {fieldError('checkout-shipping-pin')}
                    </div>
                  </div>
                  <label className="inline-flex items-center gap-2 text-sm">
                    <input type="checkbox" checked={saveProfile} onChange={e => setSaveProfile(e.target.checked)} />
                    Save this address to my profile
                  </label>
                </div>
              )}

              {!attempt && !editing && (selectedAddress || manualAddress) && (
                <div className="rounded-xl border border-[var(--color-border)] bg-[var(--color-page)] p-3 text-sm" aria-live="polite">
                  {!validShippingPin && <p className="text-slate-600">{selectedAddress ? 'Edit this address to add a valid six-digit PIN code.' : 'Enter a six-digit PIN code to check delivery availability.'}</p>}
                  {validShippingPin && !pinStatus && <p className="text-slate-600">Checking delivery availability…</p>}
                  {canDeliver && <p className="font-semibold text-[var(--color-primary)]">Delivery is available for this PIN code.</p>}
                  {pinStatus === 'unavailable' && <p className="text-red-700">Delivery is unavailable for this PIN code. Choose a different delivery address.</p>}
                  {pinStatus === 'error' && (
                    <p className="text-red-700">Could not check delivery availability. <button type="button" className="underline" onClick={recheckPin}>Try again</button></p>
                  )}
                </div>
              )}

              {user && addressesReady && !editing && addressMode !== 'add' && (
                <div className="flex flex-wrap gap-x-4 gap-y-2 text-sm">
                  {addressMode === 'saved' && savedAddresses.length > 0 && (
                    <button type="button" className="min-h-10 font-semibold text-[var(--color-primary)] underline underline-offset-4" onClick={() => setAddressMode('add')}>Add new address</button>
                  )}
                  <button type="button" className="min-h-10 font-semibold text-[var(--color-primary)] underline underline-offset-4" onClick={() => {
                    setAddressMode(manualAddress ? 'saved' : 'manual')
                    recheckPin()
                  }}>{manualAddress ? (savedAddresses.length ? 'Use a saved address' : 'Add a saved address') : 'Enter a different address'}</button>
                </div>
              )}
            </section>

            <div className="storefront-surface space-y-3 p-4 sm:p-6">
              <label className="inline-flex items-center gap-2 text-sm">
                <input type="checkbox" checked={form.billingSameAsShipping} onChange={e=>setForm({...form, billingSameAsShipping: e.target.checked})} />
                Billing same as shipping
              </label>
              {!form.billingSameAsShipping && (
                <div className="space-y-2">
                  <h2 className="text-lg font-bold">Billing address</h2>
                  <div>
                    <input {...validation.field('checkout-billing-line1', line1Error)} aria-label="Billing address line 1" className={checkoutInput}
                      autoComplete="billing address-line1" placeholder="Address line 1" value={form.billing.line1}
                      onChange={e => setForm({ ...form, billing: { ...form.billing, line1: e.target.value } })} />
                    {fieldError('checkout-billing-line1')}
                  </div>
                  <div className="grid gap-2 sm:grid-cols-3 sm:gap-3">
                    <div>
                      <label htmlFor="checkout-billing-city" className="block text-xs mb-1">City</label>
                      <input {...validation.field('checkout-billing-city', cityError)} className={checkoutInput} autoComplete="billing address-level2"
                        value={form.billing.city} onChange={e => setForm({ ...form, billing: { ...form.billing, city: e.target.value } })} />
                      {fieldError('checkout-billing-city')}
                    </div>
                    <div>
                      <label htmlFor="checkout-billing-state" className="block text-xs mb-1">State</label>
                      <input {...validation.field('checkout-billing-state', stateError)} className={checkoutInput} autoComplete="billing address-level1"
                        value={form.billing.state} onChange={e => setForm({ ...form, billing: { ...form.billing, state: e.target.value } })} />
                      {fieldError('checkout-billing-state')}
                    </div>
                    <div>
                      <label htmlFor="checkout-billing-pin" className="block text-xs mb-1">PIN code</label>
                      <input {...validation.field('checkout-billing-pin', pinError)} className={checkoutInput} autoComplete="billing postal-code"
                        inputMode="numeric" placeholder="6-digit PIN" value={form.billing.pincode}
                        onChange={e => setForm({ ...form, billing: { ...form.billing, pincode: e.target.value } })} />
                      {fieldError('checkout-billing-pin')}
                    </div>
                  </div>
                </div>
              )}
            </div>

            </fieldset>
            {msg && <div role="alert" className="text-red-600 text-sm">{msg}</div>}
            {notice && <div role="status" className="text-slate-700 text-sm">{notice}</div>}
            {attempt && !notice && (
              <p className="text-sm text-slate-600">Resume payment or check the status of your original checkout.</p>
            )}
          </form>
        <aside aria-labelledby="checkout-summary-heading" className="storefront-surface min-w-0 space-y-4 p-4 sm:p-6">
          <h2 id="checkout-summary-heading" className="text-xl font-bold">Order summary</h2>
          {summaryLines.length > 0 ? (
            <ul className="divide-y divide-[var(--color-border)]">
              {summaryLines.map(({ id, qty, product, line }) => (
                <li key={id} className="flex items-start gap-3 py-3 text-sm">
                  <div className="relative size-14 shrink-0 overflow-hidden rounded-lg border border-[var(--color-border)] bg-white">
                    <ImageWithFallback src={product?.primaryImageUrl || product?.image || '/media/placeholder.svg'}
                      fallbackSrc={product?.legacyImage} alt="" fill sizes="56px" className="object-contain p-1" />
                  </div>
                  <div className="min-w-0 flex-1 space-y-1">
                    <p className="break-words font-semibold">{product?.name ?? line?.productName ?? `Product #${id}`}</p>
                    <p className="text-xs text-[var(--color-text-muted)]">{[product?.packLabel?.trim(), `Qty ${qty}`].filter(Boolean).join(' · ')}</p>
                    {line && Number.isFinite(line.unitPrice) && <p className="text-xs text-[var(--color-text-muted)]">{checkoutCurrency.format(line.unitPrice)} each</p>}
                  </div>
                  {line && Number.isFinite(line.lineTotal) && <p className="shrink-0 font-semibold tabular-nums">{checkoutCurrency.format(line.lineTotal)}</p>}
                </li>
              ))}
            </ul>
          ) : <p className="text-sm text-[var(--color-text-muted)]">Your cart is empty.</p>}
          {quote ? (
            <dl className="space-y-3 border-t border-[var(--color-border)] pt-3 text-sm">
              <div className="flex justify-between gap-3"><dt>Subtotal</dt><dd className="tabular-nums">{checkoutCurrency.format(quote.subtotal + (quote.promotion?.discount ?? 0))}</dd></div>
              <CouponSavingsRow promotion={quote.promotion} />
              <DeliveryChargeRow delivery={quote.delivery} />
              <div className="flex items-baseline justify-between gap-3 font-bold text-[var(--color-primary-strong)]">
                <dt>{payable == null ? 'Merchandise total' : 'Total payable'}</dt><dd className="shrink-0 text-xl tabular-nums">{checkoutCurrency.format(quote.total)}</dd>
              </div>
              {summaryLines.some(({ product }) => Number(product?.gstRate) > 0) && (
                <div className="text-xs text-[var(--color-text-muted)]">
                  <dt className="sr-only">Tax information</dt><dd>Prices include applicable GST.</dd>
                </div>
              )}
            </dl>
          ) : items.length > 0 && <p className="text-sm text-[var(--color-text-muted)]">The payable amount will be confirmed before payment.</p>}
          {!attempt && items.length > 0 && <StorefrontCoupon {...coupon} promotion={quote?.promotion} disabled={loading || confirmed} />}
          {!attempt && <DeliveryProgress delivery={quote?.delivery} />}
          <button type="submit" form="checkoutForm" disabled={loading || confirmed || !attemptKey || attemptOwner !== attemptKey || (!attempt && (!items.length || !canDeliver || payable == null || requiredContacts.length > 0))} className="storefront-button-primary w-full disabled:cursor-not-allowed disabled:opacity-60 disabled:!transform-none">
            {loading || confirmed ? 'Processing…' : attempt?.pending ? 'Check payment status' : attempt ? 'Resume payment' : payable != null ? `Pay ${checkoutCurrency.format(payable)}` : 'Continue to payment'}
          </button>
          <p className="text-center text-xs text-[var(--color-text-muted)]">Secure payment via Razorpay</p>
          {attempt && !attempt.opened && !attempt.pending && attemptKey && (
            <button type="button" disabled={loading || confirmed} className="block w-full text-center text-sm font-medium text-[var(--color-primary)] underline" onClick={() => {
              sessionStorage.removeItem(attemptKey)
              setAttempt(null)
              setMsg(null)
            }}>Edit checkout details</button>
          )}
        </aside>
      </div>
    </main>
  )
}
