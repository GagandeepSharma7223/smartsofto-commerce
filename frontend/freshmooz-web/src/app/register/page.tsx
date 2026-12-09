'use client'

import Link from 'next/link'
import { AuthError, AuthInput, AuthPassword, useCheckoutReturn } from '@/components/CustomerAuthLayout'
import Layout from '@/components/CustomerAuthLayout'
import { Suspense, useEffect, useState, type FormEvent } from 'react'
import ContactVerification, { useContactVerification } from '@/components/ContactVerification'
import { apiRegister } from '@/lib/api'
import { saveAuth } from '@/lib/auth'

function Register() {
  const { destination, suffix } = useCheckoutReturn()
  const [form, setForm] = useState({ email: '', password: '', firstName: '', lastName: '' })
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [registeredId, setRegisteredId] = useState<string>()
  const verification = useContactVerification(registeredId)
  const emailStatus = verification.status?.email

  useEffect(() => {
    if (emailStatus && (!emailStatus.required || emailStatus.verifiedAtUtc)) window.location.assign(destination)
  }, [destination, emailStatus])

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (busy) return
    setBusy(true)
    setError('')
    try {
      const session = await apiRegister({ ...form, email: form.email.trim() })
      saveAuth(session.token, session.user)
      setRegisteredId(session.user.id)
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Registration failed.')
    } finally {
      setBusy(false)
    }
  }

  if (registeredId) return <Layout title="Account created">
    {verification.status && emailStatus?.required && !emailStatus.verifiedAtUtc ? (
      <ContactVerification status={verification.status} channels={['email']} onVerified={verification.update} allowChanges />
    ) : verification.error ? <>
      <AuthError message={verification.error} />
      <button type="button" onClick={verification.reload} className="storefront-button-secondary">Try again</button>
      <Link href={destination} className="ml-3 underline">Continue</Link>
    </> : <p role="status">Checking account verification…</p>}
  </Layout>

  return <Layout title="Create an account" description="Use your email address to sign in.">
    {error && <AuthError message={error} />}
    <form onSubmit={submit}>
      <fieldset disabled={busy} className="space-y-4">
        <div className="grid gap-3 sm:grid-cols-2">
          <AuthInput id="register-first" label="First name" autoComplete="given-name" value={form.firstName} onChange={e => setForm({ ...form, firstName: e.target.value })} />
          <AuthInput id="register-last" label="Last name" autoComplete="family-name" value={form.lastName} onChange={e => setForm({ ...form, lastName: e.target.value })} />
        </div>
        <AuthInput id="register-email" label="Email address" type="email" autoComplete="email" required value={form.email} onChange={e => setForm({ ...form, email: e.target.value })} />
        <AuthPassword id="register-password" label="Password" autoComplete="new-password" required minLength={6} value={form.password} onChange={e => setForm({ ...form, password: e.target.value })} />
        <button className="storefront-button-primary w-full">{busy ? 'Creating account…' : 'Create account'}</button>
      </fieldset>
    </form>
    <p className="text-sm">Already have an account? <Link href={'/login' + suffix} className="font-semibold underline">Sign in</Link></p>
  </Layout>
}

export default function RegisterPage() {
  return <Suspense fallback={<Layout title="Create an account"><p role="status">Loading…</p></Layout>}><Register /></Suspense>
}
