'use client'

import Link from 'next/link'
import { useRouter, useSearchParams } from 'next/navigation'
import { AuthError, AuthInput, AuthPassword, passwordRequired, useCheckoutReturn } from '@/components/CustomerAuthLayout'
import { emailError, useFieldValidation } from '@/components/FieldValidation'
import Layout from '@/components/CustomerAuthLayout'
import { Suspense, useState, type FormEvent } from 'react'
import { apiLogin } from '@/lib/api'
import { saveAuth } from '@/lib/auth'

function SignIn() {
  const { destination, suffix } = useCheckoutReturn()
  const router = useRouter()
  const search = useSearchParams()
  const orderId = search.get('order')
  const support = new URLSearchParams()
  for (const key of ['id', 'orderId', 'new', 'category']) {
    const value = search.get(key)
    if (value && /^\d{1,16}$/.test(value)) support.set(key, value)
  }
  const nextPage = orderId && /^[1-9]\d{0,9}$/.test(orderId)
    ? `/order/${orderId}${search.get('invoice') === '1' ? '#invoice' : ''}`
    : search.get('returnTo') === 'support' ? '/account-support?' + support : destination
  const validation = useFieldValidation()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (busy || !validation.validate({ 'login-email': emailError(email), 'login-password': passwordRequired(password) })) return
    setBusy(true)
    setError('')
    try {
      const session = await apiLogin(email.trim(), password)
      saveAuth(session.token, session.user)
      router.replace(nextPage)
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Sign in failed.')
      setBusy(false)
    }
  }

  return <Layout title="Sign in" description="Use the email address on your FreshMooz account.">
    {error && <AuthError message={error} />}
    <form method="post" onSubmit={submit} noValidate>
      <fieldset disabled={busy} className="space-y-4">
        <AuthInput {...validation.field('login-email', emailError)} error={validation.errors['login-email']} name="email" label="Email address" type="email" autoComplete="username" required value={email} onChange={e => setEmail(e.target.value)} />
        <AuthPassword {...validation.field('login-password', passwordRequired)} error={validation.errors['login-password']} name="password" label="Password" autoComplete="current-password" required value={password} onChange={e => setPassword(e.target.value)} />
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
