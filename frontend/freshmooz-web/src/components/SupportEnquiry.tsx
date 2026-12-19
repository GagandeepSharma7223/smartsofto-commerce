'use client'

import { useEffect, useRef, useState, type FormEvent } from 'react'
import { normalizeDeliveryPhone } from '@/lib/delivery-phone'
import { support, type Contact } from '@/lib/support'

export default function SupportEnquiry({ bulk = false }: { bulk?: boolean }) {
  const [contact, setContact] = useState<Contact>()
  const [result, setResult] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const request = useRef<{ value: string; id: string } | null>(null)
  const submitting = useRef(false)
  useEffect(() => {
    if (bulk) return
    let active = true
    support<Contact>('/contact', undefined, true).then(c => { if (active) setContact(c) }).catch(() => undefined)
    return () => { active = false }
  }, [bulk])

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (submitting.current) return
    const form = new FormData(event.currentTarget)
    const field = (key: string) => String(form.get(key) ?? '').trim()
    const phone = normalizeDeliveryPhone(field('phone'))
    if (bulk && !phone) { setError('Enter a valid Indian contact mobile.'); return }
    const input = { email: field('email'), category: bulk ? 12 : Number(form.get('category')),
      bulk: bulk ? { contact: field('contact'), business: field('business'), phone, quantities: field('quantities'), location: field('location') } : undefined,
      description: String(form.get('description')).trim(), website: String(form.get('website') ?? '') }
    const value = JSON.stringify(input)
    if (request.current?.value !== value) request.current = { value, id: crypto.randomUUID() }
    submitting.current = true
    setBusy(true); setError('')
    try {
      const response = await support<{ reference: string }>('/enquiries', { ...input, requestId: request.current.id }, true)
      setResult(response ? 'Enquiry received. Your reference is ' + response.reference + '.' : 'Enquiry received.')
    } catch (e) { setError((e as Error).message) }
    finally { setBusy(false); submitting.current = false }
  }

  return <>
    {contact && (contact.email || contact.phone || contact.whatsApp || contact.hours) && <section className="not-prose storefront-surface space-y-2 p-5">
      <h2 className="text-lg font-bold">Contact options</h2>
      {contact.email && <p><a className="underline" href={'mailto:' + contact.email}>{contact.email}</a></p>}
      {contact.phone && <p>Phone {contact.phone}</p>}{contact.whatsApp && <p>WhatsApp {contact.whatsApp}</p>}{contact.hours && <p>{contact.hours}</p>}
    </section>}
    {contact?.grievanceName && contact.grievanceDesignation && (contact.grievanceEmail || contact.grievancePhone) &&
      <section className="not-prose storefront-surface space-y-2 p-5">
        <h2 className="text-lg font-bold">Grievance officer</h2><p>{contact.grievanceName}, {contact.grievanceDesignation}</p>
        {contact.grievanceEmail && <a className="underline" href={'mailto:' + contact.grievanceEmail}>{contact.grievanceEmail}</a>}
        {contact.grievancePhone && <p>{contact.grievancePhone}</p>}
      </section>}
    <section className="not-prose storefront-surface space-y-4 p-5" id="enquiry">
      <h2 className="text-xl font-bold">Send an enquiry without signing in</h2>
      {result ? <p role="status">{result}</p> : <form className="grid gap-4" onSubmit={submit}>
        <label className="grid gap-1">Email<input className="storefront-input" name="email" type="email" autoComplete="email" required maxLength={254} /></label>
        {bulk ? <div className="grid gap-4 sm:grid-cols-2">
          <label className="grid gap-1">Contact person<input className="storefront-input" name="contact" autoComplete="name" maxLength={160} required /></label>
          <label className="grid gap-1">Business or organisation (optional)<input className="storefront-input" name="business" autoComplete="organization" maxLength={160} /></label>
          <label className="grid gap-1">Contact mobile<input className="storefront-input" type="tel" name="phone" autoComplete="tel" required maxLength={32} /></label>
          <label className="grid gap-1">Estimated quantities<input className="storefront-input" name="quantities" maxLength={160} required /></label>
          <label className="grid gap-1 sm:col-span-2">Delivery area and PIN<input className="storefront-input" name="location" maxLength={160} required /></label>
        </div> : <label className="grid gap-1">Topic<select className="storefront-input" name="category"><option value="0">General enquiries</option><option value="9">Account and login</option></select></label>}
        <label className="grid gap-1">{bulk ? 'Products and any additional requirements' : 'Message'}<textarea className="storefront-input min-h-28" name="description" required minLength={3} maxLength={bulk ? 3000 : 4000} /></label>
        <div className="hidden" aria-hidden="true"><input name="website" tabIndex={-1} autoComplete="off" /></div>
        <p className="text-sm text-[var(--color-text-muted)]">Keep passwords, OTPs and payment details out of your message.</p>
        {error && <p role="alert">{error}</p>}
        <button className="storefront-button-primary justify-self-start" disabled={busy}>{busy ? 'Sending…' : 'Send enquiry'}</button>
      </form>}
    </section>
  </>
}
