'use client'

import { useState } from 'react'
import { apiAdminUpdateOrderStatus, apiHandover, type Assignment } from '@/lib/api'
import { nextFulfillmentAction } from '@/lib/order-fulfillment'

export default function OrderFulfillmentAction({ id, status, onUpdated }: {
  id: number
  status: string
  onUpdated: () => Promise<void>
}) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [method, setMethod] = useState('Self')
  const [history, setHistory] = useState<Assignment[] | null>(null)
  const dispatch = status === 'Preparing'
  const editing = dispatch || (status === 'OutForDelivery' && history !== null)
  const action = nextFulfillmentAction(status)
  if (!action && status !== 'Delivered') return null

  async function advance(form: HTMLFormElement) {
    setBusy(true)
    setError('')
    try {
      if (editing) {
        const fields = Object.fromEntries(new FormData(form))
        await apiHandover(id, { ...fields, method, requestId: crypto.randomUUID(),
          previousId: dispatch ? null : history?.[0]?.id ?? 0,
          actualCost: fields.actualCost ? Number(fields.actualCost) : null })
        setHistory(null)
      } else if (action) await apiAdminUpdateOrderStatus(id, action.target)
      await onUpdated()
    } catch (error) {
      setError(error instanceof Error ? error.message : 'Could not update fulfillment.')
    } finally {
      setBusy(false)
    }
  }

  return <div className="space-y-1">
    {(status === 'OutForDelivery' || status === 'Delivered') && <>
      <button type="button" disabled={busy} className="text-sm underline" onClick={async () => {
        if (history) return setHistory(null)
        try { setHistory(await apiHandover(id)) } catch { setError('Cannot read assignment history.') }
      }}>{history ? 'Close history' : status === 'Delivered' ? 'Delivery history' : 'Reassign / history'}</button>
      {history?.map(row => <p key={row.id} className="max-w-60 break-words text-xs">
        {row.method} &middot; {row.actorId} &middot; {new Date(row.createdUtc).toLocaleString()} &middot; Cost {row.actualCost ?? 'unknown'}
        {Object.entries(row.details ?? {}).map(([key, value]) => value && <span className="block" key={key}>{key}: {value}</span>)}
      </p>)}
    </>}
    {action && <form className="grid max-w-60 gap-2 text-sm" onSubmit={e => { e.preventDefault(); void advance(e.currentTarget) }}>
      {editing && <>
        <select aria-label="Delivery method" className="rounded border p-2" value={method} onChange={e => setMethod(e.target.value)}>
          <option value="Self">Self-delivery</option><option value="Staff">Staff delivery</option><option value="ThirdParty">Third-party delivery</option>
        </select>
        {method === 'ThirdParty' && <>
          <input name="provider" required maxLength={100} pattern={'.*\\S.*'} list={`providers-${id}`} placeholder="Provider or other name" />
          <datalist id={`providers-${id}`}><option value="Porter" /><option value="Borzo" /></datalist>
          <input name="booking" maxLength={100} placeholder="Booking reference" />
          <input name="tracking" type="url" pattern="https://.+" maxLength={512} placeholder="HTTPS tracking URL" />
        </>}
        {method !== 'Self' && <>
          <input name="name" required={method === 'Staff'} pattern={'.*\\S.*'} maxLength={100} placeholder={method === 'Staff' ? 'Staff name (required)' : 'Driver name'} />
          <input name="phone" type="tel" pattern="[6-9][0-9]{9}" placeholder="Mobile (optional)" />
        </>}
        <input name="actualCost" type="text" inputMode="decimal" pattern="[0-9]+([.][0-9]{1,2})?" placeholder="Internal cost (optional)" />
        <input name="notes" maxLength={500} placeholder="Delivery notes" />
      </>}
    <button type="submit" disabled={busy}
      className="inline-flex min-h-11 items-center justify-center rounded-md lg:min-h-8 bg-[#6FAF3D] px-3 text-sm font-semibold text-white hover:bg-[#5F9B34] disabled:opacity-60">
      {busy ? 'Saving…' : editing && !dispatch ? 'Save reassignment' : action.label}
    </button></form>}
    {error && <p role="alert" className="max-w-56 text-xs text-red-700">{error}</p>}
  </div>
}
