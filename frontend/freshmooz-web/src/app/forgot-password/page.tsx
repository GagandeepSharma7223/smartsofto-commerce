'use client'

import Link from 'next/link'
import { AuthError, AuthInput, useCheckoutReturn } from '@/components/CustomerAuthLayout'
import Layout from '@/components/CustomerAuthLayout'
import { Suspense, useState, type FormEvent } from 'react'
import { apiForgotPassword } from '@/lib/api'
import { emailError, useFieldValidation } from '@/components/FieldValidation'

function ForgotPasswordForm() {
  const { suffix } = useCheckoutReturn()
  const validation = useFieldValidation()
  const [email, setEmail] = useState('')
  const [error, setError] = useState('')
  const [status, setStatus] = useState<'idle' | 'sending' | 'sent'>('idle')

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (status !== 'idle' || !validation.validate({ 'recovery-email': emailError(email) })) return
    setStatus('sending')
    setError('')
    try {
      await apiForgotPassword(email.trim())
      setStatus('sent')
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Could not request a reset link.')
      setStatus('idle')
    }
  }

  if (status === 'sent') return <Layout title="Check Your Inbox">
    <div role="status" className="space-y-2 rounded-xl bg-[var(--color-primary-soft)] p-4 text-sm">
      <p>If the account exists, a reset link has been sent.</p>
      <p>Check your spam or junk folder if you don’t see it.</p>
    </div>
    <Link href={'/login' + suffix} className="storefront-button-secondary w-full">Back to sign in</Link>
  </Layout>

  return <Layout title="Forgot your password?" description="Enter the email address you use to sign in.">
    {error && <AuthError message={error} />}
      <form method="post" onSubmit={submit} noValidate>
        <fieldset disabled={status === 'sending'} className="space-y-4">
          <AuthInput {...validation.field('recovery-email', emailError)} error={validation.errors['recovery-email']} name="email" label="Email address" type="email" autoComplete="email" required value={email} onChange={e => setEmail(e.target.value)} />
          <button className="storefront-button-primary w-full">{status === 'sending' ? 'Sending…' : 'Send reset link'}</button>
        </fieldset>
      </form>
    <Link href={'/login' + suffix} className="text-sm font-semibold underline">Back to sign in</Link>
  </Layout>
}

export default function ForgotPasswordPage() {
  return <Suspense fallback={<Layout title="Forgot your password?"><p role="status">Loading…</p></Layout>}>
    <ForgotPasswordForm />
  </Suspense>
}
