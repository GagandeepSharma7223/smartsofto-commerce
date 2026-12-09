'use client'

import Link from 'next/link'
import { AuthError, AuthInput, AuthPassword, newPasswordError, passwordHelp } from '@/components/CustomerAuthLayout'
import { useFieldValidation } from '@/components/FieldValidation'
import Layout from '@/components/CustomerAuthLayout'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { apiResetPassword, apiValidateReset, InvalidResetLinkError } from '@/lib/api'

export default function ResetPasswordPage() {
  const validation = useFieldValidation()
  const link = useRef<{ email: string; token: string } | null>(null)
  const loaded = useRef(false)
  const [status, setStatus] = useState<'checking' | 'valid' | 'invalid' | 'unavailable' | 'complete'>('checking')
  const [retry, setRetry] = useState(0)
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [repeat, setRepeat] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const confirmError = (value: string, expected = password) => !value ? 'Confirm your new password.' : value !== expected ? 'Passwords do not match.' : undefined

  useEffect(() => {
    if (!loaded.current) {
      loaded.current = true
      const { hash, search, pathname } = window.location
      const params = new URLSearchParams(hash ? hash.slice(1) : search)
      const email = params.get('email')
      const token = params.get('token')
      if (email && token) link.current = { email, token }
      if (search || hash) window.history.replaceState(null, '', pathname)
    }
    if (!link.current) {
      setStatus('invalid')
      return
    }
    const controller = new AbortController()
    apiValidateReset(link.current, controller.signal).then(result => {
      if (controller.signal.aborted) return
      setEmail(result.email)
      setStatus('valid')
    }).catch(err => {
      if (controller.signal.aborted) return
      if (err instanceof InvalidResetLinkError) {
        link.current = null
        setStatus('invalid')
      } else {
        setError(err instanceof Error ? err.message : 'Could not check the link.')
        setStatus('unavailable')
      }
    })
    return () => controller.abort()
  }, [retry])

  function finish(result: 'complete' | 'invalid') {
    link.current = null
    setPassword('')
    setRepeat('')
    setEmail('')
    setStatus(result)
  }

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (busy || status !== 'valid' || !link.current) return
    if (!validation.validate({ 'reset-password': newPasswordError(password), 'confirm-password': confirmError(repeat) })) return
    setError('')
    setBusy(true)
    try {
      await apiResetPassword({ ...link.current, newPassword: password })
      finish('complete')
    } catch (err) {
      if (err instanceof InvalidResetLinkError) finish('invalid')
      else setError(err instanceof Error ? err.message : 'Could not reset your password.')
    } finally {
      setBusy(false)
    }
  }

  const signIn = <Link href="/login" className="text-sm font-semibold underline">Back to sign in</Link>
  if (status === 'checking') return <Layout title="Reset password"><p role="status">Checking your reset link…</p></Layout>
  if (status === 'invalid') return <Layout title="Reset link expired or invalid"
    description="This link may have expired or already been used. Request a new link to reset your password.">
    <Link className="storefront-button-primary w-full" href="/forgot-password">Request a new link</Link>{signIn}
  </Layout>
  if (status === 'unavailable') return <Layout title="Could not check the link">
    <AuthError message={error} />
    <button className="storefront-button-secondary" type="button" onClick={() => { setStatus('checking'); setRetry(retry + 1) }}>Try again</button>
    <div>{signIn}</div>
  </Layout>
  if (status === 'complete') return <Layout title="Password updated">
    <p role="status">You can now sign in with your new password.</p>
    <Link className="storefront-button-primary w-full" href="/login">Sign in</Link>
  </Layout>

  return <Layout title="Choose a new password">
    {error && <AuthError message={error} />}
    <form method="post" onSubmit={submit} noValidate>
      <fieldset disabled={busy} className="space-y-4">
        <AuthInput id="reset-email" name="email" label="Account email" type="email" autoComplete="username" readOnly value={email} />
        <AuthPassword {...validation.field('reset-password', newPasswordError, 'reset-password-help')} error={validation.errors['reset-password']} name="newPassword" label="New password" autoComplete="new-password" minLength={6} required value={password} onChange={e => {
          setPassword(e.target.value)
          validation.recheck('confirm-password', confirmError(repeat, e.target.value))
        }} />
        <p id="reset-password-help" className="text-sm text-[var(--color-text-muted)]">{passwordHelp}</p>
        <AuthPassword {...validation.field('confirm-password', confirmError)} error={validation.errors['confirm-password']} name="confirmPassword" label="Confirm password" autoComplete="new-password" minLength={6} required value={repeat} onChange={e => setRepeat(e.target.value)} />
        <button className="storefront-button-primary w-full">{busy ? 'Saving…' : 'Reset password'}</button>
      </fieldset>
    </form>
    {signIn}
  </Layout>
}
