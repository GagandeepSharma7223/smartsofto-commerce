"use client"
import { useEffect, useRef, useState } from 'react'
import { priceCart, fetchProducts, apiListMyAddresses, type ApiProduct, type CartPrice, type ClientAddress } from '@/lib/api'
import { readCart, setQty as setQtyUtil, removeFromCart as removeFromCartUtil, type CartItem } from '@/lib/cart'
import { useClientUser, getToken } from '@/lib/auth'

type PricingResult = {
  cart: CartItem[]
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
  const [items, setItems] = useState<CartItem[] | null>(null)
  const [products, setProducts] = useState<ApiProduct[]>([])
  const [pricingResult, setPricingResult] = useState<PricingResult | null>(null)
  const [retry, setRetry] = useState(0)
  const lastPrices = useRef(new Map<string, number>())
  const [addresses, setAddresses] = useState<ClientAddress[]>([])
  const [addrLoading, setAddrLoading] = useState(false)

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
          setPricingResult({ cart: items, unavailableIds, error: 'Remove the unavailable products to continue.' })
          return
        }

        const quote = await priceCart(items.map(item => ({ productId: item.id, qty: item.qty })), controller.signal)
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
        setPricingResult({ cart: items, quote, priceChanges })
      } catch (error) {
        if (!active) return
        const message = error instanceof Error ? error.message : ''
        const stock = /^Insufficient stock for product (\d+)\. Available: (.+)$/.exec(message)
        const missing = /^Product not found: (\d+)$/.exec(message)
        const outOfStock = stock && Number(stock[2]) === 0
        setPricingResult({
          cart: items,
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
  }, [items, retry])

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

  const current = pricingResult?.cart === items ? pricingResult : null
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

  return (
    <div className="landing">
      <main className="max-w-7xl mx-auto px-4 py-8 space-y-6">
        <h1 className="text-2xl font-semibold">Your Cart</h1>
        {items === null ? (
          <p role="status">Loading your cart…</p>
        ) : merged.length === 0 ? (
          <div>Your cart is empty.</div>
        ) : (
          <div className="grid md:grid-cols-3 gap-6">
          <div className="md:col-span-2 space-y-4">
            <div className="border rounded-xl p-4 bg-white">
              <div className="font-medium mb-1">Shipping to</div>
              {addrLoading ? (
                <div className="text-slate-600 text-sm">Loading address...</div>
              ) : addresses.length ? (
                <div className="text-sm text-slate-700">
                  <div>{addresses[0].label || addresses[0].name || 'Saved Address'}</div>
                  <div>{addresses[0].addressLine1}</div>
                  {addresses[0].addressLine2 && <div>{addresses[0].addressLine2}</div>}
                  <div>{addresses[0].city}, {addresses[0].state} {addresses[0].postalCode}</div>
                  <div>India</div>
                  {canCheckout && <a href="/checkout" className="text-[#6FAF3D] underline text-xs">Change at checkout</a>}
                </div>
              ) : (
                <div className="text-sm text-slate-600">
                  No saved address.{canCheckout && <> <a href="/checkout" className="text-[#6FAF3D] underline">Add one at checkout</a>.</>}
                </div>
              )}
            </div>
            {merged.map(i => (
                <div
                  key={i.id}
                  className={`border rounded-xl p-4 flex items-center justify-between ${
                    flash && flash.id === i.id && flash.mode === 'remove' ? 'row-remove' : ''
                  }`}
                >
                  <div>
                    <div className="font-medium">{i.line?.productName ?? i.product?.name ?? `Product #${i.id}`}</div>
                    {i.product?.description && (
                      <div className="text-sm text-slate-600 line-clamp-2 max-w-[520px]">
                        {i.product.description}
                      </div>
                    )}
                    {current?.unavailableIds?.has(i.id) ? (
                      <p className="text-sm text-red-700 mt-1">Unavailable</p>
                    ) : i.line && (
                      <div className="text-sm text-slate-700 mt-1">
                        {formatPrice(i.line.unitPrice)}
                        {current?.priceChanges?.has(i.id) && (
                          <span className="ml-2 text-amber-800">Price changed from {formatPrice(current.priceChanges.get(i.id)!)}</span>
                        )}
                      </div>
                    )}
                  </div>
                  <div className="flex items-center gap-2">
                    <div className="inline-flex items-center border rounded-xl overflow-hidden">
                      <button aria-label="Decrease" className="px-3 py-1 select-none" onClick={() => dec(i.id)}>
                        -
                      </button>
                      <div className="px-3 py-1 min-w-10 text-center">{i.qty}</div>
                      <button aria-label="Increase" className="px-3 py-1 select-none" onClick={() => inc(i.id)}>
                        +
                      </button>
                    </div>
                    <button
                      aria-label="Delete item"
                      title="Delete item"
                      className="inline-flex h-9 w-9 items-center justify-center rounded-full bg-[var(--color-primary)] text-white shadow transition hover:bg-[var(--color-primary-strong)]"
                      onClick={() => removeItem(i.id)}
                    >
                      <svg aria-hidden="true" viewBox="0 0 24 24" className="h-4 w-4" fill="none" stroke="currentColor" strokeWidth="2">
                        <path d="M4 7h16M10 11v6M14 11v6M9 7l1-2h4l1 2M7 7l1 12h8l1-12" />
                      </svg>
                    </button>
                  </div>
                </div>
              ))}
            </div>
            <div className="border rounded-xl p-4 space-y-3 h-fit">
              {!current && <p role="status" className="text-sm text-slate-600">Checking prices and stock…</p>}
              {current?.error && (
                <div className="text-sm space-y-2">
                  <p role="alert" className="text-red-700">{current.error}</p>
                  <button type="button" className="underline" onClick={() => {
                    setPricingResult(null)
                    setRetry(attempt => attempt + 1)
                  }}>Try again</button>
                </div>
              )}
              {pricing && (
                <div className="text-sm text-slate-700 space-y-1">
                  <div className="flex items-center justify-between">
                    <span>Subtotal</span>
                    <span>{formatPrice(pricing.subtotal)}</span>
                  </div>
                  {typeof pricing.taxes === 'number' && (
                    <div className="flex items-center justify-between">
                      <span>Taxes</span>
                      <span>{formatPrice(pricing.taxes)}</span>
                    </div>
                  )}
                  <div className="flex items-center justify-between font-medium">
                    <span>Total</span>
                    <span>{formatPrice(pricing.total)}</span>
                  </div>
                </div>
              )}
              {canCheckout ? (
                <a href="/checkout" className="bg-[#6FAF3D] hover:bg-[#5F9B34] text-white w-full py-2 rounded-full text-center block">
                  Checkout
                </a>
              ) : (
                <button type="button" disabled className="bg-[#6FAF3D] text-white w-full py-2 rounded-full opacity-60">
                  Checkout
                </button>
              )}
            </div>
          </div>
        )}
      </main>
    </div>
  )
}
