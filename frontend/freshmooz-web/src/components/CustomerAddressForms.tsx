"use client"

import { useState } from 'react'
import { apiAddMyAddress, apiGetMyClientProfile, apiUpdateMyAddress, apiUpsertMyClientProfile, type ClientAddress } from '@/lib/api'
import { getToken } from '@/lib/auth'

const addressFieldsComplete = (line1: string, city: string, state: string, pin: string) =>
  line1.trim() && city.trim() && state.trim() && /^\d{6}$/.test(pin.replace(/[\s-]/g, ''))
const addressFieldsError = 'Enter an address, city, state and six-digit PIN code.'

export function AddAddressInline({ firstAddress, initiallyOpen = firstAddress, customerName, customerEmail, onAdded, onCancel }: {
  firstAddress: boolean
  initiallyOpen?: boolean
  customerName: string
  customerEmail?: string
  onAdded: (addr: ClientAddress) => void
  onCancel?: () => void
}) {
  const [open, setOpen] = useState(initiallyOpen)
  const [label, setLabel] = useState('')
  const [line1, setLine1] = useState('')
  const [line2, setLine2] = useState('')
  const [city, setCity] = useState('')
  const [state, setState] = useState('')
  const [pincode, setPincode] = useState('')
  const [phone, setPhone] = useState('')
  const [saving, setSaving] = useState(false)
  const [err, setErr] = useState<string | null>(null)

  const onSave = async () => {
    setErr(null)
    const token = getToken()
    if (!token) { setErr('Sign in required'); return }
    if (!addressFieldsComplete(line1, city, state, pincode)) { setErr(addressFieldsError); return }
    setSaving(true)
    try{
      if (firstAddress && !(await apiGetMyClientProfile(token))) {
        await apiUpsertMyClientProfile({ name: customerName, email: customerEmail }, token)
      }
      const payload = { label, addressLine1: line1, addressLine2: line2, city: city.trim(), state: state.trim(), postalCode: pincode, phone, country: 'India', isDefault: true }
      const addr = await apiAddMyAddress(payload, token)
      onAdded(addr)
      setOpen(false)
      setLabel(''); setLine1(''); setLine2(''); setCity(''); setState(''); setPincode(''); setPhone('')
    }catch(e:any){ setErr(e?.message||'Failed to save') }
    finally{ setSaving(false) }
  }

  if (!open) return <button type="button" className="storefront-button-secondary w-full text-sm sm:w-auto" onClick={()=>setOpen(true)}>Add new address</button>
  return (
    <div className="rounded-xl border border-[var(--color-border)] bg-[var(--color-page)] p-3 space-y-2">
      <div className="grid md:grid-cols-2 gap-2 [&>input]:min-w-0">
        <input aria-label="Label" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" placeholder="Label (e.g., Home, Office)" value={label} onChange={e=>setLabel(e.target.value)} />
        <input aria-label="Phone" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" placeholder="Phone (optional)" value={phone} onChange={e=>setPhone(e.target.value)} />
      </div>
      <input aria-label="Address line 1" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" placeholder="Address line 1" value={line1} onChange={e=>setLine1(e.target.value)} />
      <input aria-label="Address line 2" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" placeholder="Address line 2 (optional)" value={line2} onChange={e=>setLine2(e.target.value)} />
      <div className="grid sm:grid-cols-3 gap-2 [&>input]:min-w-0">
        <input aria-label="City" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" placeholder="City" value={city} onChange={e=>setCity(e.target.value)} />
        <input aria-label="State" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" placeholder="State" value={state} onChange={e=>setState(e.target.value)} />
        <input aria-label="PIN code" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" inputMode="numeric" placeholder="PIN code" value={pincode} onChange={e=>setPincode(e.target.value)} />
      </div>
      {err && <p role="alert" className="text-sm text-[var(--color-error)]">{err}</p>}
      <div className="flex items-center gap-2">
        <button type="button" className="storefront-button-primary !min-h-10 !px-3 !py-2 text-sm disabled:opacity-60" disabled={saving} onClick={onSave}>{saving?'Saving...':'Save address'}</button>
        <button type="button" className="storefront-button-secondary !min-h-10 !px-3 !py-2 text-sm disabled:opacity-60" disabled={saving} onClick={()=>{setOpen(false); setErr(null); onCancel?.()}}>Cancel</button>
      </div>
    </div>
  )
}

export function EditAddressInline({ address, onSaved, onCancel }: { address: ClientAddress, onSaved: (addr: ClientAddress)=>void, onCancel: ()=>void }) {
  const [label, setLabel] = useState(address.label || '')
  const [line1, setLine1] = useState(address.addressLine1)
  const [line2, setLine2] = useState(address.addressLine2 || '')
  const [city, setCity] = useState(address.city || '')
  const [state, setState] = useState(address.state || '')
  const [pincode, setPincode] = useState(address.postalCode || '')
  const [phone, setPhone] = useState(address.phone || '')
  const [saving, setSaving] = useState(false)
  const [err, setErr] = useState<string | null>(null)
  const onSave = async () => {
    setErr(null)
    const token = getToken()
    if (!token) { setErr('Sign in required'); return }
    if (!addressFieldsComplete(line1, city, state, pincode)) { setErr(addressFieldsError); return }
    setSaving(true)
    try{
      const payload = { label, addressLine1: line1, addressLine2: line2, city: city.trim(), state: state.trim(), postalCode: pincode, phone, country: 'India', isDefault: true }
      const updated = await apiUpdateMyAddress(address.id, payload, token)
      onSaved(updated)
    }catch(e:any){ setErr(e?.message||'Failed to save') }
    finally{ setSaving(false) }
  }
  return (
    <div className="rounded-xl border border-[var(--color-border)] bg-[var(--color-page)] p-3 space-y-2 mt-2">
      <div className="grid md:grid-cols-2 gap-2 [&>input]:min-w-0">
        <input aria-label="Label" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" placeholder="Label" value={label} onChange={e=>setLabel(e.target.value)} />
        <input aria-label="Phone" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" placeholder="Phone (optional)" value={phone} onChange={e=>setPhone(e.target.value)} />
      </div>
      <input aria-label="Address line 1" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" placeholder="Address line 1" value={line1} onChange={e=>setLine1(e.target.value)} />
      <input aria-label="Address line 2" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" placeholder="Address line 2 (optional)" value={line2} onChange={e=>setLine2(e.target.value)} />
      <div className="grid sm:grid-cols-3 gap-2 [&>input]:min-w-0">
        <input aria-label="City" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" placeholder="City" value={city} onChange={e=>setCity(e.target.value)} />
        <input aria-label="State" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" placeholder="State" value={state} onChange={e=>setState(e.target.value)} />
        <input aria-label="PIN code" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" inputMode="numeric" placeholder="PIN code" value={pincode} onChange={e=>setPincode(e.target.value)} />
      </div>
      {err && <p role="alert" className="text-sm text-[var(--color-error)]">{err}</p>}
      <div className="flex items-center gap-2">
        <button type="button" className="storefront-button-primary !min-h-10 !px-3 !py-2 text-sm disabled:opacity-60" disabled={saving} onClick={onSave}>{saving?'Saving...':'Save changes'}</button>
        <button type="button" className="storefront-button-secondary !min-h-10 !px-3 !py-2 text-sm disabled:opacity-60" onClick={onCancel}>Cancel</button>
      </div>
    </div>
  )
}
