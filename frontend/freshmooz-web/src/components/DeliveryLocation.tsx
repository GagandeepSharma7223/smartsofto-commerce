'use client'

import { createContext, useContext, useEffect, useRef, useState, type ReactNode } from 'react'
import { usePathname } from 'next/navigation'
import { MapPin } from 'lucide-react'
import { apiListMyAddresses, checkDeliveryPin, type ClientAddress, type DeliveryTerms } from '@/lib/api'
import { getToken, useClientUser } from '@/lib/auth'
import { normalizeDeliveryPin, readDeliveryPin, rememberDeliveryPin } from '@/lib/delivery'
import { formatStorefrontPrice } from '@/lib/storefront'
import { Dialog, DialogContent, DialogDescription, DialogTitle } from './ui/dialog'

type Location = {
  pin: string
  explicit: string
  addresses: ClientAddress[]
  loading: boolean
  terms?: DeliveryTerms
  failed: boolean
  open: (trigger: HTMLElement) => void
}
const Delivery = createContext<Location | null>(null)
export const useDelivery = () => useContext(Delivery)!
const money = (n: number) => formatStorefrontPrice(n, 'INR')

export function DeliveryProvider({ children }: { children: ReactNode }) {
  const user = useClientUser()
  const owner = user === undefined ? undefined : user?.id || ''
  const path = usePathname()
  const [saved, setSaved] = useState<{ owner: string; explicit: string; addresses: ClientAddress[]; loading: boolean }>()
  const current = saved?.owner === owner ? saved : undefined
  const addresses = current?.addresses ?? []
  const explicit = current?.explicit ?? ''
  const pin = explicit || normalizeDeliveryPin((addresses.find(a => a.isDefault) ?? addresses[0])?.postalCode)
  const [visible, setVisible] = useState(false)
  const [draft, setDraft] = useState('')
  const [invalid, setInvalid] = useState(false)
  const [editing, setEditing] = useState(false)
  const [retry, setRetry] = useState(0)
  const trigger = useRef<HTMLElement | null>(null)
  const [result, setResult] = useState<{ key: string; terms?: DeliveryTerms }>()
  const key = JSON.stringify([owner, pin, retry])
  const terms = result?.key === key ? result.terms : undefined
  const failed = result?.key === key && !terms

  useEffect(() => {
    setVisible(false)
    setDraft('')
    if (owner === undefined) return
    let active = true
    const token = owner && getToken()
    setSaved({ owner, explicit: readDeliveryPin(owner), addresses: [], loading: !!token })
    if (token) apiListMyAddresses(token).catch(() => []).then(list => {
      if (active) setSaved(prev => prev && { ...prev, addresses: Array.isArray(list) ? list : [], loading: false })
    })
    return () => { active = false }
  }, [owner, path === '/profile' || path === '/checkout'])

  useEffect(() => {
    if (!pin) return
    const controller = new AbortController()
    const timer = setTimeout(() => controller.abort(), 9000)
    let active = true
    checkDeliveryPin(pin, getToken() ?? undefined, controller.signal)
      .then(value => { if (active) setResult({ key, terms: value }) })
      .catch(() => { if (active) setResult({ key }) })
      .finally(() => clearTimeout(timer))
    return () => { active = false; clearTimeout(timer); controller.abort() }
  }, [pin, key])

  useEffect(() => {
    const refresh = () => {
      if (document.visibilityState !== 'visible') return
      if (owner === '') setSaved(prev => prev && { ...prev, explicit: readDeliveryPin() })
      setRetry(value => value + 1)
    }
    document.addEventListener('visibilitychange', refresh)
    return () => document.removeEventListener('visibilitychange', refresh)
  }, [owner])

  function open(button: HTMLElement) {
    trigger.current = button
    setDraft(pin)
    setInvalid(false)
    setEditing(!pin)
    setVisible(true)
    if (pin) setRetry(value => value + 1)
  }
  function change() {
    setDraft('')
    setEditing(true)
    requestAnimationFrame(() => document.getElementById('delivery-pin')?.focus())
  }
  return <Delivery.Provider value={{ pin, explicit, addresses, loading: !!current?.loading, terms, failed, open }}>
    {children}
    <Dialog open={visible} onOpenChange={setVisible}>
      <DialogContent className="delivery-dialog" onCloseAutoFocus={e => {
        if (trigger.current?.isConnected) { e.preventDefault(); trigger.current.focus({preventScroll:true}) }
      }}>
        <DialogTitle className="pr-9 text-[var(--color-primary-strong)]">Check delivery availability</DialogTitle>
        <DialogDescription>Enter your PIN code to see if we deliver to your area.</DialogDescription>
        {editing || !pin ? <form className="grid gap-3" onSubmit={e => {
          e.preventDefault()
          if (!/^[0-9]{6}$/.test(draft)) { setInvalid(true); return }
          if (!current) return
          rememberDeliveryPin(draft, owner)
          setSaved({ ...current, explicit: draft })
          setEditing(false)
          setRetry(value => value + 1)
        }}>
          <label className="text-sm font-semibold" htmlFor="delivery-pin">Delivery PIN code</label>
          <input id="delivery-pin" className="storefront-input" inputMode="numeric" autoComplete="postal-code"
            aria-invalid={invalid} aria-describedby={invalid ? 'pin-error' : undefined}
            placeholder="Enter six digits" value={draft} onChange={e => { setDraft(e.target.value); setInvalid(false) }} />
          {invalid && <span id="pin-error" role="alert" className="text-sm text-[var(--color-error)]">Enter a six-digit PIN code.</span>}
          <button disabled={!current} className="storefront-button-primary">Check availability</button>
          <p className="text-sm">You can continue browsing without entering a PIN code.</p>
        </form> : <>
          <div className="flex items-center justify-between"><strong>{pin}</strong>
            <button onClick={change} className="min-h-11 underline">Change PIN code</button></div>
          <div role="status" className="rounded-2xl bg-[var(--color-page)] p-4 text-sm leading-6">
            {failed ? <>We couldn't check delivery right now. <button className="font-bold underline" onClick={() => setRetry(n => n + 1)}>Retry</button></>
              : !terms ? 'Checking availability…'
              : !terms.serviceable ? <>We don't deliver here yet. Try another PIN code or continue browsing.</>
              : <>
                <strong className="block text-base text-[var(--color-primary)]">Delivery available</strong>
                {terms.minimumOrder != null && <p>{terms.minimumOrder ? 'Minimum order ' + money(terms.minimumOrder) : 'No minimum order'}</p>}
                <p>{terms.deliveryCharge == null ? 'Paid delivery is currently unavailable.' :
                  terms.deliveryCharge === 0 ? 'Free delivery' : 'Standard delivery fee ' + money(terms.deliveryCharge)}</p>
                {terms.freeDeliveryThreshold != null && <p>Free delivery from {money(terms.freeDeliveryThreshold)} after discounts.</p>}
                <p>Final charges depend on your basket and checkout address.</p>
                <p className="mt-2">Delivery timing will be confirmed after your order is accepted.</p>
              </>}
          </div>
        </>}
        <button className="storefront-button-secondary" onClick={() => setVisible(false)}>Continue browsing</button>
      </DialogContent>
    </Dialog>
  </Delivery.Provider>
}

export function DeliveryButton({ className = 'delivery-selector', children }: { className?: string; children?: ReactNode }) {
  const { pin, terms, failed, open } = useDelivery()
  return <button type="button" className={className} onClick={e => open(e.currentTarget)}>
    <MapPin size={17} aria-hidden="true" />
    {children || (pin ? (failed ? 'Retry PIN ' : terms?.serviceable === false ? 'Unavailable · ' : terms ? 'Deliver to ' : 'Checking ') + pin : 'Check delivery availability')}
  </button>
}
