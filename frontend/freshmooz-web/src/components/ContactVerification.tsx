"use client"

import { useEffect, useId, useState } from 'react'
import { confirmContactCode, getContactVerification, requestContactCode,
  type ContactChallenge, type ContactChannel, type ContactStatus, type VerificationStatus } from '@/lib/api'
import { getToken } from '@/lib/auth'
import { FieldError, requiredField, useFieldValidation } from '@/components/FieldValidation'

const channelLabels = { email: 'Account email', mobile: 'Account mobile' }
const codeError = (value: string) => /^\d{6}$/.test(value) ? undefined : 'Enter the six-digit verification code.'
const currentPasswordError = requiredField('Enter your current password.')

function mobileError(value: string) {
  const number = value.replace(/[\s()-]/g, '')
  if (value.length > 32 || !/^(?:\+91|91|0)?[6-9]\d{9}$/.test(number)) return 'Enter a valid Indian mobile number.'
}

export function useContactVerification(userId?: string) {
  const [result, setResult] = useState<{ userId: string; status?: VerificationStatus; error?: string }>()
  const [retry, setRetry] = useState(0)
  useEffect(() => {
    if (!userId) return
    const token = getToken()
    if (!token) return
    const controller = new AbortController()
    getContactVerification(token, controller.signal)
      .then(status => { if (!controller.signal.aborted) setResult({ userId, status }) })
      .catch(() => {
        if (!controller.signal.aborted) setResult({ userId, error: 'Could not load contact verification.' })
      })
    return () => controller.abort()
  }, [userId, retry])
  const current = result?.userId === userId ? result : undefined
  return {
    status: current?.status,
    error: current?.error,
    reload: () => { setResult(undefined); setRetry(value => value + 1) },
    update: (status: VerificationStatus) => { if (userId) setResult({ userId, status }) },
  }
}

export default function ContactVerification({ status, channels, onVerified, allowChanges = false, standalone = false }: {
  status: VerificationStatus
  channels: ContactChannel[]
  onVerified: (status: VerificationStatus) => void
  allowChanges?: boolean
  standalone?: boolean
}) {
  return (
    <section aria-label="Account contact verification" className={standalone ? 'space-y-3' : 'storefront-surface space-y-3 p-4 sm:p-5'}>
      {!standalone && <h2 className="text-lg font-bold">Account verification</h2>}
      {channels.map(channel => <VerificationField key={channel} channel={channel} contact={status[channel]}
        allowChanges={allowChanges} onVerified={onVerified} />)}
    </section>
  )
}

function VerificationField({ channel, contact, allowChanges, onVerified }: {
  channel: ContactChannel
  contact: ContactStatus
  allowChanges: boolean
  onVerified: (status: VerificationStatus) => void
}) {
  const id = useId()
  const validation = useFieldValidation()
  const [editing, setEditing] = useState(false)
  const [destination, setDestination] = useState('')
  const [password, setPassword] = useState('')
  const [challenge, setChallenge] = useState<ContactChallenge | undefined>(() => contact.challenge ?? undefined)
  const [code, setCode] = useState('')
  const [resendAt, setResendAt] = useState(() => contact.challenge ? Date.now() + contact.challenge.resendAfterSeconds * 1000 : 0)
  const [seconds, setSeconds] = useState(contact.challenge?.resendAfterSeconds ?? 0)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const needsDestination = channel === 'mobile' || editing || !contact.destination
  const needsPassword = !!contact.destination && (editing || (channel === 'mobile' && !contact.verifiedAtUtc))
  const destinationError = channel === 'mobile' ? mobileError : (value: string) =>
    value.trim().includes('@') && value.trim().length <= 256 ? undefined : 'Enter a valid email address.'

  useEffect(() => {
    if (!resendAt) return
    const tick = () => setSeconds(Math.max(0, Math.ceil((resendAt - Date.now()) / 1000)))
    tick()
    const timer = window.setInterval(tick, 1000)
    return () => window.clearInterval(timer)
  }, [resendAt])

  async function send() {
    if (busy || seconds > 0) return
    if (!validation.validate({
      [`${id}-destination`]: needsDestination ? destinationError(destination) : undefined,
      [`${id}-password`]: needsPassword ? currentPasswordError(password) : undefined,
    })) return
    const token = getToken()
    if (!token) { setError('Sign in again to verify your contact.'); return }
    setBusy(true)
    setError('')
    try {
      const result = await requestContactCode(token, channel, needsDestination ? destination.trim() : undefined, password || undefined)
      setChallenge(result)
      setCode('')
      setSeconds(result.resendAfterSeconds)
      setResendAt(Date.now() + result.resendAfterSeconds * 1000)
    } catch (error) {
      setError(error instanceof Error ? error.message : 'Could not send your code.')
    } finally {
      setBusy(false)
    }
  }

  async function confirm() {
    if (!challenge || busy || !validation.validate({ [`${id}-code`]: codeError(code) })) return
    const token = getToken()
    if (!token) { setError('Sign in again to verify your contact.'); return }
    setBusy(true)
    setError('')
    try {
      const status = await confirmContactCode(token, challenge.id, code)
      setChallenge(undefined)
      setEditing(false)
      setCode('')
      setDestination('')
      setPassword('')
      onVerified(status)
    } catch (error) {
      setError(error instanceof Error ? error.message : 'Could not verify your code.')
    } finally {
      setBusy(false)
    }
  }

  const showControls = contact.available && (!contact.verifiedAtUtc || editing)
  return (
    <div className="space-y-3 rounded-xl border border-[var(--color-border)] bg-[var(--color-page)] p-3 text-sm">
      <div className="flex flex-wrap items-start justify-between gap-2">
        <div>
          <h3 className="font-bold text-[var(--color-primary-strong)]">{channelLabels[channel]}</h3>
          {contact.destination && <p className="break-all text-[var(--color-text-muted)]">{contact.destination}</p>}
        </div>
        <span role="status" className="rounded-full bg-[var(--color-primary-soft)] px-2.5 py-1 text-xs font-semibold text-[var(--color-primary-strong)]">
          {contact.verifiedAtUtc ? 'Verified' : contact.required ? 'Verification required' : 'Not verified'}
        </span>
      </div>
      {!contact.available && !contact.verifiedAtUtc && <p className="text-[var(--color-text-muted)]">Verification is currently unavailable.</p>}
      {contact.available && contact.destination && allowChanges && !editing && !challenge && (
        <button type="button" className="font-semibold text-[var(--color-primary)] underline" onClick={() => setEditing(true)}>Change {channel}</button>
      )}
      {showControls && <>
        {needsDestination && (
          <div className="space-y-1">
            <label htmlFor={`${id}-destination`} className="block font-medium">{channel === 'email' ? 'Email address' : 'Indian mobile number'}</label>
            <input {...validation.field(`${id}-destination`, destinationError)} className="storefront-input !py-2" type={channel === 'email' ? 'email' : 'tel'}
              autoComplete={channel === 'email' ? 'email' : 'tel'} value={destination} disabled={busy || !!challenge} onChange={event => setDestination(event.target.value)} />
            <FieldError id={`${id}-destination`} message={validation.errors[`${id}-destination`]} />
          </div>
        )}
        {needsPassword && (
          <div className="space-y-1">
            <label htmlFor={`${id}-password`} className="block font-medium">Current password</label>
            <input {...validation.field(`${id}-password`, currentPasswordError)} className="storefront-input !py-2" type="password" autoComplete="current-password"
              value={password} disabled={busy || !!challenge} onChange={event => setPassword(event.target.value)} />
            <FieldError id={`${id}-password`} message={validation.errors[`${id}-password`]} />
          </div>
        )}
        {challenge && (
          <div className="space-y-1">
            <label htmlFor={`${id}-code`} className="block font-medium">Six-digit code</label>
            <input {...validation.field(`${id}-code`, codeError)} className="storefront-input !py-2" inputMode="numeric" autoComplete="one-time-code"
              maxLength={6} value={code} disabled={busy} onChange={event => setCode(event.target.value.replace(/[^0-9]/g, ''))}
              onKeyDown={event => { if (event.key === 'Enter') { event.preventDefault(); void confirm() } }} />
            <FieldError id={`${id}-code`} message={validation.errors[`${id}-code`]} />
          </div>
        )}
        {error && <p role="alert" className="text-[var(--color-error)]">{error}</p>}
        <div className="flex flex-wrap items-center gap-2">
          {challenge && <button type="button" onClick={confirm} disabled={busy}
            className="storefront-button-primary !min-h-10 !px-3 !py-2 disabled:opacity-60">Verify code</button>}
          <button type="button" onClick={send} disabled={busy || seconds > 0}
            className="storefront-button-secondary !min-h-10 !px-3 !py-2 disabled:opacity-60">
            {seconds > 0 ? `Resend in ${seconds}s` : challenge ? 'Resend code' : 'Send code'}
          </button>
          {(editing || challenge) && <button type="button" disabled={busy} className="px-2 font-semibold underline" onClick={() => {
            setChallenge(undefined); setCode(''); setEditing(false); setPassword(''); setDestination(''); setError(''); validation.clear()
          }}>Cancel</button>}
        </div>
      </>}
    </div>
  )
}
