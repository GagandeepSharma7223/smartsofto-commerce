"use client"
import LoadingState from '@/components/LoadingState'
import AdminAlert from '@/components/AdminAlert'
import StorefrontProductFields, { emptyStorefrontSettings } from '@/components/StorefrontProductFields'
import { use, useEffect, useRef, useState } from 'react'
import { useRouter } from 'next/navigation'
import { apiGetProduct, apiUpdateProduct, apiUploadProductImages, apiOrderProductImages, apiRemoveProductImage, resolveImagePath, type ProductGalleryImage } from '@/lib/api'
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

export default function AdminEditProductPage({ params }: { params: Promise<{ id: string }> }) {
  const user = useClientUser()
  const token = getToken()
  const router = useRouter()
  const { id } = use(params)
  const [storefront, setStorefront] = useState(emptyStorefrontSettings)
  const [form, setForm] = useState<any>(null)
  const [originalQuantity, setOriginalQuantity] = useState<number>()
  const [errors, setErrors] = useState<ProductErrors>({})
  const [err, setErr] = useState<string | null>(null)
  const [ok, setOk] = useState<string | null>(null)
  const [images, setImages] = useState<ProductGalleryImage[]>([])
  const [files, setFiles] = useState<File[]>([])
  const [imageBusy, setImageBusy] = useState(false)
  const [imageMessage, setImageMessage] = useState<string | null>(null)
  const [imageError, setImageError] = useState<string | null>(null)
  const fileInput = useRef<HTMLInputElement>(null)

  useEffect(() => {
    if (!ok) return
    const timer = setTimeout(() => setOk(null), 5000)
    return () => clearTimeout(timer)
  }, [ok])
  const [loading, setLoading] = useState(true)

  useEffect(() => {
    if (!token) return
    let active = true
    const load = async () => {
      try {
        const p = await apiGetProduct(id, token)
        if (!active) return
        setOriginalQuantity(Number(p.quantity ?? p.Quantity ?? 0))
        setImages(Array.isArray(p.images) ? p.images : [])
        setStorefront({ storefrontProductGroupId: p.storefrontProductGroupId ?? null,
          packLabel: p.packLabel ?? null, isOnlineApproved: p.isOnlineApproved === true })
        setForm({
          id: p.id ?? p.Id,
          name: p.name ?? p.Name ?? '',
          description: p.description ?? p.Description ?? '',
          sku: p.sku ?? p.SKU ?? '',
          price: String(p.price ?? p.Price ?? ''),
          costPrice: String(p.costPrice ?? p.CostPrice ?? ''),
          quantity: String(p.quantity ?? p.Quantity ?? ''),
          type: p.type ?? p.Type ?? 3,
          unit: p.unit ?? p.Unit ?? 1,
          imageFileName: ('legacyImageFileName' in p ? p.legacyImageFileName : p.imageFileName ?? p.ImageFileName) ?? '',
          gstRate: String(p.gstRate ?? p.GstRate ?? 0),
          hsnCode: p.hsnCode ?? p.HsnCode ?? '',
          isActive: Boolean(p.isActive ?? p.IsActive ?? true),
          isLooseQuantity: Boolean(p.isLooseQuantity ?? p.IsLooseQuantity ?? false)
        })
      } catch (e: any) { if (active) setErr(e?.message || 'Failed to load product') }
      finally { if (active) setLoading(false) }
    }
    load()
    return () => { active = false }
  }, [id, token])

  const updateImages = async (change: (token: string) => Promise<ProductGalleryImage[]>, message: string) => {
    if (!token || imageBusy) return false
    setImageBusy(true)
    setImageError(null)
    setImageMessage(null)
    try {
      setImages(await change(token))
      setImageMessage(message)
      return true
    } catch (e) {
      setImageError(e instanceof Error ? e.message : 'Could not update product images.')
      return false
    } finally {
      setImageBusy(false)
    }
  }

  const moveImage = (index: number, direction: -1 | 1) => {
    const primary = images.find(image => image.isPrimary)
    if (!primary || !images[index + direction]) return
    const ids = images.map(image => image.id)
    ;[ids[index], ids[index + direction]] = [ids[index + direction], ids[index]]
    void updateImages(token => apiOrderProductImages(id, token, ids, primary.id), 'Image order saved.')
  }

  if (user === undefined) {
    return (
      <div className="landing"><main className="max-w-3xl mx-auto px-4 py-10"><h1 className="text-2xl font-bold mb-4">Admin - Edit Product</h1><LoadingState /></main></div>
    )
  }

  if (!user || user.role?.toLowerCase() !== 'admin') {
    return (
      <div className="landing"><main className="max-w-3xl mx-auto px-4 py-10"><div className="text-red-600">Not authorized.</div></main></div>
    )
  }

  const onSubmit = async (e: React.FormEvent) => {
    e.preventDefault()
    if (imageBusy) return
    const nextErrors: ProductErrors = {}
    if (isBlank(form.name)) nextErrors.name = 'Name is required.'
    if (isBlank(form.sku)) nextErrors.sku = 'SKU is required.'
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
    try {
      const payload = {
        id: Number(form.id),
        name: form.name,
        description: form.description,
        sku: form.sku,
        price: Number(form.price || 0),
        costPrice: Number(form.costPrice || 0),
        quantity: Number(form.quantity || '0'),
        type: parseInt(form.type, 10),
        unit: parseInt(form.unit, 10),
        imageFileName: form.imageFileName || null,
        gstRate: Number(form.gstRate || 0),
        hsnCode: form.hsnCode?.trim() || null,
        isActive: form.isActive,
        isLooseQuantity: form.isLooseQuantity,
        ...storefront
      }
      await apiUpdateProduct(id, payload, token || undefined, originalQuantity)
      const msg = 'Product updated successfully'
      setOk(msg)
      try { sessionStorage.setItem('flash', msg) } catch {}
      router.push('/products')
    } catch (e: any) {
      setErr(e?.message || 'Update failed')
    }
  }

  return (
    <div className="landing">
      <main className="max-w-3xl mx-auto px-4 py-10">
        <div className="flex items-center justify-between mb-6">
          <h1 className="text-2xl font-bold">Edit Product</h1>
          <Link href="/products" className="text-[#2B7CBF]">Back</Link>
        </div>
        {loading && <LoadingState />}
        {err && <div className="text-red-600 mb-4">{err}</div>}
        {ok && <AdminAlert>{ok}</AdminAlert>}
        {form && (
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
                <label className="block text-sm mb-1">Price (?)</label>
                <input type="number" step="0.01" className={fieldClass(!!errors.price)} value={form.price} onChange={e=>{const value=e.target.value; setForm({...form, price:value}); setErrors(prev=>({...prev, price: hasNonNegativeNumber(value) ? undefined : prev.price}))}} />
                <FieldError error={errors.price} />
              </div>
              <div>
                <label className="block text-sm mb-1">Cost Price (?)</label>
                <input type="number" step="0.01" className={fieldClass(!!errors.costPrice)} value={form.costPrice} onChange={e=>{const value=e.target.value; setForm({...form, costPrice:value}); setErrors(prev=>({...prev, costPrice: hasNonNegativeNumber(value) ? undefined : prev.costPrice}))}} />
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
                  {types.map(t => (
                    <option key={t.value} value={t.value}>{t.label}</option>
                  ))}
                </select>
              </div>
              <div>
                <label className="block text-sm mb-1">Unit</label>
                <select className={fieldClass(false)} value={form.unit} onChange={e=>setForm({...form, unit: parseInt(e.target.value, 10)})}>
                  {units.map(u => (
                    <option key={u.value} value={u.value}>{u.label}</option>
                  ))}
                </select>
              </div>
            </div>
            <div className="grid md:grid-cols-2 gap-4">
              <div>
                <label className="block text-sm mb-1">GST Rate</label>
                <select className={fieldClass(!!errors.gstRate)} value={form.gstRate} onChange={e=>{const value=e.target.value; setForm({...form, gstRate:value}); setErrors(prev=>({...prev, gstRate: hasNonNegativeNumber(value) ? undefined : prev.gstRate}))}}>
                  {gstRates.map(rate => (
                    <option key={rate} value={rate}>{rate}%</option>
                  ))}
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
              <label htmlFor="legacy-product-image" className="block text-sm mb-1">Fallback image filename or URL</label>
              <input id="legacy-product-image" className={fieldClass(false)} value={form.imageFileName} onChange={e=>setForm({...form, imageFileName:e.target.value})} />
            </div>
            <div className="space-y-3 rounded-lg border border-[#E7E1D6] bg-white p-4" aria-busy={imageBusy}>
              <h2 className="text-base font-semibold">Product images</h2>
              <p className="text-sm text-slate-600">Changes to uploaded images are saved immediately. Upload JPEG, PNG or WebP: up to 8 images per product, 6 MiB each and 24 MiB per batch.</p>
              {!images.length && form.imageFileName && (
                <div className="flex items-center gap-3 text-sm text-slate-600">
                  {/* eslint-disable-next-line @next/next/no-img-element -- Legacy URLs and uploaded media use the configured image origin. */}
                  <img src={resolveImagePath(form.imageFileName)} alt="Fallback product image" className="h-16 w-16 rounded border object-contain" />
                  Fallback image
                </div>
              )}
              {images.length > 0 && (
                <ol className="space-y-2">
                  {images.map((image, index) => (
                    <li key={image.id} className="flex flex-wrap items-center gap-3 rounded-md border p-2 text-sm">
                      {/* eslint-disable-next-line @next/next/no-img-element -- Uploaded thumbnails are served directly by the configured media origin. */}
                      <img src={image.url} alt={`Product image ${index + 1}`} loading="lazy" className="h-16 w-16 rounded object-contain" />
                      <span className="mr-auto font-medium">{image.isPrimary ? 'Primary' : `Image ${index + 1}`}</span>
                      <div className="flex flex-wrap gap-2 [&>button]:rounded [&>button]:border [&>button]:px-2 [&>button]:py-1 [&>button:disabled]:opacity-50">
                        {!image.isPrimary && <button type="button" disabled={imageBusy} onClick={() => {
                          void updateImages(token => apiOrderProductImages(id, token, images.map(x => x.id), image.id), 'Primary image saved.')
                        }} aria-label={`Set image ${index + 1} as primary`}>Set primary</button>}
                        <button type="button" disabled={imageBusy || index === 0} onClick={() => moveImage(index, -1)} aria-label={`Move image ${index + 1} up`}>Move up</button>
                        <button type="button" disabled={imageBusy || index === images.length - 1} onClick={() => moveImage(index, 1)} aria-label={`Move image ${index + 1} down`}>Move down</button>
                        <button type="button" disabled={imageBusy} className="text-red-700" aria-label={`Remove image ${index + 1}`} onClick={() => {
                          if (window.confirm('Remove this product image?'))
                            void updateImages(token => apiRemoveProductImage(id, token, image.id), 'Image removed.')
                        }}>Remove</button>
                      </div>
                    </li>
                  ))}
                </ol>
              )}
              <div className="flex flex-wrap items-end gap-2">
                <div className="min-w-0 flex-1">
                  <label className="block text-sm mb-1" htmlFor="product-gallery-files">Choose images</label>
                  <input id="product-gallery-files" ref={fileInput} type="file" multiple accept="image/jpeg,image/png,image/webp"
                    disabled={imageBusy || images.length >= 8} className={fieldClass(false)} onChange={event => setFiles(Array.from(event.target.files ?? []))} />
                </div>
                <button type="button" disabled={imageBusy || !files.length || images.length >= 8} className="rounded-md border px-3 py-2 text-sm font-medium disabled:opacity-50" onClick={async () => {
                  if (await updateImages(token => apiUploadProductImages(id, token, files), 'Images uploaded.')) {
                    setFiles([])
                    if (fileInput.current) fileInput.current.value = ''
                  }
                }}>{imageBusy ? 'Saving images…' : 'Upload images'}</button>
              </div>
              {imageError && <p role="alert" className="text-sm text-red-700">{imageError}</p>}
              {imageMessage && <p role="status" className="text-sm text-green-700">{imageMessage}</p>}
            </div>
            <button disabled={imageBusy} className="bg-[#6FAF3D] hover:bg-[#5F9B34] text-white px-4 py-2 rounded-md transition-colors focus:outline-none focus:ring-2 focus:ring-offset-2 focus:ring-[#4DB6E2] disabled:opacity-50">Save Changes</button>
          </form>
        )}
      </main>
    </div>
  )
}
