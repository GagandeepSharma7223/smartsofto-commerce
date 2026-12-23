'use client'

import { useEffect, useId, useRef, useState, type ReactNode } from 'react'
import { apiAdminUpdateOrderStatus, apiHandover, type Assignment } from '@/lib/api'
import { nextFulfillmentAction } from '@/lib/order-fulfillment'
import { fieldClass } from '@/lib/form-ui'

export const orderActionButton = 'inline-flex h-9 w-fit shrink-0 items-center justify-center whitespace-nowrap rounded-md px-2.5 text-xs font-semibold focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 disabled:opacity-60'
export const operationalOrderAction = orderActionButton + ' bg-[#6FAF3D] text-white hover:bg-[#5F9B34]'
const secondary = orderActionButton + ' border border-slate-300 bg-white text-slate-700 hover:bg-slate-50'
const assignmentLabels: Record<string, string> = { Self: 'Self-delivery', Staff: 'Staff delivery', ThirdParty: 'Third-party delivery' }
const fieldLabels: Record<string, string> = { name: 'Name', phone: 'Mobile', provider: 'Provider', booking: 'Booking', tracking: 'Tracking URL', notes: 'Notes' }
const rupees = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR', minimumFractionDigits: 0 })
const when = new Intl.DateTimeFormat('en-IN', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Kolkata' })

export function OrderActionDialog({ title, orderNumber, onClose, children }: {
  title: string; orderNumber: string; onClose: () => void; children: ReactNode
}) {
  const heading = useId()
  const dialog = useRef<HTMLDialogElement>(null)
  useEffect(() => {
    const element = dialog.current
    if (!element) return
    const trigger = document.activeElement
    element.showModal()
    return () => {
      element.close()
      if (trigger instanceof HTMLElement && trigger.isConnected) trigger.focus()
    }
  }, [])
  return <dialog ref={dialog}
    aria-labelledby={heading} onCancel={event => { event.preventDefault(); onClose() }}
    className="m-auto max-h-[90dvh] w-[min(94vw,32rem)] overflow-y-auto rounded-xl p-4 backdrop:bg-black/40 sm:p-5">
    <div className="mb-3 flex items-start justify-between gap-2">
      <div><h2 id={heading} className="text-xl font-semibold">{title}</h2>
        <p className="text-sm text-slate-600">{orderNumber}</p></div>
      <button type="button" aria-label="Close" className={secondary + ' min-w-9 text-lg'} onClick={onClose}>&times;</button>
    </div>
    {children}
  </dialog>
}

export default function OrderFulfillmentAction({ id, status, onUpdated, onClose }: {
  id: number
  status: string
  onUpdated: () => Promise<void>
  onClose?: () => void
}) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [method, setMethod] = useState('Self')
  const [history, setHistory] = useState<Assignment[] | null>(null)
  const [reassign, setReassign] = useState(false)
  const [showHistory, setShowHistory] = useState(false)
  const dispatch = status === 'Preparing'
  const editing = dispatch || (status === 'OutForDelivery' && reassign && history !== null)
  const showAssignment = status === 'OutForDelivery' || status === 'Delivered'
  const action = nextFulfillmentAction(status)
  useEffect(() => {
    if (!showAssignment) return
    let current = true
    apiHandover(id).then(value => { if (current) setHistory(value) })
      .catch(() => { if (current) setError('Could not load the delivery assignment.') })
    return () => { current = false }
  }, [id, showAssignment])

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
        setReassign(false)
        if (!dispatch && !onClose) setHistory(await apiHandover(id))
      } else if (action) await apiAdminUpdateOrderStatus(id, action.target)
      await onUpdated()
      onClose?.()
    } catch (error) {
      setError(error instanceof Error ? error.message : 'Could not update fulfillment.')
    } finally {
      setBusy(false)
    }
  }

  return <div className={onClose ? 'space-y-3' : 'space-y-1'}>
    {showAssignment && <>
      {status === 'OutForDelivery' && !reassign && <p className="text-sm">Confirm only after the customer has received the order.</p>}
      <div className="flex flex-wrap gap-2">
        {!!history?.length && <button type="button" className={secondary} aria-expanded={showHistory} onClick={() => setShowHistory(!showHistory)}>
          {showHistory ? 'Hide history' : 'Delivery history'}
        </button>}
        {status === 'OutForDelivery' && history && <button type="button" className={secondary} disabled={busy}
          onClick={() => { setMethod(history[0]?.method ?? 'Self'); setReassign(!reassign) }}>{reassign ? 'Cancel reassignment' : 'Reassign delivery'}</button>}
      </div>
      {history?.length === 0 && <p className="text-sm text-slate-600">No assignment recorded.</p>}
      {(showHistory ? history : status === 'OutForDelivery' ? history?.slice(0, 1) : [])?.map(row => <div key={row.id} className="break-words rounded-md border p-2 text-sm">
        <p className="font-medium">{assignmentLabels[row.method] ?? row.method}
          {row.actorName && ` · ${row.actorName}`} · {when.format(new Date(row.createdUtc))}</p>
        {row.actualCost != null && <p>Internal cost {rupees.format(row.actualCost)}</p>}
        {Object.entries(row.details ?? {}).map(([key, value]) => value && <p key={key}>{fieldLabels[key] ?? key} · {value}</p>)}
      </div>)}
    </>}
    {action && <form className={editing ? 'grid gap-3 text-sm' : onClose ? 'flex justify-end gap-2' : 'flex w-fit'} onSubmit={e => { e.preventDefault(); void advance(e.currentTarget) }}>
      {editing && <>
        <label>Delivery method<select className={fieldClass(false)} value={method} onChange={e => setMethod(e.target.value)}>
          <option value="Self">Self-delivery</option><option value="Staff">Staff delivery</option><option value="ThirdParty">Third-party delivery</option>
        </select></label>
        {method === 'ThirdParty' && <>
          <label>Provider<input name="provider" className={fieldClass(false)} required maxLength={100} pattern={'.*\\S.*'} list={`providers-${id}`} /></label>
          <datalist id={`providers-${id}`}><option value="Porter" /><option value="Borzo" /></datalist>
          <label>Booking reference<input name="booking" className={fieldClass(false)} maxLength={100} /></label>
          <label>HTTPS tracking URL<input name="tracking" className={fieldClass(false)} type="url" pattern="https://.+" maxLength={512} /></label>
        </>}
        {method !== 'Self' && <>
          <label>{method === 'Staff' ? 'Staff name' : 'Driver name'}<input name="name" className={fieldClass(false)} required={method === 'Staff'} pattern={'.*\\S.*'} maxLength={100} /></label>
          <label>Mobile (optional)<input name="phone" className={fieldClass(false)} type="tel" pattern="[6-9][0-9]{9}" /></label>
        </>}
        <label>Internal cost (optional)<span className="flex items-center gap-2"><span aria-hidden="true">₹</span>
          <input name="actualCost" className={fieldClass(false)} inputMode="decimal" pattern="[0-9]+([.][0-9]{1,2})?" /></span></label>
        <label>Delivery notes<textarea name="notes" className={fieldClass(false)} maxLength={500} rows={2} /></label>
      </>}
      <div className="flex justify-end gap-2">
        {onClose && <button type="button" className={secondary} disabled={busy} onClick={onClose}>Cancel</button>}
        <button type="submit" disabled={busy} aria-label={status === 'Pending' && !busy ? 'Accept Order' : undefined}
          className={operationalOrderAction}>
          {busy ? 'Saving…' : editing && !dispatch ? 'Save reassignment' : action.label}
        </button>
      </div>
    </form>}
    {error && <p role="alert" className={`${onClose ? '' : 'w-24'} break-words text-xs text-red-700`}>{error}</p>}
  </div>
}
