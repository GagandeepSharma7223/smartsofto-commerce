"use client"

import Link from 'next/link'
import { useEffect, useState, type FormEvent } from 'react'
import { AddAddressInline, EditAddressInline } from '@/components/CustomerAddressForms'
import { apiDeleteMyAddress, apiGetMyClientProfile, apiListMyAddresses, apiUpsertMyClientProfile, type ClientAddress, type ClientProfile } from '@/lib/api'
import { getToken, useClientUser, type AuthUser } from '@/lib/auth'

type Contact = { name: string; email: string; phoneNumber: string }
type Notice = { text: string; error?: boolean }

function readContact(profile: ClientProfile | null, user: AuthUser): Contact {
  return {
    name: profile?.name ?? user.username,
    email: profile?.email ?? user.email ?? '',
    phoneNumber: profile?.phoneNumber ?? profile?.phone ?? '',
  }
}

export default function ProfilePage() {
  const user = useClientUser()
  return (
    <div className="landing">
      <main id="main-content" className="mx-auto max-w-4xl space-y-5 px-4 py-8">
        <h1 className="text-2xl font-bold">My Profile</h1>
        {user === undefined ? <p role="status">Loading your profile…</p> : user ? (
          <CustomerProfile key={user.id} user={user} />
        ) : (
          <p>Please <Link href="/login" className="underline">sign in</Link> to view your profile.</p>
        )}
      </main>
    </div>
  )
}

function CustomerProfile({ user }: { user: AuthUser }) {
  const [contact, setContact] = useState<Contact | null>(null)
  const [savedPhone, setSavedPhone] = useState('')
  const [addresses, setAddresses] = useState<ClientAddress[]>([])
  const [loadError, setLoadError] = useState('')
  const [retry, setRetry] = useState(0)
  const [saving, setSaving] = useState(false)
  const [deleting, setDeleting] = useState(false)
  const [editing, setEditing] = useState<ClientAddress | null>(null)
  const [errors, setErrors] = useState<Partial<Contact>>({})
  const [contactNotice, setContactNotice] = useState<Notice>()
  const [addressNotice, setAddressNotice] = useState<Notice>()

  useEffect(() => {
    let active = true
    const token = getToken()
    if (!token) {
      setLoadError('Please sign in again to load your profile.')
      return
    }
    Promise.all([apiGetMyClientProfile(token), apiListMyAddresses(token)])
      .then(([profile, saved]) => {
        if (!active) return
        const loaded = readContact(profile, user)
        setContact(loaded)
        setSavedPhone(loaded.phoneNumber.trim())
        setAddresses(saved)
      })
      .catch(() => { if (active) setLoadError('Could not load your profile. Please try again.') })
    return () => { active = false }
  }, [user, retry])

  const saveContact = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (!contact || saving) return
    setContactNotice(undefined)
    const name = contact.name.trim()
    const email = contact.email.trim()
    const phone = contact.phoneNumber.trim()
    const normalizedPhone = phone.replace(/[\s()-]/g, '').replace(/^\+91/, '')
    const invalid: Partial<Contact> = {}
    if (!name) invalid.name = 'Enter your name.'
    if (email && !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email)) invalid.email = 'Enter a valid email address.'
    if (phone && phone !== savedPhone && !/^\d{10}$/.test(normalizedPhone)) invalid.phoneNumber = 'Enter a 10-digit phone number.'
    setErrors(invalid)
    if (Object.keys(invalid).length) return

    const token = getToken()
    if (!token) { setContactNotice({ text: 'Please sign in again to save your profile.', error: true }); return }
    setSaving(true)
    try {
      const profile = await apiUpsertMyClientProfile({ name, email, phoneNumber: phone }, token)
      const saved = readContact(profile, user)
      setContact(saved)
      setSavedPhone(saved.phoneNumber.trim())
      setContactNotice({ text: 'Contact information saved.' })
    } catch (error) {
      setContactNotice({ text: error instanceof Error ? error.message : 'Could not save your contact information.', error: true })
    } finally {
      setSaving(false)
    }
  }

  const addressSaved = (address: ClientAddress, text: string) => {
    setAddresses(list => {
      const existing = list.filter(item => item.id !== address.id)
      return [...existing.map(item => address.isDefault ? { ...item, isDefault: false } : item), address]
        .sort((a, b) => Number(!!b.isDefault) - Number(!!a.isDefault))
    })
    setEditing(null)
    setAddressNotice({ text })
  }

  const deleteAddress = async (address: ClientAddress) => {
    if (deleting || !window.confirm('Delete this saved address?')) return
    const token = getToken()
    if (!token) { setAddressNotice({ text: 'Please sign in again to manage addresses.', error: true }); return }
    setAddressNotice(undefined)
    setDeleting(true)
    try {
      await apiDeleteMyAddress(address.id, token)
      setAddresses(list => list.filter(item => item.id !== address.id))
      setAddressNotice({ text: 'Address deleted.' })
    } catch {
      setAddressNotice({ text: 'Could not delete this address. Please try again.', error: true })
    } finally {
      setDeleting(false)
    }
  }

  if (loadError) return (
    <div className="space-y-2">
      <p role="alert" className="text-red-700">{loadError}</p>
      <button type="button" className="underline" onClick={() => {
        setLoadError('')
        setRetry(attempt => attempt + 1)
      }}>Try again</button>
    </div>
  )
  if (!contact) return <p role="status">Loading your profile…</p>

  return (
    <div className="grid gap-6 md:grid-cols-2">
      <section className="storefront-surface space-y-4 p-5" aria-labelledby="profile-contact">
        <h2 id="profile-contact" className="text-lg font-semibold">Contact information</h2>
        <form className="space-y-4" onSubmit={saveContact} noValidate>
          {([
            { field: 'name', label: 'Full name', type: 'text', autoComplete: 'name' },
            { field: 'email', label: 'Contact email', type: 'email', autoComplete: 'email' },
            { field: 'phoneNumber', label: 'Phone number', type: 'tel', autoComplete: 'tel' },
          ] as const).map(({ field, label, type, autoComplete }) => (
            <div key={field} className="space-y-1">
              <label htmlFor={`profile-${field}`} className="block text-sm font-medium">{label}</label>
              <input
                id={`profile-${field}`}
                name={field}
                type={type}
                autoComplete={autoComplete}
                className="storefront-input w-full"
                value={contact[field]}
                disabled={saving}
                required={field === 'name'}
                aria-invalid={!!errors[field]}
                aria-describedby={errors[field] ? `profile-${field}-error` : undefined}
                onChange={event => {
                  setContact({ ...contact, [field]: event.target.value })
                  setErrors(previous => ({ ...previous, [field]: undefined }))
                  setContactNotice(undefined)
                }}
              />
              {errors[field] && <p id={`profile-${field}-error`} role="alert" className="text-sm text-red-700">{errors[field]}</p>}
            </div>
          ))}
          <button type="submit" className="storefront-button-primary disabled:opacity-60" disabled={saving}>
            {saving ? 'Saving…' : 'Save contact information'}
          </button>
          {contactNotice && <p role={contactNotice.error ? 'alert' : 'status'} className={contactNotice.error ? 'text-sm text-red-700' : 'text-sm text-green-700'}>{contactNotice.text}</p>}
        </form>
      </section>

      <section className="storefront-surface min-w-0 space-y-4 p-5" aria-labelledby="profile-addresses">
        <h2 id="profile-addresses" className="text-lg font-semibold">Saved delivery addresses</h2>
        {!addresses.length && <p className="text-sm text-slate-600">No saved delivery addresses.</p>}
        {addresses.map(address => (
          <div key={address.id} className="space-y-2 rounded-xl border border-[#E7E1D6] p-3 text-sm">
            <div className="flex flex-wrap items-center gap-2">
              <span className="font-semibold">{address.label || 'Delivery address'}</span>
              {address.isDefault && <span className="storefront-status">Default</span>}
            </div>
            <p>{[address.addressLine1, address.addressLine2, address.city, address.state, address.postalCode].filter(Boolean).join(', ')}</p>
            {editing?.id === address.id ? (
              <EditAddressInline address={editing} onSaved={updated => addressSaved(updated, 'Address updated.')} onCancel={() => setEditing(null)} />
            ) : (
              <div className="flex gap-3">
                <button type="button" className="underline disabled:opacity-50" disabled={deleting || !!editing} onClick={() => { setAddressNotice(undefined); setEditing(address) }}>Edit</button>
                <button type="button" className="text-red-700 underline disabled:opacity-50" disabled={deleting || !!editing} onClick={() => deleteAddress(address)}>Delete</button>
              </div>
            )}
          </div>
        ))}
        {!editing && !deleting && (
          <AddAddressInline
            firstAddress={!addresses.length}
            customerName={user.username}
            customerEmail={user.email}
            onAdded={address => addressSaved(address, 'Address saved.')}
          />
        )}
        {addressNotice && <p role={addressNotice.error ? 'alert' : 'status'} className={addressNotice.error ? 'text-sm text-red-700' : 'text-sm text-green-700'}>{addressNotice.text}</p>}
      </section>
    </div>
  )
}
