"use client"
import { useEffect, useRef, useState } from 'react'
import { addToCart, readCart, removeFromCart, setQty, subscribeToCart } from '@/lib/cart'

export default function AddToCartButton({ id, label = 'Add to cart', className = '', disabled = false, quantity = 1, stock, inline = false }: {
  id: string; label?: string; className?: string; disabled?: boolean; quantity?: number; stock?: number; inline?: boolean
}) {
  const [count, setCount] = useState(0)
  const [error, setError] = useState(false)
  const live = () => readCart().find(item => item.id === id)?.qty ?? 0
  useEffect(() => {
    if (!inline) return
    const update = () => setCount(readCart().find(item => item.id === id)?.qty ?? 0)
    update()
    return subscribeToCart(update)
  }, [id, inline])

  function change(delta: number) {
    const current = live()
    const next = current + delta
    if (!current || (delta > 0 && (disabled || (stock !== undefined && next > stock)))) return
    try {
      next ? setQty(id, next) : removeFromCart(id)
      setError(false)
    } catch { setError(true) }
  }

  const [added, setAdded] = useState(false)
  const timer = useRef<ReturnType<typeof setTimeout> | null>(null)

  useEffect(() => () => {
    if (timer.current) clearTimeout(timer.current)
  }, [])

  const onAdd = () => {
    if (disabled || (inline && live())) return
    if (stock !== undefined && quantity + (readCart().find(item => item.id === id)?.qty ?? 0) > stock) return
    try { addToCart(id, quantity); setError(false) } catch { setError(true); return }
    setAdded(true)
    if (timer.current) clearTimeout(timer.current)
    timer.current = setTimeout(() => setAdded(false), 1500)
  }

  return <>
    {error && <span role="alert" className="text-sm">Cart not updated. Try again.</span>}
    {inline && <span role="status" className="sr-only">{count ? count + ' in cart' : ''}</span>}
    {inline && count ? <div className="pack-counter">
      <button type="button" aria-label={count===1?'Remove from cart':'Decrease quantity'} onClick={()=>change(-1)}>−</button>
      <span>{count}</span>
      <button type="button" aria-label="Increase quantity" disabled={disabled || (stock!==undefined && count>=stock)} onClick={()=>change(1)}>+</button>
    </div> : <button
      type="button"
      onClick={onAdd}
      disabled={disabled}
      className={`inline-flex min-h-12 items-center justify-center rounded-full px-4 py-3 text-sm font-semibold transition disabled:cursor-not-allowed disabled:opacity-55 ${added ? 'btn-add-flash' : ''} ${className}`}
      aria-label={added ? `${label}: added` : label}
    >
      <span aria-live="polite">{added ? 'Added' : label}</span>
    </button>}
  </>
}
