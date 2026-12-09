"use client"
import { useEffect, useRef, useState } from 'react'
import Link from 'next/link'
import { ShoppingBag } from 'lucide-react'
import { FieldError, useFieldValidation } from '@/components/FieldValidation'
import ImageWithFallback from '@/components/ImageWithFallback'
import { DeliveryChargeRow, DeliveryProgress } from '@/components/DeliveryQuoteDetails'
import StorefrontCoupon, { CouponSavingsRow, useStorefrontCoupon } from '@/components/StorefrontCoupon'
import { priceCart, fetchProducts, apiListMyAddresses, type ApiProduct, type CartPrice, type ClientAddress } from '@/lib/api'
import { readCart, setQty as setQtyUtil, removeFromCart as removeFromCartUtil, type CartItem } from '@/lib/cart'
import { useClientUser, getToken } from '@/lib/auth'
import { normalizeDeliveryPin, readDeliveryPin, rememberDeliveryPin } from '@/lib/delivery'

type PricingResult = {
  cart: CartItem[]
  deliveryKey: string
  unavailableIds?: Set<string>
  error?: string
  quote?: CartPrice
  priceChanges?: Map<string, number>
}

const formatPrice = (value: number) => new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR' }).format(value)

function sameCart(left: CartItem[], right: CartItem[]) {
  return left.length === right.length && left.every((item, index) => item.id === right[index].id && item.qty === right[index].qty)
}

export default function CartPage() {
  const user = useClientUser()
  const validation = useFieldValidation()
  const [items, setItems] = useState<CartItem[] | null>(null)
  const [products, setProducts] = useState<ApiProduct[]>([])
  const [pricingResult, setPricingResult] = useState<PricingResult | null>(null)
  const [retry, setRetry] = useState(0)
  const lastPrices = useRef(new Map<string, number>())
  const [addresses, setAddresses] = useState<ClientAddress[]>([])
  const [addrLoading, setAddrLoading] = useState(false)
  const [enteredPin, setEnteredPin] = useState('')
  const coupon = useStorefrontCoupon()
  const couponCode = coupon.code
  const pin = normalizeDeliveryPin(enteredPin)
  const address = user && !enteredPin.trim() ? addresses.find(address => address.isDefault) ?? addresses[0] : undefined
  const addressId = address && normalizeDeliveryPin(address.postalCode) ? Number(address.id) : undefined
  const deliveryKey = JSON.stringify([addressId ? `address:${addressId}` : pin, couponCode, user?.id])

  useEffect(() => { setEnteredPin(readDeliveryPin()) }, [])

  useEffect(() => {
    const sync = () => {
      const stored = readCart()
      const next = Array.isArray(stored) ? stored : []
      setItems(previous => previous && sameCart(previous, next) ? previous : next)
    }
    const onStorage = (event: StorageEvent) => {
      if (event.key === 'cart' || event.key === null) sync()
    }
    sync()
    window.addEventListener('cart:updated', sync)
    window.addEventListener('storage', onStorage)
    return () => {
      window.removeEventListener('cart:updated', sync)
      window.removeEventListener('storage', onStorage)
    }
  }, [])

  useEffect(() => {
    if (!items?.length) return
    const controller = new AbortController()
    let active = true
    let timeout: number | undefined
    let catalogue: ApiProduct[] = []
    const debounce = window.setTimeout(async () => {
      timeout = window.setTimeout(() => controller.abort(), 8000)
      try {
        catalogue = await fetchProducts({ fresh: true, signal: controller.signal })
        if (!active) return
        const available = new Map(catalogue.filter(product => product.isActive !== false).map(product => [product.id, product]))
        setProducts(catalogue)
        const unavailableIds = new Set(items.filter(item => !available.has(item.id)).map(item => item.id))
        if (unavailableIds.size) {
          setPricingResult({ cart: items, deliveryKey, unavailableIds, error: 'Remove the unavailable products to continue.' })
          return
        }

        const token = getToken() ?? undefined
        const delivery = addressId && token ? { shippingAddressId: addressId, token } : pin ? { pin, token } : undefined
        const quote = await priceCart(items.map(item => ({ productId: item.id, qty: item.qty })), controller.signal, delivery,
          couponCode, couponCode ? token : undefined)
        if (!active) return
        const lines = new Map(quote.items.map(line => [String(line.productId), line]))
        if (!Number.isFinite(quote.total) || !Number.isFinite(quote.subtotal) || quote.items.length !== items.length
          || items.some(item => {
            const line = lines.get(item.id)
            return !line || line.quantity !== item.qty || !Number.isFinite(line.unitPrice)
          })) {
          throw new Error('The latest prices could not be confirmed.')
        }
        const priceChanges = new Map<string, number>()
        for (const [id, line] of lines) {
          const previousPrice = lastPrices.current.get(id) ?? available.get(id)?.price
          if (previousPrice !== undefined && previousPrice !== line.unitPrice) priceChanges.set(id, previousPrice)
          lastPrices.current.set(id, line.unitPrice)
        }
        setPricingResult({ cart: items, deliveryKey, quote, priceChanges })
      } catch (error) {
        if (!active) return
        const message = error instanceof Error ? error.message : ''
        const stock = /^Insufficient stock for product (\d+)\. Available: (.+)$/.exec(message)
        const missing = /^Product not found: (\d+)$/.exec(message)
        const outOfStock = stock && Number(stock[2]) === 0
        setPricingResult({
          cart: items,
          deliveryKey,
          unavailableIds: missing ? new Set([missing[1]]) : outOfStock && stock ? new Set([stock[1]]) : undefined,
          error: stock
            ? `Only ${stock[2]} available for ${catalogue.find(product => product.id === stock[1])?.name ?? `product #${stock[1]}`}. ${outOfStock ? 'Remove the item to continue.' : 'Reduce the quantity to continue.'}`
            : missing
              ? 'Remove the unavailable product to continue.'
              : /Quantity must|whole-number quantities/.test(message)
                ? message
                : 'Could not verify cart prices. Please try again.',
        })
      } finally {
        window.clearTimeout(timeout)
      }
    }, 200)
    return () => {
      active = false
      controller.abort()
      window.clearTimeout(debounce)
      window.clearTimeout(timeout)
    }
  }, [items, retry, pin, addressId, deliveryKey, couponCode])

  // Load saved addresses preview
  useEffect(() => {
    if (user === null) return
    if (!user) return
    const token = getToken()
    if (!token) return
    setAddrLoading(true)
    apiListMyAddresses(token)
      .then(list => setAddresses(Array.isArray(list) ? list : []))
      .catch(() => setAddresses([]))
      .finally(() => setAddrLoading(false))
  }, [user])

  const current = pricingResult?.cart === items && pricingResult.deliveryKey === deliveryKey ? pricingResult : null
  const pricing = current?.quote
  const merged = (items ?? []).map(item => ({
    ...item,
    product: products.find(product => product.id === item.id),
    line: pricing?.items.find(line => String(line.productId) === item.id),
  }))

  const [flash, setFlash] = useState<{ id: string; mode: 'add' | 'remove' } | null>(null)

  const update = (id: string, qty: number) => {
    setQtyUtil(String(id), Math.max(1, qty))
  }

  const inc = (id: string) => {
    setFlash({ id, mode: 'add' })
    setTimeout(() => setFlash(null), 500)
    update(id, (readCart().find(i => i.id === id)?.qty || 1) + 1)
  }
  const dec = (id: string) => {
    const quantity = readCart().find(i => i.id === id)?.qty || 1
    if (quantity <= 1) return
    setFlash({ id, mode: 'remove' })
    setTimeout(() => setFlash(null), 500)
    update(id, quantity - 1)
  }

  const removeItem = (id: string) => {
    setFlash({ id, mode: 'remove' })
    setTimeout(() => {
      removeFromCartUtil(String(id))
      setFlash(null)
    }, 200)
  }

  const canCheckout = !!pricing && flash?.mode !== 'remove'
  const itemCount = merged.reduce((count, item) => count + item.qty, 0)
  const quantityButton = 'h-10 w-10 text-lg hover:bg-[var(--color-primary-soft)] focus-visible:outline focus-visible:-outline-offset-2 disabled:opacity-40'

  return (
    <main id="main-content" className="storefront-shell space-y-6 py-6 sm:py-10">
      <nav aria-label="Breadcrumb" className="flex items-center gap-2 text-sm text-[var(--color-text-muted)]">
        <Link href="/" className="hover:underline">Home</Link>
        <span aria-hidden="true">/</span>
        <span aria-current="page">Cart</span>
      </nav>
      <div className="flex flex-wrap items-end justify-between gap-3">
        <div className="space-y-2">
          <h1 className="storefront-heading">Shopping cart</h1>
          {items !== null && <p aria-live="polite" className="text-sm text-[var(--color-text-muted)]">{itemCount} {itemCount === 1 ? 'item' : 'items'}</p>}
        </div>
        {merged.length > 0 && <Link href="/products" className="text-sm font-semibold text-[var(--color-primary)] underline underline-offset-4">Continue shopping</Link>}
      </div>

      {items === null ? (
        <p role="status" className="storefront-surface p-6 text-[var(--color-text-muted)]">Loading your cart…</p>
      ) : merged.length === 0 ? (
        <section aria-labelledby="empty-cart-heading" className="storefront-surface mx-auto max-w-xl space-y-5 px-5 py-8 text-center sm:px-10 sm:py-12">
          <div className="mx-auto grid size-14 place-items-center rounded-full bg-[var(--color-primary-soft)] text-[var(--color-primary)]">
            <ShoppingBag aria-hidden="true" className="size-6" strokeWidth={1.5} />
          </div>
          <div className="space-y-2">
            <h2 id="empty-cart-heading" className="text-xl font-bold sm:text-2xl">Your cart is empty</h2>
            <p className="mx-auto max-w-sm text-sm text-[var(--color-text-muted)] sm:text-base">
              Good food starts here. Explore our everyday essentials and add your favourites to your cart.
            </p>
          </div>
          <div className="flex flex-col items-center gap-3">
            <Link href="/products" className="storefront-button-primary w-full sm:w-auto">Explore products</Link>
            <Link href="/#categories" className="text-sm font-semibold text-[var(--color-primary)] underline underline-offset-4">Browse categories</Link>
          </div>
        </section>
      ) : (
        <div className="grid items-start gap-5 lg:grid-cols-[minmax(0,1.75fr)_minmax(18rem,1fr)] lg:gap-8">
          <div className="min-w-0 space-y-4">
            <ul aria-label="Cart items" className="space-y-3">
              {merged.map(({ id, qty, product, line }) => {
                const name = product?.name ?? line?.productName ?? `Product #${id}`
                const href = `/product/${id}`
                const image = (
                  <ImageWithFallback src={product?.primaryImageUrl || product?.image || '/media/placeholder.svg'}
                    fallbackSrc={product?.legacyImage} alt="" fill sizes="(min-width: 640px) 112px, 80px" className="object-contain p-2" />
                )
                const imageClass = 'relative block aspect-square w-full overflow-hidden rounded-[var(--radius-sm)] border border-[var(--color-border)] bg-white'
                return (
                  <li key={id} className={`storefront-surface grid grid-cols-[5rem_minmax(0,1fr)] gap-3 p-3 sm:grid-cols-[7rem_minmax(0,1fr)] sm:gap-x-4 sm:gap-y-2 sm:p-4 ${
                    flash?.id === id && flash.mode === 'remove' ? 'row-remove' : ''
                  }`}>
                    {product ? (
                      <Link href={href} aria-label={`View ${name}`} className={`sm:row-span-2 ${imageClass}`}>{image}</Link>
                    ) : <div className={`sm:row-span-2 ${imageClass}`}>{image}</div>}
                    <div className="min-w-0 space-y-1">
                      <h2 className="break-words text-base font-bold">{product ? <Link href={href} className="hover:underline">{name}</Link> : name}</h2>
                      {product?.packLabel?.trim() && <p className="text-sm text-[var(--color-text-muted)]">{product.packLabel}</p>}
                      {current?.unavailableIds?.has(id) ? (
                        <p className="text-sm font-semibold text-[var(--color-error)]">Unavailable</p>
                      ) : line && (
                        <p className="text-sm text-[var(--color-text-muted)]">
                          {formatPrice(line.unitPrice)} each
                          {current?.priceChanges?.has(id) && (
                            <span className="block text-[var(--color-warning)]">Price changed from {formatPrice(current.priceChanges.get(id)!)}</span>
                          )}
                        </p>
                      )}
                    </div>
                    <div className="col-span-2 flex flex-wrap items-center justify-between gap-3 border-t border-[var(--color-border)] pt-3 sm:col-span-1 sm:col-start-2">
                      <div className="flex flex-wrap items-center gap-3">
                        <div role="group" aria-label={`Quantity for ${name}`} className="inline-flex items-center overflow-hidden rounded-full border border-[var(--color-border-strong)] text-[var(--color-primary-strong)]">
                          <button type="button" aria-label={`Decrease quantity for ${name}`} className={quantityButton} disabled={qty <= 1} onClick={() => dec(id)}>−</button>
                          <output className="min-w-7 text-center text-sm font-semibold tabular-nums">{qty}</output>
                          <button type="button" aria-label={`Increase quantity for ${name}`} className={quantityButton} onClick={() => inc(id)}>+</button>
                        </div>
                        <button type="button" onClick={() => removeItem(id)} aria-label={`Remove ${name}`} className="min-h-10 rounded-full px-2 text-sm font-semibold text-[var(--color-primary)] underline underline-offset-4 hover:bg-[var(--color-primary-soft)]">Remove</button>
                      </div>
                      {line && Number.isFinite(line.lineTotal) && (
                        <p className="text-right font-bold tabular-nums text-[var(--color-primary-strong)]">
                          <span className="block text-xs font-medium text-[var(--color-text-muted)]">Line total</span>
                          {formatPrice(line.lineTotal)}
                        </p>
                      )}
                    </div>
                  </li>
                )
              })}
            </ul>

            <section aria-labelledby="cart-shipping" className="storefront-surface space-y-2 p-4 sm:p-5">
              <h2 id="cart-shipping" className="text-base font-bold">Shipping address</h2>
              {addrLoading ? (
                <p role="status" className="text-sm text-[var(--color-text-muted)]">Loading address…</p>
              ) : addresses.length ? (
                <div className="space-y-1 text-sm text-[var(--color-text-muted)]">
                  <p className="font-semibold text-[var(--color-text)]">{addresses[0].label || addresses[0].name || 'Saved address'}</p>
                  <p>{addresses[0].addressLine1}</p>
                  {addresses[0].addressLine2 && <p>{addresses[0].addressLine2}</p>}
                  <p>{addresses[0].city}, {addresses[0].state} {addresses[0].postalCode}</p>
                  <p>India</p>
                  {canCheckout && <a href="/checkout" className="inline-block font-semibold text-[var(--color-primary)] underline underline-offset-4">Change at checkout</a>}
                </div>
              ) : (
                <p className="text-sm text-[var(--color-text-muted)]">
                  No saved address.{canCheckout && <> <a href="/checkout" className="font-semibold text-[var(--color-primary)] underline underline-offset-4">Add one at checkout</a>.</>}
                </p>
              )}
            </section>
          </div>

          <section aria-labelledby="cart-summary" className="storefront-surface space-y-4 p-4 sm:p-6">
            <h2 id="cart-summary" className="text-xl font-bold">Order summary</h2>
            <div className="space-y-1">
              <label htmlFor="cart-delivery-pin" className="block text-sm font-semibold">Delivery PIN code</label>
              <input {...validation.field('cart-delivery-pin', value => value.trim() && !normalizeDeliveryPin(value) ? 'Enter a six-digit PIN code.' : undefined, 'cart-delivery-pin-help')}
                inputMode="numeric" autoComplete="postal-code" maxLength={6} className="storefront-input !py-2"
                placeholder={addressId ? address?.postalCode : 'Enter six digits'} value={enteredPin}
                onChange={event => {
                  const value = event.target.value.replace(/[^0-9]/g, '').slice(0, 6)
                  setEnteredPin(value)
                  rememberDeliveryPin(value)
                }} />
              <FieldError id="cart-delivery-pin" message={validation.errors['cart-delivery-pin']} />
              <p id="cart-delivery-pin-help" className="text-xs text-[var(--color-text-muted)]">
                {addressId ? 'Using your saved shipping address.' : 'Delivery is confirmed at checkout.'}
              </p>
            </div>
            {!current && <p role="status" className="text-sm text-[var(--color-text-muted)]">Checking prices and stock…</p>}
            {current?.error && (
              <div className="space-y-2 text-sm">
                <p role="alert" className="text-[var(--color-error)]">{current.error}</p>
                <button type="button" className="font-semibold underline" onClick={() => {
                  setPricingResult(null)
                  setRetry(attempt => attempt + 1)
                }}>Try again</button>
              </div>
            )}
            {pricing && (
              <dl className="space-y-3 text-sm tabular-nums">
                <div className="flex justify-between gap-3"><dt>Subtotal</dt><dd>{formatPrice(pricing.subtotal + (pricing.promotion?.discount ?? 0))}</dd></div>
                <CouponSavingsRow promotion={pricing.promotion} />
                <div className="flex justify-between gap-3"><dt>Taxes</dt><dd>{typeof pricing.taxes === 'number' ? formatPrice(pricing.taxes) : 'Not itemized'}</dd></div>
                <DeliveryChargeRow delivery={pricing.delivery} />
                <div className="flex justify-between gap-3 border-t border-[var(--color-border)] pt-3 text-lg font-bold text-[var(--color-primary-strong)]">
                  <dt>{pricing.delivery?.deliveryCharge == null ? 'Merchandise total' : 'Cart total'}</dt><dd>{formatPrice(pricing.total)}</dd>
                </div>
              </dl>
            )}
            <StorefrontCoupon {...coupon} promotion={pricing?.promotion} />
            <DeliveryProgress delivery={pricing?.delivery} />
            {canCheckout ? (
              <a href="/checkout" className="storefront-button-primary w-full text-center">Proceed to checkout</a>
            ) : (
              <button type="button" disabled className="storefront-button-primary w-full opacity-60">Proceed to checkout</button>
            )}
          </section>
        </div>
      )}
    </main>
  )
}
