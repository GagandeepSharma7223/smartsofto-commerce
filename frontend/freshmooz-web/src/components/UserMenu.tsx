"use client"
import Link from 'next/link'
import { UserRound } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { useClientUser, clearAuth } from '@/lib/auth'
import { clearCart } from '@/lib/cart'

export default function UserMenu() {
  const user = useClientUser()
  const [open, setOpen] = useState(false)
  const ref = useRef<HTMLDivElement>(null)
  const trigger = useRef<HTMLButtonElement>(null)
  const name = user?.displayName?.trim().split(/\s+/)[0]
  const label = name && !/[@\d]/.test(name) ? 'Hi, ' + name : 'Account'
  const links = user
    ? [['My profile','/profile'],['My orders','/orders'],['Saved addresses','/profile#profile-addresses'],['Help and support','/account-support']]
    : [['Sign in','/login'],['Create account','/register'],['My orders','/login?returnTo=orders'],['Help and support','/contact']]

  useEffect(() => {
    if (!open) return
    const outside = (e: PointerEvent) => { if (!ref.current?.contains(e.target as Node)) setOpen(false) }
    document.addEventListener('pointerdown', outside)
    return () => document.removeEventListener('pointerdown', outside)
  }, [open])

  return <div className="relative" ref={ref}
    onBlur={e=>{ if (!e.currentTarget.contains(e.relatedTarget)) setOpen(false) }}
    onKeyDown={e=>{ if (e.key==='Escape') { setOpen(false); trigger.current?.focus() } }}>
    <button ref={trigger} onClick={()=>setOpen(!open)} aria-expanded={open} aria-label={user ? 'Account: ' + label : 'Account'}
      className="flex min-h-11 min-w-11 items-center justify-center gap-2 font-semibold">
      <UserRound size={22}/><span className="hidden max-w-28 truncate lg:block">{label}</span>
    </button>
    {open && <nav aria-label="Account links" className="absolute right-0 z-50 mt-2 grid w-56 rounded-2xl border border-[var(--color-border)] bg-white p-2 text-sm shadow-lg">
      {user && <strong className="truncate px-3 py-2">{label}</strong>}
      {links.map(([text, href])=><Link key={href} href={href} onClick={()=>setOpen(false)}
        className="rounded-lg px-3 py-3 hover:bg-[var(--color-primary-soft)]">{text}</Link>)}
      {user && <button className="px-3 py-3 text-left" onClick={()=>{clearAuth();clearCart();window.location.href='/'}}>Sign out</button>}
    </nav>}
  </div>
}
