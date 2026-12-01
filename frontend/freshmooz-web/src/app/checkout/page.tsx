"use client"

import { useEffect, useMemo, useRef, useState } from 'react'
import { clearCart, readCart, writeCart, type CartItem } from '@/lib/cart'
import { priceCart, fetchProducts, apiGetMyClientProfile, apiUpsertMyClientProfile, apiListMyAddresses, apiDeleteMyAddress, checkDeliveryPin, startRazorpayCheckout, verifyRazorpayCheckout, type ClientAddress, type RazorpayCheckoutRequest, type RazorpayCheckoutResult, type RazorpayPaymentProof } from '@/lib/api'
import { AddAddressInline, EditAddressInline } from '@/components/CustomerAddressForms'
import { useClientUser, getToken } from '@/lib/auth'
import { checkoutConfirmationKey, openRazorpayCheckout } from '@/lib/razorpay'
import { useRouter } from 'next/navigation'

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
  const [pricing, setPricing] = useState<any | null>(null)
  const [products, setProducts] = useState<any[]>([])
  const [loading, setLoading] = useState(false)
  const submitting = useRef(false)
  const [attempt, setAttempt] = useState<CheckoutAttempt | null>(null)
  const [attemptOwner, setAttemptOwner] = useState<string | null>(null)
  const [confirmed, setConfirmed] = useState(false)
  const [msg, setMsg] = useState<string | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const [errors, setErrors] = useState<Record<string, string>>({})

  const [form, setForm] = useState({
    name: '',
    email: '',
    phone: '',
    shipping: {
      line1: '',
      line2: '',
      city: 'Gurugram',
      state: 'Haryana',
      pincode: ''
    },
    billingSameAsShipping: true,
    billing: {
      line1: '',
      line2: '',
      city: 'Gurugram',
      state: 'Haryana',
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
          if (!controller.signal.aborted) setPinCheck({ key: pinCheckKey, status: serviceable ? 'available' : 'unavailable' })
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

  const mark = (key: string, message?: string) => {
    setErrors(prev => {
      const next = { ...prev }
      if (!message) delete next[key]
      else next[key] = message
      return next
    })
  }
  const has = (key: string) => !!errors[key]

  // Load cart
  useEffect(() => { setItems(readCart()) }, [])

  const userId = user?.id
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

  // Price cart via API
  useEffect(() => {
    if (!items.length) { setPricing(null); return }
    priceCart(items.map(i => ({ productId: i.id, qty: i.qty })))
      .then(setPricing)
      .catch(() => setPricing(null))
  }, [items])

  // Fetch products for summary lines
  useEffect(() => {
    fetchProducts()
      .then(list => setProducts(Array.isArray(list) ? list : []))
      .catch(() => setProducts([]))
  }, [])

  const localLines = useMemo(() => {
    if (!items.length || !products.length) return [] as Array<{ productId: string; name: string; description?: string; qty: number; lineTotal: number }>
    return items
      .map(i => {
        const p = products.find((x: any) => String(x.id) === String(i.id))
        if (!p) return null
        return { productId: String(p.id), name: p.name, description: p.description, qty: i.qty, lineTotal: Number(p.price) * i.qty }
      })
      .filter(Boolean) as Array<{ productId: string; name: string; description?: string; qty: number; lineTotal: number }>
  }, [items, products])

  const totals = useMemo(() => {
    if (pricing) return { subtotal: Number(pricing.subtotal ?? 0), taxes: Number(pricing.taxes ?? 0), total: Number(pricing.total ?? 0) }
    const subtotal = localLines.reduce((s, l) => s + l.lineTotal, 0)
    return { subtotal, taxes: 0, total: subtotal }
  }, [pricing, localLines])

  const validPin = (p: string) => /^\d{6}$/.test(p.replace(/[\s-]/g, '').trim())
  const validCity = (c: string) => /^gurugram$/i.test(c.trim())

  const placeOrder = async (e: React.FormEvent) => {
    e.preventDefault()
    if (submitting.current || confirmed || !attemptKey || attemptOwner !== attemptKey) return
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
      if (!canDeliver) {
        setMsg(pinStatus === 'unavailable' ? 'Delivery is unavailable for this PIN code.' : 'Confirm delivery availability before continuing.')
        return
      }
      const errs: Record<string, string> = {}
      const emailOk = /.+@.+\..+/.test(form.email)
      const phoneOk = /^\d{10}$/.test(form.phone.trim())
      if (!form.name.trim()) errs['name'] = 'Required'
      if (!emailOk) errs['email'] = 'Invalid email'
      if (!phoneOk) errs['phone'] = '10-digit number'
      if (!selectedAddress && !form.shipping.line1.trim()) errs['shipping.line1'] = 'Required'
      if (!validCity(selectedAddress?.city ?? form.shipping.city)) errs['shipping.city'] = 'Only Gurugram'
      if ((selectedAddress?.state ?? form.shipping.state).trim().toLowerCase() !== 'haryana') errs['shipping.state'] = 'Must be Haryana'
      if (!validPin(form.shipping.pincode) && !selectedAddress) errs['shipping.pincode'] = 'Enter 6-digit pincode'
      if (!form.billingSameAsShipping) {
        if (!form.billing.line1.trim()) errs['billing.line1'] = 'Required'
        if (!validCity(form.billing.city)) errs['billing.city'] = 'Only Gurugram'
        if (form.billing.state.trim().toLowerCase() !== 'haryana') errs['billing.state'] = 'Must be Haryana'
        if (!validPin(form.billing.pincode)) errs['billing.pincode'] = 'Enter 6-digit pincode'
      }
      setErrors(errs)
      if (Object.keys(errs).length) { setMsg('Please check your contact and shipping details.'); return }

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
      const request: RazorpayCheckoutRequest = selectedAddress
        ? { items: payload, shippingAddressId: Number(selectedAddress.id) }
        : { items: payload, shippingAddress: { ...shipping, name: form.name.trim(), phone: form.phone.trim() } }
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
    <div className="landing">
      <main className="max-w-3xl mx-auto px-4 pt-4 pb-8 grid md:grid-cols-2 gap-8">
        <div>
          <h1 className="text-2xl font-bold mb-4">Checkout</h1>
          <form id="checkoutForm" onSubmit={placeOrder} className="space-y-5">
            <fieldset disabled={loading || !!attempt || confirmed} className="min-w-0 space-y-5">
            <div className="grid md:grid-cols-2 gap-4">
              <div>
                <label className="block text-sm mb-1">Full name</label>
                <input className={`w-full border border-[#E7E1D6] rounded-xl px-3 py-2 ${has('name') ? 'border-red-500 focus:ring-2 focus:ring-red-500' : 'border-[#E7E1D6]'}`} value={form.name} onChange={e => { setForm({ ...form, name: e.target.value }); mark('name', e.target.value.trim() ? undefined : 'Required') }} />
              </div>
              <div>
                <label className="block text-sm mb-1">Email</label>
                <input type="email" className={`w-full border border-[#E7E1D6] rounded-xl px-3 py-2 ${has('email') ? 'border-red-500 focus:ring-2 focus:ring-red-500' : 'border-[#E7E1D6]'}`} value={form.email} onChange={e => { setForm({ ...form, email: e.target.value }); mark('email', /.+@.+\..+/.test(e.target.value) ? undefined : 'Invalid email') }} />
              </div>
              <div>
                <label className="block text-sm mb-1">Phone</label>
                <input type="tel" placeholder="10-digit mobile" className={`w-full border border-[#E7E1D6] rounded-xl px-3 py-2 ${has('phone') ? 'border-red-500 focus:ring-2 focus:ring-red-500' : 'border-[#E7E1D6]'}`} value={form.phone} onChange={e => { setForm({ ...form, phone: e.target.value }); mark('phone', /^\d{10}$/.test(e.target.value.trim()) ? undefined : '10-digit number') }} />
              </div>
            </div>

            <section aria-labelledby="shipping-address-heading" className="space-y-3">
              <h2 id="shipping-address-heading" className="font-semibold">Shipping Address (Gurugram only)</h2>
              {user && !addressesReady && <p role="status" className="text-sm text-slate-600">Loading saved addresses…</p>}

              {addressMode === 'saved' && savedAddresses.length > 1 && !editing && (
                <label className="block text-sm">
                  <span className="block mb-1">Choose a saved address</span>
                  <select className="w-full border border-[#E7E1D6] rounded-xl px-3 py-2" value={selectedAddrId}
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
                <div className="border border-[#E7E1D6] rounded-xl p-4 space-y-3 text-sm">
                  <div className="break-words">
                    <p className="font-semibold">{selectedAddress.label || 'Saved address'}</p>
                    <address className="mt-1 not-italic text-slate-700">
                      {selectedAddress.name && <p>{selectedAddress.name}</p>}
                      <p>{selectedAddress.addressLine1}</p>
                      {selectedAddress.addressLine2 && <p>{selectedAddress.addressLine2}</p>}
                      <p>{[selectedAddress.city, selectedAddress.state].filter(Boolean).join(', ')} {selectedAddress.postalCode}</p>
                    </address>
                  </div>
                  <div className="flex flex-wrap gap-x-4 gap-y-2">
                    <button type="button" className="text-[#6FAF3D] underline" onClick={() => setEditing(selectedAddress)}>Edit</button>
                    <button type="button" className="text-red-600 underline" onClick={async () => {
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
                <div className="space-y-3">
                  <input aria-label="Shipping address line 1" placeholder="Address line 1" value={form.shipping.line1}
                    className={'w-full border rounded-xl px-3 py-2 ' + (has('shipping.line1') ? 'border-red-500' : 'border-[#E7E1D6]')}
                    onChange={e => { setForm({ ...form, shipping: { ...form.shipping, line1: e.target.value } }); mark('shipping.line1') }} />
                  <input aria-label="Shipping address line 2" placeholder="Address line 2 (optional)" value={form.shipping.line2}
                    className="w-full border border-[#E7E1D6] rounded-xl px-3 py-2"
                    onChange={e => setForm({ ...form, shipping: { ...form.shipping, line2: e.target.value } })} />
                  <div className="grid sm:grid-cols-3 gap-3">
                    <label className="text-xs">City
                      <select className="mt-1 w-full border border-[#E7E1D6] rounded-xl px-3 py-2" value={form.shipping.city}
                        onChange={e => setForm({ ...form, shipping: { ...form.shipping, city: e.target.value } })}>
                        <option value="Gurugram">Gurugram</option>
                      </select>
                    </label>
                    <label className="text-xs">State
                      <input className={'mt-1 w-full border rounded-xl px-3 py-2 ' + (has('shipping.state') ? 'border-red-500' : 'border-[#E7E1D6]')}
                        value={form.shipping.state}
                        onChange={e => { setForm({ ...form, shipping: { ...form.shipping, state: e.target.value } }); mark('shipping.state') }} />
                    </label>
                    <label className="text-xs">PIN code
                      <input className="mt-1 w-full border border-[#E7E1D6] rounded-xl px-3 py-2" inputMode="numeric" placeholder="6-digit PIN"
                        value={form.shipping.pincode} onChange={e => {
                          setForm({ ...form, shipping: { ...form.shipping, pincode: e.target.value } })
                          recheckPin()
                        }} />
                    </label>
                  </div>
                  <label className="inline-flex items-center gap-2 text-sm">
                    <input type="checkbox" checked={saveProfile} onChange={e => setSaveProfile(e.target.checked)} />
                    Save this address to my profile
                  </label>
                </div>
              )}

              {!attempt && !editing && (selectedAddress || manualAddress) && (
                <div className="text-sm" aria-live="polite">
                  {!validShippingPin && <p className="text-slate-600">{selectedAddress ? 'Edit this address to add a valid six-digit PIN code.' : 'Enter a six-digit PIN code to check delivery availability.'}</p>}
                  {validShippingPin && !pinStatus && <p className="text-slate-600">Checking delivery availability…</p>}
                  {canDeliver && <p className="text-green-700">Delivery is available for this PIN code.</p>}
                  {pinStatus === 'unavailable' && <p className="text-red-700">Delivery is unavailable for this PIN code. Choose a different delivery address.</p>}
                  {pinStatus === 'error' && (
                    <p className="text-red-700">Could not check delivery availability. <button type="button" className="underline" onClick={recheckPin}>Try again</button></p>
                  )}
                </div>
              )}

              {user && addressesReady && !editing && addressMode !== 'add' && (
                <div className="flex flex-wrap gap-x-4 gap-y-2 text-sm">
                  {addressMode === 'saved' && savedAddresses.length > 0 && (
                    <button type="button" className="text-[#6FAF3D] underline" onClick={() => setAddressMode('add')}>+ Add new address</button>
                  )}
                  <button type="button" className="text-[#6FAF3D] underline" onClick={() => {
                    setAddressMode(manualAddress ? 'saved' : 'manual')
                    recheckPin()
                  }}>{manualAddress ? (savedAddresses.length ? 'Use a saved address' : 'Add a saved address') : 'Enter a different address'}</button>
                </div>
              )}
            </section>

            <div className="space-y-3">
              <label className="inline-flex items-center gap-2 text-sm">
                <input type="checkbox" checked={form.billingSameAsShipping} onChange={e=>setForm({...form, billingSameAsShipping: e.target.checked})} />
                Billing same as shipping
              </label>
              {!form.billingSameAsShipping && (
                <div className="space-y-3">
                  <div className="font-semibold">Billing Address (Gurugram only)</div>
                  <input className={`w-full border border-[#E7E1D6] rounded-xl px-3 py-2 ${has('billing.line1') ? 'border-red-500 focus:ring-2 focus:ring-red-500' : 'border-[#E7E1D6]'}`} placeholder="Address line 1" value={form.billing.line1} onChange={e=>{ setForm({...form, billing: { ...form.billing, line1: e.target.value }}); mark('billing.line1', e.target.value.trim() ? undefined : 'Required') }} />
                  <div className="grid grid-cols-3 gap-3">
                    <div>
                      <label className="block text-xs mb-1">City</label>
                      <select className={`w-full border border-[#E7E1D6] rounded-xl px-3 py-2 ${has('billing.city') ? 'border-red-500 focus:ring-2 focus:ring-red-500' : 'border-[#E7E1D6]'}`} value={form.billing.city} onChange={e=>{ setForm({...form, billing: { ...form.billing, city: e.target.value }}); mark('billing.city', /^gurugram$/i.test(e.target.value) ? undefined : 'Only Gurugram') }}>
                        <option value="Gurugram">Gurugram</option>
                      </select>
                    </div>
                    <div>
                      <label className="block text-xs mb-1">State</label>
                      <input className={`w-full border border-[#E7E1D6] rounded-xl px-3 py-2 ${has('billing.state') ? 'border-red-500 focus:ring-2 focus:ring-red-500' : 'border-[#E7E1D6]'}`} value={form.billing.state} onChange={e=>{ setForm({...form, billing: { ...form.billing, state: e.target.value }}); mark('billing.state', e.target.value.trim().toLowerCase()==='haryana' ? undefined : 'Must be Haryana') }} />
                    </div>
                    <div>
                      <label className="block text-xs mb-1">Pincode</label>
                      <input className={`w-full border border-[#E7E1D6] rounded-xl px-3 py-2 ${has('billing.pincode') ? 'border-red-500 focus:ring-2 focus:ring-red-500' : 'border-[#E7E1D6]'}`} placeholder="6-digit pincode" value={form.billing.pincode} onChange={e=>{ const v = e.target.value; setForm({...form, billing: { ...form.billing, pincode: v }}); mark('billing.pincode', /^\d{6}$/.test(v.replace(/[\s-]/g, '').trim()) ? undefined : 'Enter 6-digit pincode') }} />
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
        </div>

        <aside>
          <div className="border border-[#E7E1D6] rounded-xl p-4 space-y-3">
            <div className="font-semibold">Summary</div>
            <div className="divide-y">
              {localLines.map(l => (
                <div key={l.productId} className="py-2 text-sm">
                  <div className="flex items-center justify-between">
                    <span>{l.name} × {l.qty}</span>
                    <span>₹{l.lineTotal}</span>
                  </div>
                  {l.description ? <div className="text-xs text-slate-500">{l.description}</div> : null}
                </div>
              ))}
            </div>
            <div className="text-sm text-slate-700">Items: {items.reduce((s, i) => s + i.qty, 0)}</div>
            <div className="text-sm text-slate-700">Subtotal: ₹{totals.subtotal}</div>
            <div className="text-sm text-slate-700">Taxes: ₹{totals.taxes}</div>
            <div className="font-semibold">Total: ₹{totals.total}</div>
          </div>
        </aside>
        <div className="md:col-span-2 mt-6">
          <button type="submit" form="checkoutForm" disabled={loading || confirmed || !attemptKey || attemptOwner !== attemptKey || (!attempt && (!items.length || !canDeliver))} className="bg-[#6FAF3D] hover:bg-[#5F9B34] text-white px-4 py-2 rounded-full w-full md:w-auto disabled:opacity-60">
            {loading || confirmed ? 'Processing…' : attempt?.pending ? 'Check payment status' : attempt ? 'Resume payment' : 'Pay securely'}
          </button>
          {attempt && !attempt.opened && !attempt.pending && attemptKey && (
            <button type="button" disabled={loading || confirmed} className="ml-3 text-sm underline" onClick={() => {
              sessionStorage.removeItem(attemptKey)
              setAttempt(null)
              setMsg(null)
            }}>Edit checkout details</button>
          )}
        </div>
      </main>
    </div>
  )
}
