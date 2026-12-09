"use client"

import { useEffect, useRef, useState, type FormEvent } from 'react'
import AddToCartButton from '@/components/AddToCartButton'
import { checkDeliveryPin } from '@/lib/api'
import { readCart } from '@/lib/cart'
import { rememberDeliveryPin, readDeliveryPin } from '@/lib/delivery'
import { FieldError, useFieldValidation } from '@/components/FieldValidation'

type PinStatus = 'idle' | 'pending' | 'available' | 'unavailable' | 'error'
const pinError = (value: string) => /^\d{6}$/.test(value.trim()) ? undefined : 'Enter a six-digit PIN code.'

export default function ProductPurchaseControls({ id, stock }: { id: string; stock: number }) {
  const [quantity, setQuantity] = useState(1)
  const [inCart, setInCart] = useState(0)
  const remaining = Math.max(0, Math.floor(stock - inCart))
  const selected = Math.min(quantity, Math.max(1, remaining))

  useEffect(() => {
    const sync = () => setInCart(readCart().find(item => item.id === id)?.qty ?? 0)
    sync()
    window.addEventListener('cart:updated', sync)
    window.addEventListener('storage', sync)
    return () => {
      window.removeEventListener('cart:updated', sync)
      window.removeEventListener('storage', sync)
    }
  }, [id])

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-end gap-3">
        {stock > 0 && (
          <div>
            <p id="product-quantity-label" className="mb-1.5 text-sm font-semibold">Quantity</p>
            <div role="group" aria-labelledby="product-quantity-label" className="flex h-12 items-center rounded-full border border-[var(--color-border)] bg-white">
              <button type="button" aria-label="Decrease quantity" disabled={selected <= 1 || !remaining}
                onClick={() => setQuantity(selected - 1)} className="h-11 w-11 rounded-full text-lg disabled:opacity-40">−</button>
              <output className="min-w-7 text-center font-semibold">{selected}</output>
              <button type="button" aria-label="Increase quantity" disabled={selected >= remaining}
                onClick={() => setQuantity(selected + 1)} className="h-11 w-11 rounded-full text-lg disabled:opacity-40">+</button>
            </div>
          </div>
        )}
        <AddToCartButton id={id} quantity={selected} stock={stock} disabled={!remaining}
          label={stock > 0 ? 'Add to cart' : 'Sold out'}
          className="min-w-36 flex-1 bg-[var(--color-primary)] text-white hover:bg-[var(--color-primary-strong)]" />
      </div>
      {stock > 0 && !remaining && <p role="status" className="text-sm text-[var(--color-text-muted)]">Your cart already contains the available stock for this pack.</p>}
      <DeliveryPinCheck />
    </div>
  )
}

function DeliveryPinCheck() {
  const validation = useFieldValidation()
  const [pin, setPin] = useState('')
  const [status, setStatus] = useState<PinStatus>('idle')
  const request = useRef<AbortController | null>(null)

  useEffect(() => {
    setPin(readDeliveryPin())
    return () => {
      const active = request.current
      request.current = null
      active?.abort()
    }
  }, [])

  async function check(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (request.current) return
    if (!validation.validate({ 'product-delivery-pin': pinError(pin) })) return
    const controller = new AbortController()
    request.current = controller
    setStatus('pending')
    const timeout = setTimeout(() => controller.abort(), 7000)
    try {
      const available = await checkDeliveryPin(pin.trim(), undefined, controller.signal)
      if (request.current === controller) {
        rememberDeliveryPin(pin)
        setStatus(available ? 'available' : 'unavailable')
      }
    } catch {
      if (request.current === controller) setStatus('error')
    } finally {
      clearTimeout(timeout)
      if (request.current === controller) request.current = null
    }
  }

  return (
    <form onSubmit={check} className="space-y-2 rounded-[var(--radius-md)] border border-[var(--color-border)] bg-[var(--color-secondary)] p-4" noValidate>
      <label htmlFor="product-delivery-pin" className="block text-sm font-semibold">Check delivery by PIN code</label>
      <div className="flex flex-wrap gap-2">
        <input {...validation.field('product-delivery-pin', pinError, 'product-delivery-result')} type="text" inputMode="numeric" autoComplete="postal-code" maxLength={6}
          value={pin} onChange={event => {
            request.current?.abort()
            request.current = null
            setPin(event.target.value)
            setStatus('idle')
          }}
          placeholder="6-digit PIN" className="min-h-11 min-w-28 flex-1 rounded-lg border border-[var(--color-border)] bg-white px-3 text-sm" />
        <button type="submit" disabled={status === 'pending'} className="storefront-button-secondary disabled:opacity-60">Check</button>
      </div>
      <FieldError id="product-delivery-pin" message={validation.errors['product-delivery-pin']} />
      <div id="product-delivery-result" role="status" className="text-sm text-[var(--color-text-muted)]">
        {status === 'pending' && 'Checking delivery availability…'}
        {status === 'available' && <span className="text-[var(--color-success)]">Delivery is available for this PIN code.</span>}
        {status === 'unavailable' && 'Delivery is not available for this PIN code.'}
        {status === 'error' && 'Could not check delivery. Please try again.'}
      </div>
    </form>
  )
}
