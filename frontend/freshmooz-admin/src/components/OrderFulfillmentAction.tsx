'use client'

import { useState } from 'react'
import { apiAdminUpdateOrderStatus } from '@/lib/api'
import { nextFulfillmentAction } from '@/lib/order-fulfillment'

export default function OrderFulfillmentAction({ id, status, onUpdated }: {
  id: number
  status: string
  onUpdated: () => Promise<void>
}) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const action = nextFulfillmentAction(status)
  if (!action) return null

  async function advance(target: string) {
    setBusy(true)
    setError('')
    try {
      await apiAdminUpdateOrderStatus(id, target)
      await onUpdated()
    } catch (error) {
      setError(error instanceof Error ? error.message : 'Could not update fulfillment.')
    } finally {
      setBusy(false)
    }
  }

  return <div className="space-y-1">
    <button type="button" disabled={busy} onClick={() => void advance(action.target)}
      className="inline-flex min-h-11 items-center justify-center rounded-lg bg-[#6FAF3D] px-3 text-sm font-semibold text-white hover:bg-[#5F9B34] disabled:opacity-60">
      {busy ? 'Saving…' : action.label}
    </button>
    {error && <p role="alert" className="max-w-56 text-xs text-red-700">{error}</p>}
  </div>
}
