"use client"

import { useEffect, useState } from 'react'
import AddToCartButton from '@/components/AddToCartButton'
import Link from 'next/link'
import { DeliveryButton } from '@/components/DeliveryLocation'
import { readCart, removeFromCart, setQty, subscribeToCart } from '@/lib/cart'
export default function ProductPurchaseControls({ id, stock }: { id: string; stock: number }) {
  const [quantity, setQuantity] = useState(1)
  const [inCart, setInCart] = useState(0)
  const maximum = Math.max(0, Math.floor(stock))
  const selected = inCart || Math.min(quantity, Math.max(1, maximum))

  useEffect(() => subscribeToCart(() => setInCart(readCart().find(item => item.id === id)?.qty ?? 0)), [id])

  const changeQuantity = (delta: number) => {
    const current = readCart().find(item => item.id === id)?.qty
    if (current === undefined) {
      setQuantity(Math.max(1, Math.min(maximum, selected + delta)))
      return
    }
    const next = current + delta
    if (next <= 0) {
      removeFromCart(id)
      setQuantity(1)
    } else if (delta < 0 || next <= maximum) {
      setQty(id, next)
    }
  }

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-end gap-3">
        {(maximum > 0 || inCart > 0) && (
          <div>
            <p id="product-quantity-label" className="mb-1.5 text-sm font-semibold">{inCart ? 'Quantity in cart' : 'Quantity'}</p>
            <div role="group" aria-labelledby="product-quantity-label" className="flex h-12 items-center rounded-full border border-[var(--color-border)] bg-white">
              <button type="button" aria-label={inCart && selected <= 1 ? 'Remove from cart' : 'Decrease quantity'} disabled={!inCart && selected <= 1}
                onClick={() => changeQuantity(-1)} className="h-11 w-11 rounded-full text-lg disabled:opacity-40">−</button>
              <output className="min-w-7 text-center font-semibold">{selected}</output>
              <button type="button" aria-label="Increase quantity" disabled={selected + 1 > maximum}
                onClick={() => changeQuantity(1)} className="h-11 w-11 rounded-full text-lg disabled:opacity-40">+</button>
            </div>
          </div>
        )}
        {inCart ? <Link href="/cart" className="storefront-button-secondary min-w-36 flex-1 text-center">View cart</Link> :
          <AddToCartButton id={id} quantity={selected} stock={stock} disabled={!maximum}
            label={maximum > 0 ? 'Add to cart' : 'Sold out'}
            className="min-w-36 flex-1 bg-[var(--color-primary)] text-white hover:bg-[var(--color-primary-strong)]" />}
      </div>
      {inCart > 0 && inCart >= maximum && <p role="status" className="text-sm text-[var(--color-text-muted)]">
        {inCart > maximum ? 'Reduce the cart quantity to match available stock.' : 'Your cart already contains the available stock for this pack.'}
      </p>}
      <DeliveryButton />
    </div>
  )
}
