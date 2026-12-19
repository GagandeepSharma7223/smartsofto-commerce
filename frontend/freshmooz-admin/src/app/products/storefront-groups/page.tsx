"use client"

import { useEffect, useState, type FormEvent } from 'react'
import Link from 'next/link'
import LoadingState from '@/components/LoadingState'
import { apiGetStorefrontGroup, apiListStorefrontCategories, apiListStorefrontGroups, apiSaveStorefrontGroup, type AdminStorefrontCategory, type StorefrontGroup, type StorefrontGroupVariant } from '@/lib/api'
import { getToken, useClientUser } from '@/lib/auth'
import { fieldClass } from '@/lib/form-ui'

const blank = { displayName: '', storefrontCategoryId: '', description: '', ingredients: '', allergens: '', nutrition: '', storageInstructions: '', featuredRank: '' }
const textFields = [['description', 'Shared description', 4000], ['ingredients', 'Ingredients', 2000],
  ['allergens', 'Allergen information (approved wording)', 2000], ['nutrition', 'Nutrition', 2000], ['storageInstructions', 'Storage instructions', 2000]] as const

export default function StorefrontGroupsPage() {
  const user = useClientUser()
  const token = getToken()
  const isAdmin = user?.role?.toLowerCase() === 'admin'
  const [groups, setGroups] = useState<StorefrontGroup[]>([])
  const [categories, setCategories] = useState<AdminStorefrontCategory[]>([])
  const [selected, setSelected] = useState<number>()
  const [form, setForm] = useState(blank)
  const [variants, setVariants] = useState<StorefrontGroupVariant[]>([])
  const [ready, setReady] = useState(true)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')

  useEffect(() => {
    if (!token || !isAdmin) return
    let current = true
    Promise.all([apiListStorefrontGroups(token), apiListStorefrontCategories(token)]).then(([groups, categories]) => {
      if (current) { setGroups(groups); setCategories(categories) }
    }).catch(() => { if (current) setError('Could not load storefront groups and categories.') })
    return () => { current = false }
  }, [token, isAdmin])

  useEffect(() => {
    if (!token || !selected || !isAdmin) return
    let current = true
    apiGetStorefrontGroup(token, selected).then(({ group, variants }) => {
      if (!current) return
      setForm({ displayName: group.displayName ?? '', storefrontCategoryId: String(group.storefrontCategoryId ?? ''), description: group.description ?? '',
        ingredients: group.ingredients ?? '', allergens: group.allergens ?? '', nutrition: group.nutrition ?? '', storageInstructions: group.storageInstructions ?? '',
        featuredRank: group.featuredRank == null ? '' : String(group.featuredRank) })
      setVariants(variants); setReady(true)
    }).catch(() => { if (current) setError('Could not load this storefront group.') })
    return () => { current = false }
  }, [token, selected, isAdmin])

  const select = (id?: number) => {
    if (id === selected && id !== undefined) return
    setError(''); setNotice(''); setReady(id === undefined); setVariants([]); setForm(blank); setSelected(id)
  }

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!token || saving || !ready) return
    if (!form.displayName.trim()) { setError('Enter a public display name.'); return }
    setSaving(true); setError(''); setNotice('')
    try {
      const created = await apiSaveStorefrontGroup(token, { ...form, storefrontCategoryId: Number(form.storefrontCategoryId),
        featuredRank: form.featuredRank === '' ? null : Number(form.featuredRank) }, selected)
      if (created) { setReady(false); setSelected(created.id) }
      setNotice('Storefront group saved.')
      setGroups(await apiListStorefrontGroups(token))
    } catch (cause) { setError(cause instanceof Error ? cause.message : 'Could not save the group.') }
    finally { setSaving(false) }
  }

  return (
    <main className="mx-auto max-w-6xl space-y-5 px-4 py-8">
      <Link href="/products" className="text-sm underline">Back to Products</Link>
      <Link href="/products/storefront-categories" className="ml-4 text-sm underline">Manage storefront categories</Link>
      <h1 className="text-2xl font-bold">Storefront Product Groups</h1>
      {user === undefined ? <LoadingState /> : !isAdmin ? <p>Sign in as an admin to manage storefront groups.</p> : <>
        <p className="text-sm text-slate-600">Manage shared storefront copy here. Assign and approve SKUs from their product forms.</p>
        {error && <p role="alert" className="text-sm text-red-700">{error}</p>}
        {notice && <p role="status" className="text-sm text-green-700">{notice}</p>}
        <div className="grid items-start gap-5 md:grid-cols-[1fr_2fr]">
          <aside className="space-y-3 rounded-xl border bg-white p-4">
            <button type="button" onClick={() => select()} disabled={saving} className="rounded-md border px-3 py-2 text-sm font-semibold">New group</button>
            <ul className="divide-y">{groups.map(group => <li key={group.id}>
              <button type="button" disabled={saving} aria-pressed={selected === group.id} onClick={() => select(group.id)}
                className="w-full rounded px-2 py-2 text-left text-sm aria-pressed:bg-green-50">{group.displayName}{group.featuredRank ? ` · Featured ${group.featuredRank}` : ''}</button>
            </li>)}</ul>
          </aside>
          {!ready ? (!error && <LoadingState />) : <div className="space-y-5">
            <form onSubmit={save} className="space-y-4 rounded-xl border bg-white p-4 sm:p-5">
              <h2 className="text-lg font-semibold">{selected ? 'Edit group' : 'New group'}</h2>
              <label className="block text-sm">Public display name
                <input required maxLength={120} className={fieldClass(false)} value={form.displayName} onChange={e => setForm({ ...form, displayName: e.target.value })} />
              </label>
              <div className="grid gap-3 sm:grid-cols-2">
                <label className="text-sm">Category
                  <select required className={fieldClass(false)} value={form.storefrontCategoryId} onChange={e => setForm({ ...form, storefrontCategoryId: e.target.value })}>
                    <option value="">Select a category</option>{categories.map(category => <option value={category.id} key={category.id}>
                      {category.name}{category.isActive ? '' : ' (inactive)'}
                    </option>)}
                  </select>
                </label>
                <label className="text-sm">Featured rank (optional)
                  <input type="number" min="1" max="2147483647" step="1" className={fieldClass(false)} value={form.featuredRank} onChange={e => setForm({ ...form, featuredRank: e.target.value })} />
                </label>
              </div>
              {textFields.map(([field, label, limit]) => <label key={field} className="block text-sm">{label}
                <textarea rows={3} maxLength={limit} className={fieldClass(false)} value={form[field]} onChange={e => setForm({ ...form, [field]: e.target.value })} />
              </label>)}
              <button type="submit" disabled={saving} className="rounded-md bg-[#6FAF3D] px-4 py-2 font-semibold text-white hover:bg-[#5F9B34] disabled:opacity-60">{saving ? 'Saving…' : 'Save group'}</button>
            </form>
            {selected && <section className="rounded-xl border bg-white p-4 sm:p-5">
              <h2 className="mb-2 text-lg font-semibold">Assigned variants</h2>
              {variants.length ? <ul className="divide-y">{variants.map(variant => <li key={variant.id} className="flex flex-wrap items-center justify-between gap-2 py-2 text-sm">
                <div><Link href={`/products/${variant.id}/edit`} className="font-semibold underline">{variant.name}</Link>
                  <p className="text-slate-600">{[variant.sku, variant.packLabel, !variant.isActive ? 'Archived' : variant.isOnlineApproved ? 'Online approved' : 'Not approved'].filter(Boolean).join(' · ')}</p></div>
                {variant.description?.trim() && <button type="button" disabled={saving} className="rounded-md border px-2 py-1" onClick={() => {
                  setForm(previous => ({ ...previous, description: variant.description ?? '' })); setNotice('SKU description copied into the editable draft. Save the group to use it.')
                }}>Copy SKU description</button>}
              </li>)}</ul> : <p className="text-sm text-slate-600">No variants assigned yet.</p>}
            </section>}
          </div>}
        </div>
      </>}
    </main>
  )
}
