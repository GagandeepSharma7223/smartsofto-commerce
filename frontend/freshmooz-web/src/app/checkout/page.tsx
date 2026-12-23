"use client"

import { useCallback, useEffect, useRef, useState } from 'react'
import Link from 'next/link'
import ImageWithFallback from '@/components/ImageWithFallback'
import PaymentRecovery from '@/components/PaymentRecovery'
import { canOpenPayment, paymentMessage, rememberCheckout } from '@/lib/payment-recovery'
import CheckoutProgress from '@/components/CheckoutProgress'
import ContactVerification, { useContactVerification } from '@/components/ContactVerification'
import { DeliveryChargeRow, DeliveryOptions, DeliveryProgress, IncludedGstRow } from '@/components/DeliveryQuoteDetails'
import ConfirmationDialog from '@/components/ConfirmationDialog'
import StorefrontCoupon, { clearAppliedCoupon, CouponSavingsRow, useStorefrontCoupon } from '@/components/StorefrontCoupon'
import { clearCart, matchesCartQuote, readCart, remainingAfterPurchase, removeFromCart, sameCart, setQty, subscribeToCart, writeCart, type CartItem } from '@/lib/cart'
import { formatStorefrontPrice } from '@/lib/storefront'
import { CheckoutTotalChanged, priceCart, fetchProducts, apiGetMyClientProfile, apiUpsertMyClientProfile, apiListMyAddresses, apiDeleteMyAddress, startRazorpayCheckout, verifyRazorpayCheckout, type ApiProduct, type CartPrice, type ClientAddress, type DeliveryMethod, type RazorpayCheckoutRequest, type RazorpayCheckoutResult } from '@/lib/api'
import { AddAddressInline, EditAddressInline } from '@/components/CustomerAddressForms'
import { useClientUser, getToken, getUser, type AuthUser } from '@/lib/auth'
import { checkoutConfirmationKey, openRazorpayCheckout } from '@/lib/razorpay'
import { useRouter } from 'next/navigation'
import { checkoutEligibility, deliveryCheckoutMessage, normalizeDeliveryPin, readDeliveryPin, readDeliveryMethod, rememberDeliveryMethod } from '@/lib/delivery'
import { emailError, FieldError, requiredField, useFieldValidation } from '@/components/FieldValidation'
import { deliveryPhoneError, maskDeliveryPhone, normalizeDeliveryPhone, savedCheckoutPhone } from '@/lib/delivery-phone'

const checkoutInput = 'storefront-input min-w-0 !rounded-xl !px-3 !py-2 text-base sm:text-sm'
const checkoutCurrency = { format: (amount: number) => formatStorefrontPrice(amount, 'INR') }
const nameError = requiredField('Enter your full name.')
const checkoutEmailError = (value: string) => emailError(value) ?? (/.+@.+\..+/.test(value) ? undefined : 'Enter a valid email address.')
const phoneError = (value: string) => normalizeDeliveryPhone(value) ? undefined : deliveryPhoneError
const line1Error = requiredField('Enter address line 1.')
const cityError = requiredField('Enter your city.')
const stateError = requiredField('Enter your state.')
const pinError = (value: string) => normalizeDeliveryPin(value) ? undefined : 'Enter a six-digit PIN code.'


export default function CheckoutPage() {
  const user = useClientUser()
  if (!user) return <main className="storefront-shell py-6">
    {user === undefined ? 'Checking your sign-in…' : <Link href="/login">Sign in to continue checkout</Link>}
  </main>
  return <RetailCheckout key={user.id} user={user} />
}

function RetailCheckout({ user }: { user: AuthUser }) {
  const router = useRouter()

  const [items, setItems] = useState<{ id: string; qty: number }[]>([])
  const [deliveryMethod, setDeliveryMethod] = useState<DeliveryMethod>('Flexible')
  useEffect(() => { setDeliveryMethod(readDeliveryMethod()) }, [])
  const [pricing, setPricing] = useState<{ key: string; quote: CartPrice | null; error?: string } | null>(null)
  const coupon = useStorefrontCoupon()
  const couponCode = coupon.code
  const [products, setProducts] = useState<ApiProduct[]>([])
  const [loading, setLoading] = useState(false)
  const submitting = useRef(false)
  const [readyOwner, setReadyOwner] = useState('')
  const [recoveryVersion, setRecoveryVersion] = useState(0)
  const [lastCheckoutId, setLastCheckoutId] = useState<string>()
  const ready = !!user.id && readyOwner === user.id
  const [confirmed, setConfirmed] = useState(false)
  const [msg, setMsg] = useState<string | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const [retryPayment, setRetryPayment] = useState(false)
  const showFailedPayment = useCallback((failed: boolean) => {
    setRetryPayment(failed)
    if (failed) {
      setNotice(null)
      setMsg(null)
    }
  }, [])
  const validation = useFieldValidation()
  const fieldError = (id: string) => <FieldError id={id} message={validation.errors[id]} />

  const [form, setForm] = useState(() => ({
    name: '',
    email: user.email || '',
    phone: '',
    shipping: {
      line1: '',
      line2: '',
      city: '',
      state: '',
      pincode: readDeliveryPin(user.id)
    }
  }))

  // Saved/profile helpers
  const [saveProfile, setSaveProfile] = useState(true)
  const [savedAddresses, setSavedAddresses] = useState<ClientAddress[]>([])
  const [addressesReady, setAddressesReady] = useState(false)
  const [addressMode, setAddressMode] = useState<'saved' | 'add' | 'manual'>('saved')
  const [selectedAddrId, setSelectedAddrId] = useState<string>('')
  const selectedAddress = addressMode === 'saved' ? savedAddresses.find(x => String(x.id) === selectedAddrId) : undefined
  const [phoneOverride, setPhoneOverride] = useState<{ value: string; save: boolean }>()
  const [profilePhone, setProfilePhone] = useState('')
  const savedPhone = savedCheckoutPhone(selectedAddress?.phone, profilePhone)
  const deliveryPhone = selectedAddress ? phoneOverride?.value ?? savedPhone ?? '' : form.phone
  const savedAddressIncomplete = selectedAddress &&
    (!(selectedAddress.city ?? form.shipping.city).trim() || !(selectedAddress.state ?? form.shipping.state).trim())
  const [editing, setEditing] = useState<ClientAddress | null>(null)
  const [pinRetry, setPinRetry] = useState(0)
  const manualAddress = addressMode === 'manual'
  const shippingPin = normalizeDeliveryPin(manualAddress ? form.shipping.pincode : selectedAddress?.postalCode)
  const validShippingPin = !!shippingPin
  const pinCheckKey = addressesReady && !editing && validShippingPin
    ? `${manualAddress ? 'manual' : selectedAddrId}:${shippingPin}:${pinRetry}`
    : null
  const recheckPin = () => setPinRetry(value => value + 1)

  // Load cart
  useEffect(() => {
    return subscribeToCart(() => {
      const current = readCart()
      setItems(previous => sameCart(previous, current) ? previous : current)
    })
  }, [])

  const userId = user.id
  const verification = useContactVerification(userId)
  const requiredContacts = (['email', 'mobile'] as const).filter(channel => {
    const contact = verification.status?.[channel]
    return contact?.required && !contact.verifiedAtUtc
  })

  // Prefill user and profile + saved addresses
  useEffect(() => {
    if (user && typeof user === 'object') {
      const token = getToken()
      if (token) {
        let active = true
        apiGetMyClientProfile(token)
          .then(profile => {
            if (!active) return
            setProfilePhone(profile?.phoneNumber ?? profile?.phone ?? '')
            if (!profile) {
              setForm(f => ({ ...f, name: f.name || user.displayName || '' }))
              return
            }
            setForm(f => ({
              ...f,
              name: f.name || profile.name || user.displayName || '',
              email: f.email || (profile.email || ''),
              phone: f.phone || profile.phoneNumber || profile.phone || '',
              shipping: {
                ...f.shipping,
                line1: f.shipping.line1 || (profile.addressLine1 || ''),
                line2: f.shipping.line2 || (profile.addressLine2 || ''),
                city: profile.city || f.shipping.city,
                state: profile.state || f.shipping.state,
                pincode: f.shipping.pincode || profile.postalCode || ''
              }
            }))
          })
          .catch(() => { if (active) setForm(f => ({ ...f, name: f.name || user.displayName || '' })) })
        apiListMyAddresses(token)
          .then(list => {
            if (!active) return
            const normalized = Array.isArray(list) ? list : []
            setSavedAddresses(normalized)
            const chosenPin = readDeliveryPin(user.id)
            const matching = normalized.find(a => chosenPin && normalizeDeliveryPin(a.postalCode) === chosenPin)
            if (chosenPin && !matching && normalized.length) setAddressMode('add')
            const preferred = matching || normalized.find(a => a.isDefault) || normalized[0]
            setSelectedAddrId(preferred ? String(preferred.id) : '')
          })
          .catch(() => { if (active) setSavedAddresses([]) })
          .finally(() => { if (active) setAddressesReady(true) })
        return () => { active = false }
      }
    }
  }, [user])

  const quoteAddressId = selectedAddress?.id
  const includeQuoteAddress = manualAddress && (!!couponCode || !!verification.status?.mobile.verifiedAtUtc)
  const line1 = includeQuoteAddress ? form.shipping.line1 : ''
  const line2 = includeQuoteAddress ? form.shipping.line2 : ''
  const city = includeQuoteAddress ? form.shipping.city : ''
  const state = includeQuoteAddress ? form.shipping.state : ''
  const quoteKey = JSON.stringify([items, pinCheckKey, userId, recoveryVersion, couponCode, deliveryMethod,
    verification.status?.email.verifiedAtUtc, verification.status?.mobile.verifiedAtUtc,
    line1, line2, city, state])
  useEffect(() => {
    if (!ready || !items.length) return
    const controller = new AbortController()
    const token = pinCheckKey || couponCode ? getToken() ?? undefined : undefined
    const delivery = pinCheckKey
      ? quoteAddressId && token ? { shippingAddressId: Number(quoteAddressId), token } : {
        pin: shippingPin, token,
        shippingAddress: includeQuoteAddress ? { line1, line2, city, state, pincode: shippingPin, country: 'India' } : undefined
      }
      : undefined
    const timer = window.setTimeout(() => {
      priceCart(items.map(i => ({ productId: i.id, qty: i.qty })), controller.signal, delivery, couponCode, token, deliveryMethod)
        .then(quote => {
          if (controller.signal.aborted) return
          setPricing({ key: quoteKey, quote })
        })
        .catch(error => {
          if (!controller.signal.aborted) setPricing({ key: quoteKey, quote: null,
            error: error instanceof Error ? error.message : undefined })
        })
    }, 200)
    return () => { window.clearTimeout(timer); controller.abort() }
  }, [ready, items, pinCheckKey, quoteAddressId, shippingPin, couponCode, deliveryMethod, quoteKey, includeQuoteAddress, line1, line2, city, state])

  // Fetch products for summary lines
  useEffect(() => {
    fetchProducts()
      .then(list => setProducts(Array.isArray(list) ? list : []))
      .catch(() => setProducts([]))
  }, [])

  const candidate = pricing?.key === quoteKey ? pricing.quote : null
  const quote = ready && candidate && matchesCartQuote(items, candidate) ? candidate : null
  const eligibility = checkoutEligibility(quote)
  const payable = eligibility === 'ready' ? quote?.total ?? null : null
  const quoteFailed = pricing?.key === quoteKey && !quote
  const summaryLines = items.map(item => ({
    ...item,
    product: products.find(product => product.id === item.id),
    line: quote?.items.find(line => String(line.productId) === item.id),
  }))

  const placeOrder = async (e: React.FormEvent) => {
    e.preventDefault()
    if (submitting.current || confirmed || !ready) return
    if (requiredContacts.length) {
      setMsg('Complete account verification before continuing to payment.')
      return
    }
    const token = getToken()
    if (!token || !userId || getUser()?.id !== userId) { setMsg('Sign in to continue checkout.'); return }
    submitting.current = true
    setLoading(true)
    setMsg(null)
    setNotice(null)
    let started = false
    let checkoutId: string | undefined
    let fulfilled = false
    const confirmOrder = (result: RazorpayCheckoutResult, paidCart: CartItem[]) => {
      if (result.status !== 'completed' || !result.orderId || getToken() !== token) return false
      fulfilled = true
      setConfirmed(true)
      rememberDeliveryMethod('Flexible')
      rememberCheckout(userId)
      let destination = '/order/' + result.orderId
      try {
        sessionStorage.setItem(checkoutConfirmationKey, JSON.stringify({
          userId, orderId: result.orderId, total: (result.amountPaise / 100).toFixed(2)
        }))
        destination = '/order/success?orderId=' + encodeURIComponent(result.orderId)
      } catch { /* The authenticated order page also works without session storage. */ }
      const remaining = remainingAfterPurchase(readCart(), paidCart)
      try {
        if (remaining.length) writeCart(remaining)
        else clearCart()
        clearAppliedCoupon(couponCode)
      } finally {
        router.replace(destination)
      }
      return true
    }
    try {
      if (payable == null) {
        setMsg(deliveryCheckoutMessage(quote) || 'Confirm your order total before continuing to payment.')
        return
      }
      if (!validation.validate({
        'checkout-name': nameError(form.name),
        'checkout-email': checkoutEmailError(form.email),
        'checkout-phone': phoneError(deliveryPhone),
        'checkout-edit-address': savedAddressIncomplete ? 'Edit the saved delivery address to add its city and state.' : undefined,
        ...(!selectedAddress && {
          'checkout-shipping-line1': line1Error(form.shipping.line1),
          'checkout-shipping-city': cityError(form.shipping.city),
          'checkout-shipping-state': stateError(form.shipping.state),
          'checkout-shipping-pin': pinError(form.shipping.pincode),
        }),
      })) {
        return
      }

      const cart = readCart()
      if (!cart.length) { setMsg('Your cart is empty.'); return }
      if (!sameCart(cart, items)) { setMsg('Your cart changed. Review the updated total before paying.'); return }
      const payload = cart.map(i => ({ productId: Number(i.id), quantity: i.qty }))
      const shipping = { ...form.shipping, country: 'India' }
      const profile = await apiGetMyClientProfile(token)
      if (!profile || profile.hasClientProfile === false) {
        await apiUpsertMyClientProfile({
          name: profile?.name || user?.displayName || form.name.trim(),
          email: profile?.email || user?.email || form.email.trim(),
        }, token)
      }
      const checkoutPricing = { deliveryMethod, couponCode: couponCode || undefined, expectedAmountPaise: Math.round(payable * 100) }
      const phone = normalizeDeliveryPhone(deliveryPhone)!
      const request: RazorpayCheckoutRequest = selectedAddress
        ? { items: payload, shippingAddressId: Number(selectedAddress.id),
            shippingPhone: phoneOverride || !savedPhone ? phone : undefined,
            saveDeliveryPhone: phoneOverride?.save || undefined, ...checkoutPricing }
        : { items: payload, shippingAddress: { ...shipping, name: form.name.trim(), phone }, saveShippingAddress: saveProfile, ...checkoutPricing }
      if (getToken() !== token || !sameCart(cart, readCart())) {
        setMsg('Your cart or sign-in changed. Refresh before continuing.')
        return
      }
      started = true
      const result = await startRazorpayCheckout(request, crypto.randomUUID(), token)
      if (getToken() !== token || confirmOrder(result, cart)) return
      checkoutId = result.checkoutId
      if (!canOpenPayment(result, checkoutPricing.expectedAmountPaise) || !result.razorpayOrderId) {
        setNotice(paymentMessage[result.status] || 'Check the original payment before continuing.')
        return
      }
      rememberCheckout(userId, { checkoutId: result.checkoutId, cart, couponCode })
      const outcome = await openRazorpayCheckout({
        key: result.keyId, order_id: result.razorpayOrderId,
        amount: result.amountPaise, currency: result.currency, name: 'FreshMooz',
        prefill: { name: form.name, email: form.email },
        theme: { color: '#6FAF3D' }
      })
      if (getToken() !== token) return
      if (typeof outcome === 'string') return
      const verified = await verifyRazorpayCheckout(result.checkoutId, outcome, token)
      if (verified.checkoutId !== result.checkoutId || !confirmOrder(verified, cart)) {
        setNotice('Payment verification is in progress. Please check the original payment below.')
      }
    } catch (err) {
      if (!fulfilled) setMsg(err instanceof CheckoutTotalChanged ? 'Your total changed. Review the updated price before paying.'
        : started ? 'We could not confirm this payment. Check Status before trying again.'
        : err instanceof Error ? err.message : 'Could not start checkout. Check your details and try again.')
    } finally {
      if (started && !fulfilled) {
        setLastCheckoutId(checkoutId)
        setReadyOwner('')
        setRecoveryVersion(value => value + 1)
        window.scrollTo(0, 0)
      }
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
      {msg && <div role="alert" className="text-red-600 text-sm">{msg}</div>}
      {notice && <div role="status" className="text-slate-700 text-sm">{notice}</div>}
      <PaymentRecovery key={recoveryVersion} userId={userId} initialId={lastCheckoutId} onReady={setReadyOwner} onFailed={showFailedPayment} />
        <div className="grid items-start gap-5 lg:grid-cols-[minmax(0,1.75fr)_minmax(18rem,1fr)] lg:gap-8">
          <form id="checkoutForm" onSubmit={placeOrder} noValidate className="min-w-0 space-y-4">
            {verification.status && requiredContacts.length > 0 && (
              <ContactVerification status={verification.status} channels={requiredContacts} onVerified={verification.update} />
            )}
            {verification.error && (
              <p role="status" className="text-sm text-[var(--color-text-muted)]">
                {verification.error} <button type="button" className="underline" onClick={verification.reload}>Try again</button>
              </p>
            )}
            <fieldset disabled={loading || confirmed} className="min-w-0 space-y-4">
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
                {selectedAddress && savedPhone && !phoneOverride ? <>
                  <p className="mb-1 text-sm font-medium">Delivery phone</p>
                  <div className="flex flex-wrap items-center gap-3 text-sm">
                    <span>{maskDeliveryPhone(savedPhone)}</span>
                    <button type="button" className="font-semibold underline" onClick={() => setPhoneOverride({ value: '', save: false })}>Change</button>
                  </div>
                </> : <>
                  <label htmlFor="checkout-phone" className="mb-1 block text-sm font-medium">Delivery phone</label>
                  <input {...validation.field('checkout-phone', phoneError)} type="tel" autoComplete="tel-national" placeholder="10-digit mobile" className={checkoutInput}
                    value={deliveryPhone} onChange={e => selectedAddress
                      ? setPhoneOverride({ value: e.target.value, save: phoneOverride?.save ?? false })
                      : setForm({ ...form, phone: e.target.value })} />
                  {selectedAddress && <label className="mt-2 flex items-center gap-2 text-sm">
                    <input type="checkbox" checked={phoneOverride?.save ?? false} disabled={!normalizeDeliveryPhone(phoneOverride?.value)}
                      onChange={e => setPhoneOverride({ value: deliveryPhone, save: e.target.checked })} />
                    Save this number for this address
                  </label>}
                  {selectedAddress && savedPhone && <button type="button" className="mt-1 text-sm underline"
                    onClick={() => setPhoneOverride(undefined)}>Use saved number</button>}
                </>}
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
                    onChange={e => { setPhoneOverride(undefined); setSelectedAddrId(e.target.value); recheckPin() }}>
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
                      {maskDeliveryPhone(selectedAddress.phone) && <p>{maskDeliveryPhone(selectedAddress.phone)}</p>}
                    </address>
                  </div>
                  <div className="flex flex-wrap gap-x-4 gap-y-2">
                    <button type="button" id="checkout-edit-address"
                      aria-describedby={savedAddressIncomplete && validation.errors['checkout-edit-address'] ? 'checkout-edit-address-error' : undefined}
                      className="min-h-10 font-semibold text-[var(--color-primary)] underline underline-offset-4" onClick={() => setEditing(selectedAddress)}>Edit address</button>
                    <ConfirmationDialog title="Remove this address?" description="You can add it again at any time." confirmLabel="Remove address"
                      trigger={<button type="button" className="min-h-10 font-semibold text-[var(--color-error)] underline underline-offset-4">Delete</button>}
                      onConfirm={async () => {
                      const token = getToken()
                      if (!token) { setMsg('Sign in to manage addresses.'); return }
                      try {
                        await apiDeleteMyAddress(selectedAddress.id, token)
                        const remaining = savedAddresses.filter(x => x.id !== selectedAddress.id)
                        const preferred = remaining.find(x => x.isDefault) || remaining[0]
                        setSavedAddresses(list => list.filter(x => x.id !== selectedAddress.id))
                        setPhoneOverride(undefined)
                        setSelectedAddrId(current => current === String(selectedAddress.id) ? (preferred ? String(preferred.id) : '') : current)
                        recheckPin()
                      } catch {
                        setMsg('Could not remove this address. Please try again.')
                      }
                    }} />
                  </div>
                  {savedAddressIncomplete && fieldError('checkout-edit-address')}
                </div>
              )}

              {editing && (
                <EditAddressInline key={editing.id} address={editing} onSaved={address => {
                  setSavedAddresses(list => list.map(x => String(x.id) === String(address.id) ? address : x))
                  setPhoneOverride(undefined)
                  recheckPin()
                  setEditing(null)
                }} onCancel={() => setEditing(null)} />
              )}

              {user && addressesReady && !editing && (addressMode === 'add' || (addressMode === 'saved' && !savedAddresses.length)) && (
                <AddAddressInline
                  firstAddress={savedAddresses.length === 0}
                  initiallyOpen
                  customerName={form.name.trim() || user.displayName || ''}
                  customerEmail={form.email.trim() || user.email}
                  onCancel={addressMode === 'add' ? () => setAddressMode('saved') : undefined}
                  onAdded={address => {
                    setSavedAddresses(list => [...list, address])
                    setPhoneOverride(undefined)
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

              {!editing && (selectedAddress || manualAddress) && (
                <div className="rounded-xl border border-[var(--color-border)] bg-[var(--color-page)] p-3 text-sm" aria-live="polite">
                  {!validShippingPin && <p className="text-slate-600">{selectedAddress ? 'Edit this address to add a valid six-digit PIN code.' : 'Enter a six-digit PIN code to check delivery availability.'}</p>}
                  {validShippingPin && items.length > 0 && !quote?.delivery && !quoteFailed && <p className="text-slate-600">Checking delivery availability…</p>}
                  {quote?.delivery?.serviceable && <p className="font-semibold text-[var(--color-primary)]">Delivery is available for this PIN code.</p>}
                  {quoteFailed && (
                    <p className="text-red-700">{pricing?.error || 'Could not check delivery availability.'} <button type="button" className="underline" onClick={recheckPin}>Try again</button></p>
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

            <p className="text-sm text-[var(--color-text-muted)]">Your delivery address is also your billing address.</p>
            </fieldset>
          </form>
        <aside aria-labelledby="checkout-summary-heading" className="storefront-surface min-w-0 space-y-4 p-4 sm:p-6">
          <h2 id="checkout-summary-heading" className="text-xl font-bold">Order summary</h2>
          {retryPayment && <p role="status" className="rounded-lg border border-amber-200 bg-amber-50 px-3 py-2 text-sm text-amber-950">
            Payment failed. Review your order and retry below.
          </p>}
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
                    {retryPayment && <div className="flex flex-wrap items-center gap-2 text-xs">
                      <button className="min-h-8 rounded border px-2" type="button" disabled={loading || confirmed || qty <= 1}
                        aria-label={'Decrease quantity for ' + (product?.name ?? line?.productName ?? 'product')} onClick={() => setQty(id, qty - 1)}>−</button>
                      <button className="min-h-8 rounded border px-2" type="button"
                        disabled={loading || confirmed || product?.quantity == null || qty + 1 > product.quantity}
                        aria-label={'Increase quantity for ' + (product?.name ?? line?.productName ?? 'product')} onClick={() => setQty(id, qty + 1)}>+</button>
                      <button type="button" className="underline" disabled={loading || confirmed} onClick={() => removeFromCart(id)}>Remove</button>
                    </div>}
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
                <dt>{payable != null ? 'Total payable' : quote.delivery?.deliveryCharge != null ? 'Order total' : 'Merchandise total'}</dt><dd className="shrink-0 text-xl tabular-nums">{checkoutCurrency.format(quote.total)}</dd>
              </div>
              <IncludedGstRow taxes={quote.taxes} />
            </dl>
          ) : items.length > 0 && <p className="text-sm text-[var(--color-text-muted)]">The payable amount will be confirmed before payment.</p>}
          {items.length > 0 && <StorefrontCoupon {...coupon} welcomeOffer={quote?.welcomeOffer} promotion={quote?.promotion} disabled={loading || confirmed} />}
          <DeliveryOptions delivery={quote?.delivery} method={deliveryMethod} subtotal={quote?.subtotal}
            onChange={method => { rememberDeliveryMethod(method); setDeliveryMethod(method) }} />
          <DeliveryProgress delivery={quote?.delivery} />
          <button type="submit" form="checkoutForm" disabled={!ready || loading || confirmed || payable == null || requiredContacts.length > 0} className="storefront-button-primary w-full disabled:cursor-not-allowed disabled:opacity-60 disabled:!transform-none">
            {loading || confirmed ? 'Processing…' : !ready ? 'Check payment status' : payable != null
              ? retryPayment ? `Retry payment · ${checkoutCurrency.format(payable)}` : `Pay ${checkoutCurrency.format(payable)}` : 'Continue to payment'}
          </button>
          {!loading && !confirmed && (payable == null || requiredContacts.length > 0) &&
            <p role="status" className="text-sm text-[var(--color-text-muted)]">
              {!items.length ? 'Your cart is empty.' : requiredContacts.length > 0 ? 'Complete the required account verification to pay.'
                : !validShippingPin ? 'Enter a valid delivery address and PIN code.' : pricing?.error || deliveryCheckoutMessage(quote)}
            </p>}
          <p className="text-center text-xs text-[var(--color-text-muted)]">Secure payment via Razorpay</p>
        </aside>
        </div>
    </main>
  )
}
