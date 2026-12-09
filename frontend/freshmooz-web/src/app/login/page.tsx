'use client'

import Link from 'next/link'
import { AuthError, AuthInput, AuthPassword, useCheckoutReturn } from '@/components/CustomerAuthLayout'
import Layout from '@/components/CustomerAuthLayout'
import { Suspense, useState, type FormEvent } from 'react'
import { apiLogin } from '@/lib/api'
import { saveAuth } from '@/lib/auth'

function SignIn() {
  const { destination, suffix } = useCheckoutReturn()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (busy) return
    setBusy(true)
    setError('')
    try {
      const session = await apiLogin(email.trim(), password)
      saveAuth(session.token, session.user)
      window.location.assign(destination)
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Sign in failed.')
      setBusy(false)
    }
  }

  return <Layout title="Sign in" description="Use the email address on your FreshMooz account.">
    {error && <AuthError message={error} />}
    <form onSubmit={submit}>
      <fieldset disabled={busy} className="space-y-4">
        <AuthInput id="login-email" label="Email address" type="email" autoComplete="username" required value={email} onChange={e => setEmail(e.target.value)} />
        <AuthPassword id="login-password" label="Password" autoComplete="current-password" required value={password} onChange={e => setPassword(e.target.value)} />
        <button className="storefront-button-primary w-full">{busy ? 'Signing in…' : 'Sign in'}</button>
      </fieldset>
    </form>
    <Link className="text-sm font-semibold underline" href={'/forgot-password' + suffix}>Forgot your password?</Link>
    <p className="text-sm">New to FreshMooz? <Link className="font-semibold underline" href={'/register' + suffix}>Create an account</Link></p>
  </Layout>
}

export default function LoginPage() {
  return <Suspense fallback={<Layout title="Sign in"><p role="status">Loading…</p></Layout>}><SignIn /></Suspense>
}
