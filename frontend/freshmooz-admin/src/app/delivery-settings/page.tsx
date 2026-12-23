"use client"

import { useEffect, useState, type FormEvent } from 'react'
import { apiAdminDeliveryZones, type DeliveryZoneSettings } from '@/lib/api'
import { getToken, useClientUser } from '@/lib/auth'

type ZoneDraft = {
  id?: number | null
  name: string
  isActive: boolean
  minimumOrder: string
  deliveryCharge: string
  gstTreatment: string
  serviceGstRate: string
  sacCode: string
  freeDeliveryThreshold: string
  pins: string
  legacyPriorityWindow: string
  priorityMinimum: string
  priorityMaximum: string
  priorityFees: [string, string, string]
}

const newZone: ZoneDraft = { name: '', isActive: true, minimumOrder: '0', deliveryCharge: '0',
  freeDeliveryThreshold: '', pins: '', legacyPriorityWindow: '', priorityMinimum: '', priorityMaximum: '', priorityFees: ['49', '39', '19'], gstTreatment: 'Disabled', serviceGstRate: '', sacCode: '' }
const toDraft = ({ pinCodes, minimumOrder, deliveryCharge, freeDeliveryThreshold, gstTreatment, serviceGstRate, sacCode, priority, ...zone }: DeliveryZoneSettings): ZoneDraft => ({
  gstTreatment: gstTreatment ?? 'Disabled', serviceGstRate: serviceGstRate == null ? '' : String(serviceGstRate), sacCode: sacCode ?? '',
  legacyPriorityWindow: priority?.window ?? '',
  priorityMinimum: priority?.minimumMinutes?.toString() ?? '',
  priorityMaximum: priority?.maximumMinutes?.toString() ?? '',
  priorityFees: priority ? [String(priority.below199), String(priority.below399), String(priority.below599)] : ['49', '39', '19'],
  ...zone, minimumOrder: String(minimumOrder), deliveryCharge: String(deliveryCharge),
  freeDeliveryThreshold: freeDeliveryThreshold == null ? '' : String(freeDeliveryThreshold), pins: pinCodes.join('\n'),
})
const inputClass = 'w-full rounded-md border px-3 py-2'
const moneyFields = [
  { field: 'minimumOrder', label: 'Minimum order (₹)' },
  { field: 'deliveryCharge', label: 'Legacy delivery charge (₹)' },
  { field: 'freeDeliveryThreshold', label: 'Legacy free delivery threshold (₹, optional)' },
] as const

export default function DeliverySettingsPage() {
  const user = useClientUser()
  const isAdmin = user?.role?.toLowerCase() === 'admin'
  const [zones, setZones] = useState<ZoneDraft[]>([])
  const [version, setVersion] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const [saved, setSaved] = useState(false)
  const [retry, setRetry] = useState(0)

  useEffect(() => {
    const token = getToken()
    if (!isAdmin || !token) return
    let active = true
    setVersion(null)
    setError('')
    apiAdminDeliveryZones(token).then(result => {
      if (!active) return
      setZones(result.zones.map(toDraft))
      setVersion(result.version)
    }).catch(error => {
      if (active) setError(error instanceof Error ? error.message : 'Could not load delivery zones.')
    })
    return () => { active = false }
  }, [isAdmin, user?.id, retry])

  const updateZone = (index: number, changes: Partial<ZoneDraft>) => {
    setZones(current => current.map((zone, position) => position === index ? { ...zone, ...changes } : zone))
    setSaved(false)
    setError('')
  }

  const save = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const token = getToken()
    if (!token || version === null || saving) return
    setSaved(false)
    setError('')
    if (zones.some(zone => !zone.name.trim() || [zone.minimumOrder, zone.deliveryCharge, ...zone.priorityFees].some(value => !value.trim()))) {
      setError('Enter a name, minimum order and delivery charges for each zone.')
      return
    }
    const pinOwners = new Set<string>()
    const submitted = zones.map(({ pins, minimumOrder, deliveryCharge, freeDeliveryThreshold, legacyPriorityWindow, priorityMinimum, priorityMaximum, priorityFees, ...zone }) => ({
      priority: { window: legacyPriorityWindow || null,
        minimumMinutes: priorityMinimum ? Number(priorityMinimum) : null,
        maximumMinutes: priorityMaximum ? Number(priorityMaximum) : null, below199: Number(priorityFees[0]), below399: Number(priorityFees[1]), below599: Number(priorityFees[2]) },
      ...zone, minimumOrder: Number(minimumOrder), deliveryCharge: Number(deliveryCharge),
      serviceGstRate: zone.gstTreatment === 'Separate' && zone.serviceGstRate.trim() ? Number(zone.serviceGstRate) : null,
      sacCode: zone.gstTreatment === 'Separate' ? zone.sacCode.trim() : null,
      freeDeliveryThreshold: freeDeliveryThreshold.trim() ? Number(freeDeliveryThreshold) : null,
      pinCodes: [...new Set(pins.split(/[,\r\n]+/).map(pin => pin.replace(/[\s-]/g, '')).filter(Boolean))],
    }))
    for (const zone of submitted) {
      for (const pin of zone.pinCodes) {
        if (!/^[0-9]{6}$/.test(pin)) { setError('Enter six-digit PIN codes separated by commas or new lines.'); return }
        if (pinOwners.has(pin)) { setError(`PIN code ${pin} is assigned to more than one zone.`); return }
        pinOwners.add(pin)
      }
    }
    setSaving(true)
    try {
      const result = await apiAdminDeliveryZones(token, { version, zones: submitted })
      setZones(result.zones.map(toDraft))
      setVersion(result.version)
      setSaved(true)
    } catch (error) {
      setError(error instanceof Error ? error.message : 'Could not save delivery zones.')
    } finally {
      setSaving(false)
    }
  }

  return (
    <div className="landing">
      <main className="mx-auto max-w-4xl space-y-4 px-4 py-8">
        <h1 className="text-2xl font-bold">Delivery Settings</h1>
        {user === undefined ? <p role="status">Loading…</p> : !isAdmin ? <p>Admin access is required.</p> : (
          <form className="space-y-4" onSubmit={save}>
            {version === null && !error && <p role="status">Loading delivery zones…</p>}
            {version !== null && <>
              <p className="text-sm text-slate-600">Only add verified Gurugram, Haryana delivery PINs. To move a PIN, remove it from its current zone and add it to the destination before saving. Delivery charges include GST. Select an approved treatment for each zone to allow paid delivery.</p>
              {zones.map((zone, index) => (
                <fieldset key={zone.id ?? `new-${index}`} disabled={saving} className="min-w-0 space-y-3 rounded-xl border border-slate-200 bg-white p-4">
                  <legend className="max-w-full break-words px-1 font-semibold">{zone.name.trim() || 'New delivery zone'}</legend>
                  <div className="space-y-2 rounded-md border border-slate-200 p-3">
                    <p className="text-sm font-medium">Flexible delivery · Free within 24 hours</p>
                    {zone.legacyPriorityWindow && <p className="text-xs text-slate-600">Existing window: {zone.legacyPriorityWindow}. Enter new times to replace it, or <button type="button" className="underline" onClick={() => updateZone(index, { legacyPriorityWindow: '' })}>clear the existing window</button>.</p>}
                    <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                      <label className="block text-sm">Priority earliest arrival (minutes, optional)
                        <input className={inputClass} type="number" min="0" step="1" value={zone.priorityMinimum}
                          onChange={event => updateZone(index, { priorityMinimum: event.target.value, legacyPriorityWindow: '' })} />
                      </label>
                      <label className="block text-sm">Priority latest arrival (minutes)
                        <input className={inputClass} type="number" min="1" step="1" value={zone.priorityMaximum}
                          onChange={event => updateZone(index, { priorityMaximum: event.target.value, legacyPriorityWindow: '' })} />
                      </label>
                    </div>
                    {!!zone.priorityMaximum && Number(zone.priorityMaximum) >= 1440 &&
                      <p className="text-sm text-amber-800" role="status">Priority has no faster guaranteed arrival than Flexible (within 24 hours).</p>}
                    <p className="text-xs text-slate-600">Leave both times blank to disable Priority. Fees use the discounted merchandise subtotal. Priority is free at ₹599 and above.</p>
                    <div className="grid grid-cols-1 gap-3 sm:grid-cols-3">
                      {['Below ₹199', '₹199 to below ₹399', '₹399 to below ₹599'].map((label, feeIndex) => (
                        <label key={label} className="min-w-0 text-sm">{label} · fee (₹)
                          <input className={inputClass} type="number" min="0" step="0.01" value={zone.priorityFees[feeIndex]}
                            onChange={event => {
                              const priorityFees: ZoneDraft['priorityFees'] = [...zone.priorityFees]
                              priorityFees[feeIndex] = event.target.value
                              updateZone(index, { priorityFees })
                            }} />
                        </label>
                      ))}
                    </div>
                  </div>
                  <label className="block text-sm font-medium">Zone name
                    <input className={inputClass} value={zone.name} maxLength={100} required onChange={event => updateZone(index, { name: event.target.value })} />
                  </label>
                  <label className="flex items-center gap-2 text-sm">
                    <input type="checkbox" checked={zone.isActive} onChange={event => updateZone(index, { isActive: event.target.checked })} />
                    Active
                  </label>
                  <div className="grid grid-cols-1 gap-3 sm:grid-cols-3">
                    {moneyFields.map(({ field, label }) => (
                      <label key={field} className="block text-sm font-medium">{label}
                        <input type="number" min="0" step="0.01" inputMode="decimal" required={field !== 'freeDeliveryThreshold'}
                          className={inputClass} value={zone[field]} onChange={event => updateZone(index, { [field]: event.target.value })} />
                      </label>
                    ))}
                  </div>
                  <label className="block text-sm font-medium">Delivery GST treatment
                    <select className={inputClass} value={zone.gstTreatment} onChange={event => updateZone(index, { gstTreatment: event.target.value })}>
                      <option value="Disabled">Paid delivery disabled</option>
                      <option value="Proportional">Proportional across product GST rates</option>
                      <option value="Separate">Separate delivery service</option>
                    </select>
                  </label>
                  {zone.gstTreatment === 'Separate' && <div className="grid gap-3 sm:grid-cols-2">
                    <label className="text-sm font-medium">Service GST (%)
                      <input className={inputClass} type="number" min="0" max="100" step="0.01" required
                        value={zone.serviceGstRate} onChange={event => updateZone(index, { serviceGstRate: event.target.value })} />
                    </label>
                    <label className="text-sm font-medium">SAC (six digits starting with 99)
                      <input className={inputClass} inputMode="numeric" pattern="99[0-9]{4}" maxLength={6} required
                        value={zone.sacCode} onChange={event => updateZone(index, { sacCode: event.target.value })} />
                    </label>
                  </div>}
                  <label className="block text-sm font-medium">PIN codes
                    <textarea className={inputClass} rows={4} placeholder="One PIN per line or separated by commas"
                      value={zone.pins} onChange={event => updateZone(index, { pins: event.target.value })} />
                  </label>
                  {zone.id == null && <button type="button" className="text-sm underline" onClick={() => {
                    setZones(current => current.filter((_, position) => position !== index))
                    setError('')
                  }}>Discard new zone</button>}
                </fieldset>
              ))}
              <div className="flex flex-wrap gap-2">
                <button type="button" className="rounded-md border px-4 py-2" disabled={saving} onClick={() => {
                  setZones(current => [...current, newZone])
                  setSaved(false)
                }}>Add zone</button>
                <button type="submit" className="rounded-md bg-[#6FAF3D] px-4 py-2 text-white disabled:opacity-50" disabled={saving}>
                  {saving ? 'Saving…' : 'Save delivery zones'}
                </button>
              </div>
            </>}
            {error && <>
              <p role="alert" className="text-sm text-red-700">{error}</p>
              <button type="button" className="underline" onClick={() => {
                if (version === null || window.confirm('Reload delivery zones and discard unsaved changes?'))
                  setRetry(value => value + 1)
              }}>Reload delivery settings</button>
            </>}
            {saved && <p role="status" className="text-sm text-green-700">Delivery zones saved.</p>}
          </form>
        )}
      </main>
    </div>
  )
}
