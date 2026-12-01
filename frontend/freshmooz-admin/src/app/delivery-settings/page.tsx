"use client"

import { useEffect, useState, type FormEvent } from 'react'
import { apiAdminDeliveryPins } from '@/lib/api'
import { getToken, useClientUser } from '@/lib/auth'

export default function DeliverySettingsPage() {
  const user = useClientUser()
  const isAdmin = user?.role?.toLowerCase() === 'admin'
  const [value, setValue] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const [saved, setSaved] = useState(false)
  const [retry, setRetry] = useState(0)

  useEffect(() => {
    const token = getToken()
    if (!isAdmin || !token) return
    let active = true
    setValue(null)
    setError('')
    apiAdminDeliveryPins(token).then(result => {
      if (active) setValue(result.pinCodes.join('\n'))
    }).catch(() => {
      if (active) setError('Could not load delivery PIN codes.')
    })
    return () => { active = false }
  }, [isAdmin, user?.id, retry])

  const save = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const token = getToken()
    if (!token || value === null || saving) return
    const pinCodes = value.split(/[\s,]+/).filter(Boolean)
    setSaved(false)
    if (pinCodes.some(pin => !/^[0-9]{6}$/.test(pin))) {
      setError('Enter six-digit PIN codes, one per line or separated by commas.')
      return
    }
    setSaving(true)
    setError('')
    try {
      const result = await apiAdminDeliveryPins(token, pinCodes)
      setValue(result.pinCodes.join('\n'))
      setSaved(true)
    } catch {
      setError('Could not save delivery PIN codes. Please try again.')
    } finally {
      setSaving(false)
    }
  }

  return (
    <div className="landing">
      <main className="mx-auto max-w-3xl px-4 py-8">
        <h1 className="mb-5 text-2xl font-bold">Delivery Settings</h1>
        {user === undefined ? <p role="status">Loading…</p> : !isAdmin ? <p>Admin access is required.</p> : (
          <form className="space-y-4 rounded-xl border border-slate-200 bg-white p-4" onSubmit={save}>
            <div>
              <label htmlFor="delivery-pins" className="block font-semibold">Serviceable delivery PIN codes</label>
              <p id="delivery-pins-help" className="my-2 text-sm text-slate-600">Enter one six-digit PIN code per line or separate them with commas. An empty list disables customer delivery.</p>
              <textarea id="delivery-pins" aria-describedby="delivery-pins-help" className="w-full rounded-md border px-3 py-2"
                rows={8} value={value ?? ''} disabled={value === null || saving} onChange={event => { setValue(event.target.value); setSaved(false); setError('') }} />
            </div>
            {value === null && !error && <p role="status">Loading delivery PIN codes…</p>}
            {error && <p role="alert" className="text-sm text-red-700">{error}</p>}
            {saved && <p role="status" className="text-sm text-green-700">Delivery PIN codes saved.</p>}
            {value === null && error ? (
              <button type="button" className="underline" onClick={() => setRetry(attempt => attempt + 1)}>Try again</button>
            ) : (
              <button type="submit" className="rounded-md bg-[#6FAF3D] px-4 py-2 text-white disabled:opacity-50" disabled={saving || value === null}>{saving ? 'Saving…' : 'Save PIN codes'}</button>
            )}
          </form>
        )}
      </main>
    </div>
  )
}
