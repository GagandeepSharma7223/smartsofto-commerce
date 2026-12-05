"use client"

import Link from 'next/link'
import { useEffect, useState, type FormEvent } from 'react'
import AccountNavigation from '@/components/AccountNavigation'
import ContactVerification, { useContactVerification } from '@/components/ContactVerification'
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
      <main id="main-content" className="storefront-shell space-y-5 py-6 sm:space-y-6 sm:py-10">
        <nav aria-label="Breadcrumb" className="flex items-center gap-2 text-sm text-[var(--color-text-muted)]">
          <Link href="/" className="hover:underline">Home</Link>
          <span aria-hidden="true">/</span>
          <span aria-current="page">My Account</span>
        </nav>
        <div className="space-y-2">
          <h1 className="storefront-heading">My Account</h1>
          <p className="text-sm text-[var(--color-text-muted)] sm:text-base">Manage your contact details and saved delivery addresses.</p>
        </div>
        <AccountNavigation current="/profile" />
        {user === undefined ? <p role="status" className="storefront-surface p-5 text-[var(--color-text-muted)]">Loading your profile…</p> : user ? (
          <CustomerProfile key={user.id} user={user} />
        ) : (
          <section className="storefront-surface space-y-4 p-6 text-center">
            <p>Sign in to view your profile.</p>
            <Link href="/login" className="storefront-button-primary">Sign in</Link>
          </section>
        )}
      </main>
  )
}

function CustomerProfile({ user }: { user: AuthUser }) {
  const verification = useContactVerification(user.id)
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
    if (deleting || !window.confirm('Remove this saved address?')) return
    const token = getToken()
    if (!token) { setAddressNotice({ text: 'Please sign in again to manage addresses.', error: true }); return }
    setAddressNotice(undefined)
    setDeleting(true)
    try {
      await apiDeleteMyAddress(address.id, token)
      setAddresses(list => list.filter(item => item.id !== address.id))
      setAddressNotice({ text: 'Address removed.' })
    } catch {
      setAddressNotice({ text: 'Could not remove this address. Please try again.', error: true })
    } finally {
      setDeleting(false)
    }
  }

  if (loadError) return (
    <section className="storefront-surface space-y-4 p-5">
      <p role="alert" className="text-[var(--color-error)]">{loadError}</p>
      <button type="button" className="storefront-button-secondary" onClick={() => {
        setLoadError('')
        setRetry(attempt => attempt + 1)
      }}>Try again</button>
    </section>
  )
  if (!contact) return <p role="status" className="storefront-surface p-5 text-[var(--color-text-muted)]">Loading your profile…</p>

  return (
    <div className="grid items-start gap-4 md:grid-cols-2 lg:gap-6">
      <div className="min-w-0 space-y-4">
      <section className="storefront-surface min-w-0 space-y-4 p-4 sm:p-6" aria-labelledby="profile-contact">
        <h2 id="profile-contact" className="text-lg font-bold">Personal information</h2>
        <form className="space-y-4" onSubmit={saveContact} noValidate>
          {([
            { field: 'name', label: 'Full name', type: 'text', autoComplete: 'name' },
            { field: 'email', label: 'Order contact email', type: 'email', autoComplete: 'email' },
            { field: 'phoneNumber', label: 'Delivery contact phone', type: 'tel', autoComplete: 'tel' },
          ] as const).map(({ field, label, type, autoComplete }) => (
            <div key={field} className="space-y-1">
              <label htmlFor={`profile-${field}`} className="block text-sm font-semibold">{label}</label>
              <input
                id={`profile-${field}`}
                name={field}
                type={type}
                autoComplete={autoComplete}
                className="storefront-input !py-2.5 disabled:opacity-60 aria-invalid:border-[var(--color-error)]"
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
              {errors[field] && <p id={`profile-${field}-error`} role="alert" className="text-sm text-[var(--color-error)]">{errors[field]}</p>}
            </div>
          ))}
          <button type="submit" className="storefront-button-primary w-full disabled:cursor-not-allowed disabled:opacity-60 sm:w-auto" disabled={saving}>
            {saving ? 'Saving…' : 'Save changes'}
          </button>
          {contactNotice && <p role={contactNotice.error ? 'alert' : 'status'} className={`rounded-lg bg-[var(--color-page)] p-3 text-sm ${contactNotice.error ? 'text-[var(--color-error)]' : 'text-[var(--color-primary)]'}`}>{contactNotice.text}</p>}
        </form>
      </section>
        {verification.status ? (
          <ContactVerification status={verification.status} channels={['email', 'mobile']} onVerified={verification.update} allowChanges />
        ) : verification.error ? (
          <section className="storefront-surface space-y-3 p-4">
            <p role="alert">{verification.error}</p>
            <button type="button" className="storefront-button-secondary" onClick={verification.reload}>Try again</button>
          </section>
        ) : <p role="status" className="text-sm text-[var(--color-text-muted)]">Loading account verification…</p>}
      </div>

      <section className="storefront-surface min-w-0 space-y-3 p-4 sm:p-6" aria-labelledby="profile-addresses">
        <h2 id="profile-addresses" className="text-lg font-bold">Saved addresses</h2>
        {!addresses.length && <p className="rounded-lg bg-[var(--color-page)] p-3 text-sm text-[var(--color-text-muted)]">No saved addresses yet. Add one to use at checkout.</p>}
        {addresses.map(address => (
          <article key={address.id} className={`space-y-2 rounded-[var(--radius-md)] border p-4 text-sm ${address.isDefault ? 'border-[var(--color-primary)]' : 'border-[var(--color-border)]'}`}>
            <div className="flex flex-wrap items-center justify-between gap-2">
              <h3 className="break-words font-bold">{address.label || 'Delivery address'}</h3>
              {address.isDefault && <span className="rounded-full bg-[var(--color-primary-soft)] px-2.5 py-1 text-xs font-semibold text-[var(--color-primary-strong)]">Default address</span>}
            </div>
            <address className="space-y-1 break-words not-italic text-[var(--color-text-muted)]">
              <p>{address.addressLine1}</p>
              {address.addressLine2 && <p>{address.addressLine2}</p>}
              <p>{[[address.city, address.state].filter(Boolean).join(', '), address.postalCode].filter(Boolean).join(' ')}</p>
            </address>
            {editing?.id === address.id ? (
              <EditAddressInline address={editing} onSaved={updated => addressSaved(updated, 'Address updated.')} onCancel={() => setEditing(null)} />
            ) : (
              <div className="flex flex-wrap gap-2">
                <button type="button" className="rounded-full border border-[var(--color-border)] px-3 py-2 font-semibold text-[var(--color-primary)] hover:border-[var(--color-primary)] disabled:opacity-50" disabled={deleting || !!editing} onClick={() => { setAddressNotice(undefined); setEditing(address) }}>Edit</button>
                <button type="button" className="rounded-full px-3 py-2 font-semibold text-[var(--color-error)] hover:underline disabled:opacity-50" disabled={deleting || !!editing} onClick={() => deleteAddress(address)}>Remove</button>
              </div>
            )}
          </article>
        ))}
        {!editing && !deleting && (
          <AddAddressInline
            firstAddress={!addresses.length}
            customerName={user.username}
            customerEmail={user.email}
            onAdded={address => addressSaved(address, 'Address saved.')}
          />
        )}
        {deleting && <p role="status" className="text-sm text-[var(--color-text-muted)]">Removing address…</p>}
        {addressNotice && <p role={addressNotice.error ? 'alert' : 'status'} className={`rounded-lg bg-[var(--color-page)] p-3 text-sm ${addressNotice.error ? 'text-[var(--color-error)]' : 'text-[var(--color-primary)]'}`}>{addressNotice.text}</p>}
      </section>
    </div>
  )
}
