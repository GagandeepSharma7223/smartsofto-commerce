"use client"
import LoadingState from '@/components/LoadingState'
import AdminAlert from '@/components/AdminAlert'
import StorefrontProductFields, { emptyStorefrontSettings } from '@/components/StorefrontProductFields'
import { useEffect, useState } from 'react'
import { useRouter } from 'next/navigation'
import { apiCreateProduct } from '@/lib/api'
import { getToken, useClientUser } from '@/lib/auth'
import Link from 'next/link'
import { FieldError, fieldClass, hasNonNegativeNumber, isBlank } from '@/lib/form-ui'

const types = [
  { value: 3, label: 'Finished Good' },
  { value: 1, label: 'Raw Material' },
  { value: 2, label: 'Packaging' },
  { value: 4, label: 'Other' },
]
const units = [
  { value: 1, label: 'Piece' },
  { value: 2, label: 'Kilogram' },
  { value: 3, label: 'Gram' },
  { value: 4, label: 'Liter' },
  { value: 5, label: 'Other' },
]
const gstRates = [0, 5, 12]

type ProductErrors = {
  name?: string
  sku?: string
  price?: string
  costPrice?: string
  quantity?: string
  gstRate?: string
}

export default function AdminNewProductPage() {
  const user = useClientUser()
  const token = getToken()
  const router = useRouter()
  const [storefront, setStorefront] = useState(emptyStorefrontSettings)

  const [form, setForm] = useState({
    name: '',
    description: '',
    sku: '',
    price: '',
    costPrice: '',
    quantity: '0',
    type: 3,
    unit: 1,
    imageFileName: '',
    gstRate: '0',
    hsnCode: '',
    isActive: true,
    isLooseQuantity: false
  })
  const [errors, setErrors] = useState<ProductErrors>({})
  const [err, setErr] = useState<string | null>(null)
  const [ok, setOk] = useState<string | null>(null)
  const [loading, setLoading] = useState(false)

  useEffect(() => {
    if (!ok) return
    const timer = setTimeout(() => setOk(null), 5000)
    return () => clearTimeout(timer)
  }, [ok])

  if (user === undefined) {
    return (
      <div className="landing">
        <main className="max-w-3xl mx-auto px-4 py-10">
          <h1 className="text-2xl font-bold mb-4">Admin - New Product</h1>
          <LoadingState />
        </main>
      </div>
    )
  }

  if (!user || (user.role && user.role.toLowerCase() !== 'admin')) {
    return (
      <div className="landing">
        <main className="max-w-3xl mx-auto px-4 py-10">
          <h1 className="text-2xl font-bold mb-4">Admin - New Product</h1>
          <div className="text-red-600">Not authorized. Please sign in with an Admin account.</div>
        </main>
      </div>
    )
  }

  const onSubmit = async (e: React.FormEvent) => {
    e.preventDefault()
    const nextErrors: ProductErrors = {}
    if (isBlank(form.name)) nextErrors.name = 'Name is required.'
    if (form.sku.trim() && !/^[A-Za-z0-9][A-Za-z0-9 ._+/#-]{0,49}$/.test(form.sku.trim())) nextErrors.sku = 'Enter a valid SKU of up to 50 characters.'
    if (!hasNonNegativeNumber(form.price)) nextErrors.price = 'Enter a valid non-negative price.'
    else if (!/^(?:\d+(?:\.\d{0,2})?|\.\d{1,2})$/.test(form.price.trim())) nextErrors.price = 'Please enter a price with a maximum of two decimal places.'
    if (!hasNonNegativeNumber(form.costPrice)) nextErrors.costPrice = 'Enter a valid non-negative cost price.'
    if (!hasNonNegativeNumber(form.quantity)) nextErrors.quantity = 'Quantity must be 0 or greater.'
    else if (!form.isLooseQuantity && !Number.isInteger(Number(form.quantity))) nextErrors.quantity = 'Whole-number products must use whole quantities.'
    if (!hasNonNegativeNumber(form.gstRate)) nextErrors.gstRate = 'GST rate must be 0 or greater.'
    setErrors(nextErrors)
    if (Object.keys(nextErrors).length) return

    setErr(null)
    setOk(null)
    setLoading(true)
    try {
      const payload = {
        name: form.name.trim(),
        description: form.description.trim(),
        sku: form.sku.trim(),
        price: Number(form.price || 0),
        costPrice: Number(form.costPrice || 0),
        quantity: Number(form.quantity || '0'),
        type: form.type,
        unit: form.unit,
        imageFileName: form.imageFileName.trim() || undefined,
        gstRate: Number(form.gstRate || 0),
        hsnCode: form.hsnCode.trim() || undefined,
        isActive: form.isActive,
        isLooseQuantity: form.isLooseQuantity,
        ...storefront,
      }
      const res = await apiCreateProduct(payload, token || undefined)
      const msg = `Created product #${res.id ?? res.Id} (${res.name ?? res.Name})`
      setOk(msg)
      try { sessionStorage.setItem('flash', msg) } catch {}
      router.push('/products')
      setForm({ name:'', description:'', sku:'', price:'', costPrice:'', quantity:'0', type:3, unit:1, imageFileName:'', gstRate:'0', hsnCode:'', isActive:true, isLooseQuantity:false })
    } catch (e: any) {
      setErr(e?.message || 'Failed to create product')
    } finally {
      setLoading(false)
    }
  }

  return (
    <div className="landing">
      <main className="max-w-3xl mx-auto px-4 py-10">
        <div className="flex items-center justify-between mb-6">
          <h1 className="text-2xl font-bold">New Product</h1>
          <Link href="/products" className="text-[#2B7CBF]">Back to Products</Link>
        </div>
        {err && <div className="mb-4 text-red-600">{err}</div>}
        {ok && <AdminAlert>{ok}</AdminAlert>}
        <form onSubmit={onSubmit} noValidate className="space-y-4">
          <div className="grid md:grid-cols-2 gap-4">
            <div>
              <label className="block text-sm mb-1">Name</label>
              <input className={fieldClass(!!errors.name)} value={form.name} onChange={e=>{const value=e.target.value; setForm({...form, name:value}); setErrors(prev=>({...prev, name: value.trim() ? undefined : prev.name}))}} />
              <FieldError error={errors.name} />
            </div>
            <div>
              <label className="block text-sm mb-1">SKU</label>
              <input className={fieldClass(!!errors.sku)} value={form.sku} onChange={e=>{const value=e.target.value; setForm({...form, sku:value}); setErrors(prev=>({...prev, sku: value.trim() ? undefined : prev.sku}))}} />
              <p className="text-xs text-slate-600">Leave blank to generate automatically. The SKU stays with this variant.</p>
              <FieldError error={errors.sku} />
            </div>
          </div>
          <div>
            <label className="block text-sm mb-1">Description</label>
            <textarea className={fieldClass(false)} rows={3} value={form.description} onChange={e=>setForm({...form, description:e.target.value})} />
          </div>
          <StorefrontProductFields token={token} value={storefront} onChange={setStorefront} />
          <div className="grid md:grid-cols-3 gap-4">
            <div>
              <label htmlFor="selling-price" className="block text-sm mb-1">Selling price (₹)</label>
              <input id="selling-price" type="number" step="0.01" className={fieldClass(!!errors.price)} value={form.price} onChange={e=>{const value=e.target.value; setForm({...form, price:value}); setErrors(prev=>({...prev, price: hasNonNegativeNumber(value) ? undefined : prev.price}))}} />
              <FieldError error={errors.price} />
            </div>
            <div>
              <label htmlFor="cost-price" className="block text-sm mb-1">Cost price (₹)</label>
              <input id="cost-price" type="number" step="0.01" className={fieldClass(!!errors.costPrice)} value={form.costPrice} onChange={e=>{const value=e.target.value; setForm({...form, costPrice:value}); setErrors(prev=>({...prev, costPrice: hasNonNegativeNumber(value) ? undefined : prev.costPrice}))}} />
              <FieldError error={errors.costPrice} />
            </div>
            <div>
              <label className="block text-sm mb-1">Quantity</label>
              <input type="number" step="0.001" min="0" className={fieldClass(!!errors.quantity)} value={form.quantity} onChange={e=>{const value=e.target.value; setForm({...form, quantity:value}); setErrors(prev=>({...prev, quantity: !hasNonNegativeNumber(value) ? prev.quantity : (!form.isLooseQuantity && !Number.isInteger(Number(value)) ? prev.quantity : undefined)}))}} />
              <FieldError error={errors.quantity} />
            </div>
          </div>
          <div className="grid md:grid-cols-2 gap-4">
            <div>
              <label className="block text-sm mb-1">Type</label>
              <select className={fieldClass(false)} value={form.type} onChange={e=>setForm({...form, type: parseInt(e.target.value, 10)})}>
                {types.map(t => <option key={t.value} value={t.value}>{t.label}</option>)}
              </select>
            </div>
            <div>
              <label className="block text-sm mb-1">Unit</label>
              <select className={fieldClass(false)} value={form.unit} onChange={e=>setForm({...form, unit: parseInt(e.target.value, 10)})}>
                {units.map(u => <option key={u.value} value={u.value}>{u.label}</option>)}
              </select>
            </div>
          </div>
          <div className="grid md:grid-cols-2 gap-4">
            <div>
              <label className="block text-sm mb-1">GST Rate</label>
              <select className={fieldClass(!!errors.gstRate)} value={form.gstRate} onChange={e=>{const value=e.target.value; setForm({...form, gstRate:value}); setErrors(prev=>({...prev, gstRate: hasNonNegativeNumber(value) ? undefined : prev.gstRate}))}}>
                {gstRates.map(rate => <option key={rate} value={rate}>{rate}%</option>)}
              </select>
              <p className="text-xs text-slate-600 mt-1">Product prices are GST-inclusive.</p>
              <FieldError error={errors.gstRate} />
            </div>
            <div>
              <label className="block text-sm mb-1">HSN Code</label>
              <input className={fieldClass(false)} placeholder="e.g., 0406" value={form.hsnCode} onChange={e=>setForm({...form, hsnCode:e.target.value})} />
            </div>
          </div>
          <div className="flex flex-col gap-2 sm:flex-row sm:items-center sm:gap-6">
            <label className="inline-flex items-center gap-2 text-sm">
              <input type="checkbox" checked={form.isLooseQuantity} onChange={e=>{const checked=e.target.checked; setForm({...form, isLooseQuantity:checked}); setErrors(prev=>({...prev, quantity: checked || Number.isInteger(Number(form.quantity)) ? undefined : prev.quantity}))}} />
              Loose quantity product
            </label>
            <label className="inline-flex items-center gap-2 text-sm">
              <input type="checkbox" checked={form.isActive} onChange={e=>setForm({...form, isActive:e.target.checked})} />
              Active
            </label>
          </div>
          <div>
            <label className="block text-sm mb-1">Image File Name (optional)</label>
            <input className={fieldClass(false)} placeholder="e.g., paneer.jpg" value={form.imageFileName} onChange={e=>setForm({...form, imageFileName:e.target.value})} />
            <div className="text-xs text-slate-600 mt-1">The image should be available under your configured image base (e.g., {process.env.NEXT_PUBLIC_IMAGE_BASE}/file.jpg).</div>
          </div>
          <button type="submit" disabled={loading} className="bg-[#6FAF3D] hover:bg-[#5F9B34] text-white px-4 py-2 rounded-md">
            {loading ? 'Creating...' : 'Create Product'}
          </button>
        </form>
      </main>
    </div>
  )
}

