"use client"
import Link from 'next/link'
import { useEffect, useRef, useState } from 'react'
import { getUser, clearAuth } from '@/lib/auth'
import { clearCart } from '@/lib/cart'

export default function UserMenu() {
  const [user, setUser] = useState<ReturnType<typeof getUser> | null>(null)
  const [open, setOpen] = useState(false)
  const ref = useRef<HTMLDivElement>(null)

  useEffect(() => {
    setUser(getUser())
    const onChange = () => setUser(getUser())
    window.addEventListener('auth:changed', onChange)
    return () => window.removeEventListener('auth:changed', onChange)
  }, [])

  useEffect(() => {
    const onDoc = (e: MouseEvent) => {
      if (!ref.current) return
      if (!ref.current.contains(e.target as Node)) setOpen(false)
    }
    document.addEventListener('click', onDoc)
    return () => document.removeEventListener('click', onDoc)
  }, [])

  if (!user) {
    return (
      <div className="relative" ref={ref}>
        <button onClick={() => setOpen(v => !v)} className="inline-flex min-h-11 items-center rounded-full border border-[var(--color-border)] bg-white px-4 text-sm font-semibold text-[var(--color-primary-strong)] transition hover:border-[var(--color-primary)] hover:bg-[var(--color-primary-soft)]">Account</button>
        {open && (
          <div className="absolute right-0 z-50 mt-2 w-48 rounded-[var(--radius-md)] border border-[var(--color-border)] bg-white p-2 text-sm shadow-[var(--shadow-card)]">
            <Link href="/login" className="block rounded-[var(--radius-sm)] px-3 py-2 hover:bg-[var(--color-primary-soft)]">Login</Link>
            <Link href="/register" className="block rounded-[var(--radius-sm)] px-3 py-2 hover:bg-[var(--color-primary-soft)]">Register</Link>
          </div>
        )}
      </div>
    )
  }

  const accountLabel = user.displayName || user.email || 'My account'
  const initials = accountLabel.slice(0, 1).toUpperCase()
  return (
    <div className="relative" ref={ref}>
      <button
        onClick={() => setOpen(v => !v)}
        className="inline-flex h-11 min-w-11 items-center justify-center overflow-hidden rounded-full border border-[var(--color-border)] bg-white px-3 text-sm font-bold text-[var(--color-primary)] transition hover:border-[var(--color-primary)] hover:bg-[var(--color-primary-soft)]"
        title={accountLabel}
        aria-label={`Account: ${accountLabel}`}
      >
        <span aria-hidden className="leading-none select-none">{initials}</span>
        <span className="sr-only">{accountLabel}</span>
      </button>
      {open && (
        <div className="absolute right-0 z-50 mt-2 w-56 rounded-[var(--radius-md)] border border-[var(--color-border)] bg-white p-2 text-sm shadow-[var(--shadow-card)]">
          <div className="px-3 py-2 text-[var(--color-text-muted)]">Signed in as <span className="font-medium text-[var(--color-primary-strong)]">{accountLabel}</span></div>
          <div className="my-1 border-t border-[var(--color-border)]" />
          <Link href="/profile" onClick={() => setOpen(false)} className="block rounded-[var(--radius-sm)] px-3 py-2 hover:bg-[var(--color-primary-soft)]">My Profile</Link>
          <Link href="/orders" className="block rounded-[var(--radius-sm)] px-3 py-2 hover:bg-[var(--color-primary-soft)]">My Orders</Link>
          <div className="my-1 border-t border-[var(--color-border)]" />
          <button onClick={() => { clearAuth(); clearCart(); window.location.href = '/' }} className="w-full rounded-[var(--radius-sm)] px-3 py-2 text-left text-[var(--color-primary)] hover:bg-[var(--color-primary-soft)]">Logout</button>
        </div>
      )}
    </div>
  )
}
