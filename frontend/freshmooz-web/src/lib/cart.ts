"use client"

import type { CartPrice } from './api'

export type CartItem = { id: string; qty: number }

export function matchesCartQuote(items: CartItem[], quote: CartPrice) {
  if (!items.length || !Array.isArray(quote.items) || items.length !== quote.items.length
    || !Number.isFinite(quote.total) || !Number.isFinite(quote.subtotal)) return false
  const lines = new Map(quote.items.map(line => [String(line.productId), line]))
  return items.every(item => {
    const line = lines.get(item.id)
    return line?.quantity === item.qty && Number.isFinite(line.unitPrice) && Number.isFinite(line.lineTotal)
  })
}

const KEY = 'cart'

export function sameCart(left: CartItem[], right: CartItem[]) {
  return left.length === right.length && left.every((item, index) => item.id === right[index].id && item.qty === right[index].qty)
}

export function remainingAfterPurchase(current: CartItem[], purchased: CartItem[]) {
  const quantities = new Map(purchased.map(item => [item.id, item.qty]))
  return current.map(item => ({ ...item, qty: item.qty - (quantities.get(item.id) ?? 0) }))
    .filter(item => item.qty > 0)
}

export function subscribeToCart(sync: () => void) {
  sync()
  const onStorage = (event: StorageEvent) => { if (event.key === KEY || event.key === null) sync() }
  window.addEventListener('cart:updated', sync)
  window.addEventListener('storage', onStorage)
  return () => {
    window.removeEventListener('cart:updated', sync)
    window.removeEventListener('storage', onStorage)
  }
}

export function readCart(): CartItem[] {
  try {
    const items: unknown = JSON.parse(localStorage.getItem(KEY) || '[]')
    return Array.isArray(items) ? items.filter(item => item && typeof item.id === 'string'
      && Number.isFinite(item.qty) && item.qty > 0) : []
  } catch { return [] }
}

export function writeCart(items: CartItem[]) {
  localStorage.setItem(KEY, JSON.stringify(items))
  window.dispatchEvent(new CustomEvent('cart:updated'))
}

export function addToCart(id: string | number, qty = 1) {
  const key = String(id)
  const items = readCart()
  const existing = items.find(i => i.id === key)
  if (existing) existing.qty += qty
  else items.push({ id: key, qty })
  writeCart(items)
}

export function setQty(id: string | number, qty: number) {
  const key = String(id)
  const items = readCart().map(i => i.id === key ? { ...i, qty } : i)
  writeCart(items)
}

export function removeFromCart(id: string | number) {
  const key = String(id)
  const items = readCart().filter(i => i.id !== key)
  writeCart(items)
}

export function clearCart() {
  try {
    localStorage.removeItem(KEY)
  } finally {
    window.dispatchEvent(new CustomEvent('cart:updated'))
  }
}
