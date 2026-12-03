"use client"

import { useEffect, useState, type FormEvent } from 'react'
import Link from 'next/link'
import LoadingState from '@/components/LoadingState'
import { apiListStorefrontCategories, apiListStorefrontGroups, apiSaveStorefrontCategory,
  type AdminStorefrontCategory, type StorefrontCategoryInput, type StorefrontGroup } from '@/lib/api'
import { getToken, useClientUser } from '@/lib/auth'
import { fieldClass } from '@/lib/form-ui'

const blank: StorefrontCategoryInput = {
  name: '', slug: '', description: '', sortOrder: 0, isActive: true, showOnHomepage: true, representativeProductGroupId: null,
}

export default function StorefrontCategoriesPage() {
  const user = useClientUser()
  const token = getToken()
  const isAdmin = user?.role?.toLowerCase() === 'admin'
  const [categories, setCategories] = useState<AdminStorefrontCategory[]>([])
  const [groups, setGroups] = useState<StorefrontGroup[]>([])
  const [selected, setSelected] = useState<number>()
  const [form, setForm] = useState(blank)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')

  useEffect(() => {
    if (!token || !isAdmin) return
    let current = true
    Promise.all([apiListStorefrontCategories(token), apiListStorefrontGroups(token)]).then(([categories, groups]) => {
      if (current) { setCategories(categories); setGroups(groups) }
    }).catch(() => { if (current) setError('Could not load storefront categories.') })
    return () => { current = false }
  }, [isAdmin, token])

  const select = (category?: AdminStorefrontCategory) => {
    setSelected(category?.id)
    setForm(category ? { ...category, description: category.description ?? '' } : blank)
    setError(''); setNotice('')
  }

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!isAdmin || !token || saving) return
    if (!form.name.trim()) { setError('Enter a category name.'); return }
    setSaving(true); setError(''); setNotice('')
    try {
      const created = await apiSaveStorefrontCategory(token, { ...form, name: form.name.trim(), slug: form.slug.trim() }, selected)
      setSelected(created?.id ?? selected)
      setCategories(await apiListStorefrontCategories(token))
      setNotice('Storefront category saved.')
    } catch (cause) { setError(cause instanceof Error ? cause.message : 'Could not save the category.') }
    finally { setSaving(false) }
  }

  return (
    <main className="mx-auto max-w-6xl space-y-5 px-4 py-8">
      <Link href="/products" className="text-sm underline">Back to Products</Link>
      <Link href="/products/storefront-groups" className="ml-4 text-sm underline">Storefront Product Groups</Link>
      <h1 className="text-2xl font-bold">Storefront Categories</h1>
      {user === undefined ? <LoadingState /> : !isAdmin ? <p>Sign in as an admin to manage storefront categories.</p> : <>
        <p className="text-sm text-slate-600">Use lower sort numbers to list categories first. Inactive categories and their products are hidden from FreshMooz.</p>
        {error && <p role="alert" className="text-sm text-red-700">{error}</p>}
        {notice && <p role="status" className="text-sm text-green-700">{notice}</p>}
        <div className="grid items-start gap-5 md:grid-cols-[1fr_2fr]">
          <aside className="space-y-3 rounded-xl border bg-white p-4">
            <button type="button" disabled={saving} onClick={() => select()} className="rounded-md border px-3 py-2 text-sm font-semibold">New category</button>
            <ul className="divide-y">{categories.map(category => <li key={category.id}>
              <button type="button" disabled={saving} onClick={() => select(category)} aria-pressed={selected === category.id}
                className="w-full rounded px-2 py-2 text-left text-sm aria-pressed:bg-green-50">
                {category.sortOrder} · {category.name}{category.isActive ? '' : ' (inactive)'}
              </button>
            </li>)}</ul>
          </aside>
          <form onSubmit={save} className="space-y-4 rounded-xl border bg-white p-4 sm:p-5">
            <h2 className="text-lg font-semibold">{selected ? 'Edit category' : 'New category'}</h2>
            <div className="grid gap-3 sm:grid-cols-2">
              <label className="text-sm">Name<input required maxLength={120} className={fieldClass(false)} value={form.name} onChange={e => setForm({ ...form, name: e.target.value })} /></label>
              <label className="text-sm">URL slug<input required maxLength={80} pattern="[a-z0-9]+(?:-[a-z0-9]+)*" title="Lowercase letters, numbers and hyphens" className={fieldClass(false)} value={form.slug} onChange={e => setForm({ ...form, slug: e.target.value.toLowerCase() })} /></label>
            </div>
            <label className="block text-sm">Description<textarea rows={3} maxLength={1000} className={fieldClass(false)} value={form.description} onChange={e => setForm({ ...form, description: e.target.value })} /></label>
            <div className="grid gap-3 sm:grid-cols-2">
              <label className="text-sm">Sort order<input required type="number" min={0} max={2147483647} step={1} className={fieldClass(false)} value={form.sortOrder} onChange={e => setForm({ ...form, sortOrder: Number(e.target.value) })} /></label>
              <label className="text-sm">Representative product group
                <select disabled={!selected} className={fieldClass(false)} value={form.representativeProductGroupId ?? ''}
                  onChange={e => setForm({ ...form, representativeProductGroupId: Number(e.target.value) || null })}>
                  <option value="">Choose automatically</option>
                  {groups.filter(group => group.storefrontCategoryId === selected).map(group => <option key={group.id} value={group.id}>{group.displayName}</option>)}
                </select>
              </label>
            </div>
            <p className="text-xs text-slate-600">Category cards use a primary image from an approved product in this category.</p>
            <div className="flex flex-wrap gap-4 text-sm">
              <label className="flex items-center gap-2"><input type="checkbox" checked={form.isActive} onChange={e => setForm({ ...form, isActive: e.target.checked })} /> Active</label>
              <label className="flex items-center gap-2"><input type="checkbox" checked={form.showOnHomepage} onChange={e => setForm({ ...form, showOnHomepage: e.target.checked })} /> Show on homepage</label>
            </div>
            <button type="submit" disabled={saving} className="rounded-md bg-[#6FAF3D] px-4 py-2 font-semibold text-white hover:bg-[#5F9B34] disabled:opacity-60">{saving ? 'Saving…' : 'Save category'}</button>
          </form>
        </div>
      </>}
    </main>
  )
}
