"use client"

import { useId, useState } from 'react'
import { apiAddMyAddress, apiGetMyClientProfile, apiUpdateMyAddress, apiUpsertMyClientProfile, type ClientAddress } from '@/lib/api'
import { getToken } from '@/lib/auth'
import { normalizeDeliveryPin } from '@/lib/delivery'
import { deliveryPhoneError, normalizeDeliveryPhone } from '@/lib/delivery-phone'
import { FieldError, requiredField, useFieldValidation } from '@/components/FieldValidation'

const addressRules = {
  line1: requiredField('Enter address line 1.'),
  city: requiredField('Enter your city.'),
  state: requiredField('Enter your state.'),
  pin: (value: string) => normalizeDeliveryPin(value) ? undefined : 'Enter a six-digit PIN code.',
  phone: (value: string) => value.trim() && !normalizeDeliveryPhone(value) ? deliveryPhoneError : undefined,
}

function useAddressValidation() {
  const id = useId()
  const validation = useFieldValidation()
  return {
    field: (name: keyof typeof addressRules) => validation.field(`${id}-${name}`, addressRules[name]),
    error: (name: keyof typeof addressRules) => <FieldError id={`${id}-${name}`} message={validation.errors[`${id}-${name}`]} />,
    validate: (line1: string, city: string, state: string, pin: string, phone: string) => validation.validate({
      [`${id}-line1`]: addressRules.line1(line1), [`${id}-city`]: addressRules.city(city),
      [`${id}-state`]: addressRules.state(state), [`${id}-pin`]: addressRules.pin(pin),
      [`${id}-phone`]: addressRules.phone(phone),
    }),
    clear: validation.clear,
  }
}

export function AddAddressInline({ firstAddress, initiallyOpen = firstAddress, customerName, customerEmail, onAdded, onCancel }: {
  firstAddress: boolean
  initiallyOpen?: boolean
  customerName: string
  customerEmail?: string
  onAdded: (addr: ClientAddress) => void
  onCancel?: () => void
}) {
  const [open, setOpen] = useState(initiallyOpen)
  const validation = useAddressValidation()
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
    if (!validation.validate(line1, city, state, pincode, phone)) return
    setSaving(true)
    try{
      if (firstAddress) {
        const profile = await apiGetMyClientProfile(token)
        if (!profile || profile.hasClientProfile === false) {
          await apiUpsertMyClientProfile({ name: profile?.name || customerName, email: profile?.email ?? customerEmail }, token)
        }
      }
      const payload = { label, addressLine1: line1, addressLine2: line2, city: city.trim(), state: state.trim(), postalCode: pincode, phone: normalizeDeliveryPhone(phone), country: 'India', isDefault: true }
      const addr = await apiAddMyAddress({ ...payload, name: customerName.trim() || undefined }, token)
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
        <div>
          <input {...validation.field('phone')} type="tel" autoComplete="tel-national" aria-label="Delivery phone" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" placeholder="Delivery phone (optional)" value={phone} onChange={e=>setPhone(e.target.value)} />
          {validation.error('phone')}
        </div>
      </div>
      <div className="min-w-0">
        <input {...validation.field('line1')} autoComplete="address-line1" aria-label="Address line 1" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" placeholder="Address line 1" value={line1} onChange={e=>setLine1(e.target.value)} />
        {validation.error('line1')}
      </div>
      <input aria-label="Address line 2" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" placeholder="Address line 2 (optional)" value={line2} onChange={e=>setLine2(e.target.value)} />
      <div className="grid sm:grid-cols-3 gap-2 [&>input]:min-w-0">
        <div className="min-w-0">
          <input {...validation.field('city')} autoComplete="address-level2" aria-label="City" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" placeholder="City" value={city} onChange={e=>setCity(e.target.value)} />
          {validation.error('city')}
        </div>
        <div className="min-w-0">
          <input {...validation.field('state')} autoComplete="address-level1" aria-label="State" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" placeholder="State" value={state} onChange={e=>setState(e.target.value)} />
          {validation.error('state')}
        </div>
        <div className="min-w-0">
          <input {...validation.field('pin')} autoComplete="postal-code" aria-label="PIN code" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" inputMode="numeric" placeholder="PIN code" value={pincode} onChange={e=>setPincode(e.target.value)} />
          {validation.error('pin')}
        </div>
      </div>
      {err && <p role="alert" className="text-sm text-[var(--color-error)]">{err}</p>}
      <div className="flex items-center gap-2">
        <button type="button" className="storefront-button-primary !min-h-10 !px-3 !py-2 text-sm disabled:opacity-60" disabled={saving} onClick={onSave}>{saving?'Saving...':'Save address'}</button>
        <button type="button" className="storefront-button-secondary !min-h-10 !px-3 !py-2 text-sm disabled:opacity-60" disabled={saving} onClick={()=>{setOpen(false); setErr(null); validation.clear(); onCancel?.()}}>Cancel</button>
      </div>
    </div>
  )
}

export function EditAddressInline({ address, onSaved, onCancel }: { address: ClientAddress, onSaved: (addr: ClientAddress)=>void, onCancel: ()=>void }) {
  const validation = useAddressValidation()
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
    const phoneChanged = phone !== (address.phone || '')
    if (!validation.validate(line1, city, state, pincode, phoneChanged ? phone : '')) return
    setSaving(true)
    try{
      const payload = { label, addressLine1: line1, addressLine2: line2, city: city.trim(), state: state.trim(), postalCode: pincode,
        phone: phoneChanged ? normalizeDeliveryPhone(phone) ?? '' : undefined, country: 'India', isDefault: address.isDefault }
      const updated = await apiUpdateMyAddress(address.id, payload, token)
      onSaved(updated)
    }catch(e:any){ setErr(e?.message||'Failed to save') }
    finally{ setSaving(false) }
  }
  return (
    <div className="rounded-xl border border-[var(--color-border)] bg-[var(--color-page)] p-3 space-y-2 mt-2">
      <div className="grid md:grid-cols-2 gap-2 [&>input]:min-w-0">
        <input aria-label="Label" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" placeholder="Label" value={label} onChange={e=>setLabel(e.target.value)} />
        <div>
          <input {...validation.field('phone')} type="tel" autoComplete="tel-national" aria-label="Delivery phone" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" placeholder="Delivery phone (optional)" value={phone} onChange={e=>setPhone(e.target.value)} />
          {validation.error('phone')}
        </div>
      </div>
      <div className="min-w-0">
        <input {...validation.field('line1')} autoComplete="address-line1" aria-label="Address line 1" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" placeholder="Address line 1" value={line1} onChange={e=>setLine1(e.target.value)} />
        {validation.error('line1')}
      </div>
      <input aria-label="Address line 2" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" placeholder="Address line 2 (optional)" value={line2} onChange={e=>setLine2(e.target.value)} />
      <div className="grid sm:grid-cols-3 gap-2 [&>input]:min-w-0">
        <div className="min-w-0">
          <input {...validation.field('city')} autoComplete="address-level2" aria-label="City" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" placeholder="City" value={city} onChange={e=>setCity(e.target.value)} />
          {validation.error('city')}
        </div>
        <div className="min-w-0">
          <input {...validation.field('state')} autoComplete="address-level1" aria-label="State" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" placeholder="State" value={state} onChange={e=>setState(e.target.value)} />
          {validation.error('state')}
        </div>
        <div className="min-w-0">
          <input {...validation.field('pin')} autoComplete="postal-code" aria-label="PIN code" className="storefront-input min-w-0 !min-h-10 !rounded-xl !px-3 !py-2 text-sm" inputMode="numeric" placeholder="PIN code" value={pincode} onChange={e=>setPincode(e.target.value)} />
          {validation.error('pin')}
        </div>
      </div>
      {err && <p role="alert" className="text-sm text-[var(--color-error)]">{err}</p>}
      <div className="flex items-center gap-2">
        <button type="button" className="storefront-button-primary !min-h-10 !px-3 !py-2 text-sm disabled:opacity-60" disabled={saving} onClick={onSave}>{saving?'Saving...':'Save changes'}</button>
        <button type="button" className="storefront-button-secondary !min-h-10 !px-3 !py-2 text-sm disabled:opacity-60" onClick={onCancel}>Cancel</button>
      </div>
    </div>
  )
}
