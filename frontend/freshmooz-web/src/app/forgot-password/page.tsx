'use client'

import Link from 'next/link'
import { AuthError, AuthInput, useCheckoutReturn } from '@/components/CustomerAuthLayout'
import Layout from '@/components/CustomerAuthLayout'
import { Suspense, useState, type FormEvent } from 'react'
import { apiForgotPassword } from '@/lib/api'

function ForgotPasswordForm() {
  const { suffix } = useCheckoutReturn()
  const [email, setEmail] = useState('')
  const [error, setError] = useState('')
  const [status, setStatus] = useState<'idle' | 'sending' | 'sent'>('idle')

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (status !== 'idle') return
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

  return <Layout title={status === 'sent' ? 'Check your inbox' : 'Forgot your password?'}>
    {error && <AuthError message={error} />}
    {status === 'sent' ? <p role="status">If the account exists, a reset link has been sent.</p> : (
      <form onSubmit={submit}>
        <fieldset disabled={status === 'sending'} className="space-y-4">
          <AuthInput id="recovery-email" label="Email address" type="email" autoComplete="email" required value={email} onChange={e => setEmail(e.target.value)} />
          <button className="storefront-button-primary w-full">{status === 'sending' ? 'Sending…' : 'Send reset link'}</button>
        </fieldset>
      </form>
    )}
    <Link href={'/login' + suffix} className="text-sm font-semibold underline">Back to sign in</Link>
  </Layout>
}

export default function ForgotPasswordPage() {
  return <Suspense fallback={<Layout title="Forgot your password?"><p role="status">Loading…</p></Layout>}>
    <ForgotPasswordForm />
  </Suspense>
}
