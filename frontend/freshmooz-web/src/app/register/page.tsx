'use client'

import Link from 'next/link'
import { AuthError, AuthInput, AuthPassword, newPasswordError, passwordHelp, useCheckoutReturn } from '@/components/CustomerAuthLayout'
import { confirmPasswordError, emailError, requiredField, useFieldValidation } from '@/components/FieldValidation'
import Layout from '@/components/CustomerAuthLayout'
import { Suspense, useEffect, useState, type FormEvent } from 'react'
import ContactVerification, { useContactVerification } from '@/components/ContactVerification'
import { apiRegister } from '@/lib/api'
import { saveAuth } from '@/lib/auth'

const firstNameError = requiredField('Please enter your first name.')

function Register() {
  const { destination, suffix } = useCheckoutReturn()
  const validation = useFieldValidation()
  const [form, setForm] = useState({ email: '', password: '', firstName: '', lastName: '' })
  const [confirmation, setConfirmation] = useState('')
  const confirmError = (value: string) => confirmPasswordError(value, form.password)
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
    if (busy || !validation.validate({
      'register-first': firstNameError(form.firstName),
      'register-email': emailError(form.email),
      'register-password': newPasswordError(form.password),
      'register-confirm-password': confirmError(confirmation),
    })) return
    setBusy(true)
    setError('')
    try {
      const session = await apiRegister({ ...form, confirmPassword: confirmation, email: form.email.trim(), firstName: form.firstName.trim(), lastName: form.lastName.trim() })
      saveAuth(session.token, session.user)
      setRegisteredId(session.user.id)
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Registration failed.')
    } finally {
      setBusy(false)
    }
  }

  if (registeredId) return <Layout title={emailStatus?.required && !emailStatus.verifiedAtUtc ? 'Verify your email' : 'Account created'}>
    {verification.status && emailStatus?.required && !emailStatus.verifiedAtUtc ? (
      <ContactVerification status={verification.status} channels={['email']} onVerified={verification.update} allowChanges standalone />
    ) : verification.error ? <>
      <AuthError message={verification.error} />
      <button type="button" onClick={verification.reload} className="storefront-button-secondary">Try again</button>
      <Link href={destination} className="ml-3 underline">Continue</Link>
    </> : <p role="status">Checking account verification…</p>}
  </Layout>

  return <Layout title="Create an account" description="Use your email address to sign in.">
    {error && <AuthError message={error} />}
    <form method="post" onSubmit={submit} noValidate>
      <fieldset disabled={busy} className="space-y-4">
        <div className="grid gap-3 sm:grid-cols-2">
          <AuthInput {...validation.field('register-first', firstNameError)} error={validation.errors['register-first']} name="firstName" label="First name" autoComplete="given-name" required value={form.firstName} onChange={e => setForm({ ...form, firstName: e.target.value })} />
          <AuthInput id="register-last" name="lastName" label="Last name (optional)" autoComplete="family-name" value={form.lastName} onChange={e => setForm({ ...form, lastName: e.target.value })} />
        </div>
        <AuthInput {...validation.field('register-email', emailError)} error={validation.errors['register-email']} name="email" label="Email address" type="email" autoComplete="email" required value={form.email} onChange={e => setForm({ ...form, email: e.target.value })} />
        <AuthPassword {...validation.field('register-password', newPasswordError, 'register-password-help')} error={validation.errors['register-password']} name="password" label="Password" autoComplete="new-password" required minLength={6} value={form.password} onChange={e => {
          setForm({ ...form, password: e.target.value })
          validation.recheck('register-confirm-password', confirmPasswordError(confirmation, e.target.value))
        }} />
        <p id="register-password-help" className="text-sm text-[var(--color-text-muted)]">{passwordHelp}</p>
        <AuthPassword {...validation.field('register-confirm-password', confirmError)} error={validation.errors['register-confirm-password']} name="confirmPassword" label="Confirm password" autoComplete="new-password" required value={confirmation} onChange={e => setConfirmation(e.target.value)} />
        <button className="storefront-button-primary w-full">{busy ? 'Creating account…' : 'Create account'}</button>
      </fieldset>
    </form>
    <p className="text-sm">Already have an account? <Link href={'/login' + suffix} className="font-semibold underline">Sign in</Link></p>
  </Layout>
}

export default function RegisterPage() {
  return <Suspense fallback={<Layout title="Create an account"><p role="status">Loading…</p></Layout>}><Register /></Suspense>
}
