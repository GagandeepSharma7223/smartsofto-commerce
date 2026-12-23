"use client"

import Link from 'next/link'
import { useEffect, useState } from 'react'
import { apiListStorefrontGroups, type StorefrontGroup, type StorefrontProductSettings } from '@/lib/api'
import { fieldClass } from '@/lib/form-ui'

export const emptyStorefrontSettings: StorefrontProductSettings = {
  storefrontProductGroupId: null, packLabel: null, isOnlineApproved: false,
}

export default function StorefrontProductFields({ token, value, onChange }: {
  token: string | null; value: StorefrontProductSettings; onChange: (settings: StorefrontProductSettings) => void
}) {
  const [groups, setGroups] = useState<StorefrontGroup[]>([])
  const [loadFailed, setLoadFailed] = useState(false)
  useEffect(() => {
    if (!token) return
    let current = true
    apiListStorefrontGroups(token).then(data => { if (current) setGroups(data) })
      .catch(() => { if (current) setLoadFailed(true) })
    return () => { current = false }
  }, [token])

  return (
    <fieldset className="min-w-0 space-y-3 rounded-xl border border-slate-200 p-4">
      <legend className="px-1 font-semibold">FreshMooz storefront</legend>
      <Link href="/products/storefront-groups" className="text-sm underline">Manage storefront groups</Link>
      {loadFailed && <p role="alert" className="text-sm text-red-700">Storefront groups could not be loaded.</p>}
      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
        <label className="text-sm">Storefront group
          <select className={fieldClass(false)} value={value.storefrontProductGroupId ?? ''} onChange={event => {
            const id = Number(event.target.value) || null
            onChange({ ...value, storefrontProductGroupId: id, packLabel: id ? value.packLabel : null, isOnlineApproved: Boolean(id && value.isOnlineApproved) })
          }}>
            <option value="">Not assigned</option>
            {value.storefrontProductGroupId && !groups.some(group => group.id === value.storefrontProductGroupId) &&
              <option value={value.storefrontProductGroupId}>Current group</option>}
            {groups.map(group => <option value={group.id} key={group.id}>{group.displayName}</option>)}
          </select>
        </label>
        <label className="text-sm">Pack label
          <input className={fieldClass(false)} value={value.packLabel ?? ''} maxLength={80}
            disabled={!value.storefrontProductGroupId} onChange={event => onChange({ ...value, packLabel: event.target.value })} />
        </label>
      </div>
      <label className="flex items-center gap-2 text-sm font-medium">
        <input type="checkbox" checked={value.isOnlineApproved} disabled={!value.storefrontProductGroupId}
          onChange={event => onChange({ ...value, isOnlineApproved: event.target.checked })} />
        Approved for FreshMooz
      </label>
      <p className="text-xs text-slate-600">Select the group for this product’s category. Use the exact quantity on the pack (for example, 250 g or 1 L). Approval is per SKU. Approved variants in the same multi-pack group need distinct labels.</p>
    </fieldset>
  )
}
