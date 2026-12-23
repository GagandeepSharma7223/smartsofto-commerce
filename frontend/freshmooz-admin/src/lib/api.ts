import { getValidTokenOrLogout, isJwtExpired, logout } from '@/lib/auth'

function resolveApiBase() {
  const configured = process.env.NEXT_PUBLIC_API_BASE?.trim()
  if (configured) return configured

  if (typeof window !== 'undefined') {
    const host = window.location.hostname.toLowerCase()
    if (host === 'localhost' || host === '127.0.0.1') {
      return 'http://localhost:5079'
    }

    return 'https://api.smartsofto.com'
  }

  return 'https://api.smartsofto.com'
}

const API_BASE = resolveApiBase()
const STORE_API_BASE = process.env.NEXT_PUBLIC_STORE_API_BASE || ''
const PRODUCTS_ENDPOINT = process.env.NEXT_PUBLIC_PRODUCTS_ENDPOINT || '/api/Products'
const IMAGE_BASE = process.env.NEXT_PUBLIC_IMAGE_BASE || '/media'
const DEBUG_FETCH = process.env.NEXT_DEBUG_FETCH === '1'
const CHECKOUT_ENDPOINT = process.env.NEXT_PUBLIC_CHECKOUT_ENDPOINT || '/api/Orders'
const CART_PRICE_ENDPOINT = process.env.NEXT_PUBLIC_CART_PRICE_ENDPOINT || '/api/Orders/price'

export function resolveUrl(path: string) {
  if (/^https?:/i.test(path)) return path
  const base = API_BASE.replace(/\/+$/, '')
  return base + (path.startsWith('/') ? '' : '/') + path
}

export type DeliveryZoneSettings = {
  id?: number | null
  name: string
  isActive: boolean
  minimumOrder: number
  deliveryCharge: number
  priority?: { window?: string | null; minimumMinutes?: number | null; maximumMinutes?: number | null; below199: number; below399: number; below599: number } | null
  gstTreatment?: string
  serviceGstRate?: number | null
  sacCode?: string | null
  freeDeliveryThreshold: number | null
  pinCodes: string[]
}

type DeliverySettings = { version: string; zones: DeliveryZoneSettings[] }

export async function apiAdminDeliveryZones(token: string, settings?: DeliverySettings): Promise<DeliverySettings> {
  const res = await fetch(resolveUrl('/api/admin/delivery/zones'), {
    method: settings ? 'PUT' : 'GET',
    headers: { ...authHeaders(token), ...(settings ? { 'Content-Type': 'application/json' } : {}) },
    body: settings ? JSON.stringify(settings) : undefined,
    cache: 'no-store',
  })
  if (!res.ok) {
    const message = res.headers.get('content-type')?.includes('text/plain') ? await res.text() : ''
    throw new Error(message || (settings ? 'Could not save delivery zones.' : 'Could not load delivery zones.'))
  }
  return res.json()
}

export type PromotionCampaign = {
  id?: number
  archivedUtc?: string | null
  code: string
  kind: number
  isActive: boolean
  firstOrderOnly: boolean
  restrictHousehold: boolean
  restrictDeliveryPhone?: boolean
  value: number
  minimumOrder: number
  maximumDiscount: number | null
  startsUtc: string | null
  endsUtc: string | null
  campaignLimit: number | null
  customerLimit: number | null
  deliveryZoneId: number | null
  productGroupId: number | null
  categoryId: number | null
}

type PromotionOption = { id: number; name: string }
export type PromotionSettings = {
  deliveryPhoneRestrictionReady?: boolean
  introductoryReady: boolean
  zones: PromotionOption[]
  groups: PromotionOption[]
  categories: PromotionOption[]
  campaigns: {
    campaign: PromotionCampaign & { id: number }; hasHistory: boolean; reserved: number; captured: number; completed: number
    available: number | null; expenditure: number; waivedOrders: number
  }[]
}

export type PromotionHistory = {
  redemptions: {
    id: number; clientId: number; checkoutId: string | null; orderId: number | null; state: number; createdUtc: string
    releasedUtc: string | null; releasedByUserId: string | null; discount: number; freeDelivery: boolean; exceptionId: number | null
  }[]
  exceptions: {
    id: number; clientId: number; approvedByUserId: string; reason: string; createdUtc: string; expiresUtc: string
  }[]
}

export async function apiPromotions<T>(token: string, path = '', method = 'GET', data?: unknown): Promise<T> {
  const response = await fetch(resolveUrl(`/api/admin/promotions${path}`), {
    method, headers: { ...authHeaders(token), ...(data === undefined ? {} : { 'Content-Type': 'application/json' }) },
    body: data === undefined ? undefined : JSON.stringify(data), cache: 'no-store',
  })
  if (!response.ok) {
    const message = response.headers.get('content-type')?.includes('text/plain') ? await response.text() : ''
    throw new Error(message || 'Could not complete the promotion request.')
  }
  return response.status === 204 ? undefined as T : response.json()
}

function authHeaders(token?: string) {
  const t = token || getValidTokenOrLogout()
  if (!t) throw new Error('Not authenticated')
  if (token && isJwtExpired(token)) {
    if (typeof window !== 'undefined') logout()
    throw new Error('Not authenticated')
  }
  return { Authorization: `Bearer ${t}` }
}

function resolveStoreUrl(path: string) {
  if (/^https?:/i.test(path)) return path
  const base = (STORE_API_BASE || API_BASE).replace(/\/+$/, '')
  return base + (path.startsWith('/') ? '' : '/') + path
}

export function resolveImagePath(fileName?: string | null): string | undefined {
  if (!fileName) return undefined
  if (/^https?:/i.test(fileName)) return fileName
  const base = (IMAGE_BASE || '').replace(/\/+$/, '')
  const file = String(fileName).replace(/^\/+/, '')
  if (!base) return '/' + file
  return base + '/' + file
}

function slugify(s: string) {
  return s
    .toLowerCase()
    .replace(/[^a-z0-9\s-]/g, '')
    .trim()
    .replace(/\s+/g, '-')
}

export type ApiProduct = {
  id: string
  slug: string
  name: string
  price: number
  currency: string
  description: string
  image?: string
}

export async function fetchProducts(): Promise<ApiProduct[]> {
  const url = resolveUrl(PRODUCTS_ENDPOINT)
  if (DEBUG_FETCH) console.log('[products] fetching', url)
  const res = await fetch(url, DEBUG_FETCH ? { cache: 'no-store' } : { next: { revalidate: 60 } })
  if (!res.ok) throw new Error('Failed to fetch products from ' + url)
  const data = await res.json()
  if (Array.isArray(data) && data.length && (data[0].slug || data[0].Slug)) {
    return data.map((p: any) => ({
      id: p.id ?? p.Id,
      slug: p.slug ?? p.Slug,
      name: p.name ?? p.Name,
      price: Number(p.price ?? p.Price ?? 0),
      currency: (p.currency ?? p.Currency) || 'INR',
      description: p.description ?? p.Description ?? '',
      image: resolveImagePath(p.image ?? p.imageUrl ?? p.imageFileName ?? p.ImageFileName)
    }))
  }
  return (data || []).map((p: any) => ({
    id: String(p.id ?? p.Id),
    slug: (p.sku ?? p.SKU) ? slugify(String(p.sku ?? p.SKU)) : slugify(String(p.name ?? p.Name)) + '-' + (p.id ?? p.Id),
    name: String(p.name ?? p.Name),
    price: Number(p.price ?? p.Price ?? 0),
    currency: 'INR',
    description: String(p.description ?? p.Description ?? ''),
    image: resolveImagePath(p.image ?? p.imageUrl ?? p.imageFileName ?? p.ImageFileName)
  }))
}

export async function fetchProduct(slug: string): Promise<ApiProduct | null> {
  try {
    const list = await fetchProducts()
    return list.find(p => p.slug === slug) || null
  } catch (e) {
    const url = resolveUrl('/products/' + slug)
    const res = await fetch(url, DEBUG_FETCH ? { cache: 'no-store' } : { next: { revalidate: 60 } })
    if (res.status === 404) return null
    if (!res.ok) throw new Error('Failed to fetch product')
    return res.json()
  }
}

export type CartLine = { productId: string | number; qty: number }

export async function priceCart(items: CartLine[]) {
  const url = resolveStoreUrl(CART_PRICE_ENDPOINT)
  const res = await fetch(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ items })
  })
  if (!res.ok) throw new Error('Failed to price cart')
  return res.json()
}

export async function checkout(payload: { email?: string | null; name?: string; address?: string; items: CartLine[] }) {
  const url = resolveStoreUrl(CHECKOUT_ENDPOINT)
  const request = (() => {
    const items = (payload && Array.isArray(payload.items) ? payload.items : []).map((i: any) => ({
      productId: Number(i.productId ?? i.id ?? 0),
      quantity: Number(i.qty ?? i.quantity ?? 0)
    }))
    const shipping = (payload as any).shippingAddress
    const billing = (payload as any).billingAddress
    return {
      name: (payload as any).name,
      email: (payload as any).email,
      phone: (payload as any).phone,
      address: (payload as any).address,
      items, // single array for products
      CustomerName: (payload as any).name,
      Email: (payload as any).email,
      Phone: (payload as any).phone,
      Address: (payload as any).address,
      ShippingAddress: shipping,
      BillingAddress: billing
    }
  })()
  const res = await fetch(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(request)
  })
  if (res.status === 404) throw new Error('Checkout endpoint not found. Set NEXT_PUBLIC_CHECKOUT_ENDPOINT to your API route, e.g. /api/Orders')
  if (!res.ok) throw new Error('Checkout failed')
  return res.json()
}

export async function apiLogin(username: string, password: string) {
  const url = resolveUrl('/api/Auth/login')
  const res = await fetch(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ username, password })
  })
  if (!res.ok) throw new Error('Invalid username or password')
  return res.json()
}

export async function apiRegister(input: { username: string; email: string; password: string; firstName?: string; lastName?: string }) {
  const url = resolveUrl('/api/Auth/register')
  const res = await fetch(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({
      username: input.username,
      email: input.email,
      password: input.password,
      firstName: input.firstName || '',
      lastName: input.lastName || '',
      role: 'User'
    })
  })
  if (!res.ok) throw new Error('Registration failed')
  return res.json()
}

export async function apiForgotPassword(email: string) {
  const url = resolveUrl('/api/Auth/forgot-password')
  const res = await fetch(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ email })
  })
  if (!res.ok) {
    const text = await res.text().catch(() => '')
    throw new Error(text || 'Failed to send reset link')
  }
  return res.json()
}

export async function apiResetPassword(input: { email: string; token: string; newPassword: string }) {
  const url = resolveUrl('/api/Auth/reset-password')
  const res = await fetch(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({
      email: input.email,
      token: input.token,
      newPassword: input.newPassword
    })
  })
  if (!res.ok) {
    const data = await res.json().catch(() => null)
    const message = data?.message || 'Reset failed'
    const errors = Array.isArray(data?.errors) ? data.errors.join(', ') : ''
    throw new Error(errors ? `${message}: ${errors}` : message)
  }
  return res.json()
}
// Admin: create product in InventoryManagement.API
export type StorefrontProductSettings = {
  storefrontProductGroupId: number | null
  packLabel: string | null
  isOnlineApproved: boolean
}

export type StorefrontGroupInput = {
  displayName: string; storefrontCategoryId: number; description: string; ingredients: string
  allergens: string; nutrition: string; storageInstructions: string; featuredRank: number | null
}
export type StorefrontGroup = { id: number } & {
  [K in keyof StorefrontGroupInput]: StorefrontGroupInput[K] | null
}
export type StorefrontGroupVariant = {
  id: number; name: string; sku: string; description?: string | null; packLabel?: string | null
  isOnlineApproved: boolean; isActive: boolean
}

export type StorefrontCategoryInput = { name: string; slug: string; description: string; sortOrder: number;
  isActive: boolean; showOnHomepage: boolean; representativeProductGroupId: number | null }
export type AdminStorefrontCategory = Omit<StorefrontCategoryInput, 'description'> & { id: number; description: string | null }

async function storefrontAdminRequest<T>(token: string, path: string, method = 'GET', data?: StorefrontGroupInput | StorefrontCategoryInput): Promise<T> {
  const response = await fetch(resolveUrl(`/api/admin/${path}`), {
    method, cache: 'no-store', headers: { ...authHeaders(token), ...(data ? { 'Content-Type': 'application/json' } : {}) },
    body: data ? JSON.stringify(data) : undefined,
  })
  if (!response.ok) {
    const detail = response.headers.get('Content-Type')?.includes('text/plain') ? await response.text() : ''
    throw new Error(detail || 'Could not save or load the storefront settings. Check the fields and try again.')
  }
  return response.status === 204 ? undefined as T : response.json()
}

export const apiListStorefrontGroups = (token: string) => storefrontAdminRequest<StorefrontGroup[]>(token, 'storefront-product-groups')
export const apiGetStorefrontGroup = (token: string, id: number) => storefrontAdminRequest<{group: StorefrontGroup; variants: StorefrontGroupVariant[]}>(token, `storefront-product-groups/${id}`)
export const apiSaveStorefrontGroup = (token: string, data: StorefrontGroupInput, id?: number) => id
  ? storefrontAdminRequest<void>(token, `storefront-product-groups/${id}`, 'PUT', data)
  : storefrontAdminRequest<StorefrontGroup>(token, 'storefront-product-groups', 'POST', data)
export const apiListStorefrontCategories = (token: string) => storefrontAdminRequest<AdminStorefrontCategory[]>(token, 'storefront-categories')
export const apiSaveStorefrontCategory = (token: string, data: StorefrontCategoryInput, id?: number) => id
  ? storefrontAdminRequest<void>(token, `storefront-categories/${id}`, 'PUT', data)
  : storefrontAdminRequest<AdminStorefrontCategory>(token, 'storefront-categories', 'POST', data)

export async function apiCreateProduct(payload: {
  name: string
  description?: string
  sku: string
  price: number
  costPrice: number
  gstRate?: number
  hsnCode?: string
  quantity: number
  type: number
  unit: number
  imageFileName?: string
  isLooseQuantity?: boolean
} & StorefrontProductSettings, token?: string) {
  const url = resolveUrl('/api/Products')
  const res = await fetch(url, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      ...authHeaders(token)
    },
    body: JSON.stringify({
      name: payload.name,
      description: payload.description || '',
      sku: payload.sku,
      price: payload.price,
      costPrice: payload.costPrice,
      gstRate: payload.gstRate ?? 0,
      hsnCode: payload.hsnCode?.trim() || null,
      quantity: payload.quantity,
      type: payload.type,
      unit: payload.unit,
      imageFileName: payload.imageFileName || null,
      isLooseQuantity: Boolean(payload.isLooseQuantity),
      storefrontProductGroupId: payload.storefrontProductGroupId,
      packLabel: payload.packLabel,
      isOnlineApproved: payload.isOnlineApproved
    })
  })
  if (!res.ok) throw new Error(res.status === 409 ? await res.text() : 'Failed to create product')
  return res.json()
}

export async function apiGetProduct(id: string | number, token: string) {
  const url = resolveUrl(`/api/Products/${id}`)
  const res = await fetch(url, { cache: 'no-store', headers: authHeaders(token) })
  if (!res.ok) throw new Error('Failed to fetch product')
  return res.json()
}

export type ProductGalleryImage = { id: string; url: string; sortOrder: number; isPrimary: boolean }

async function changeProductImages(id: string, token: string, options: RequestInit, imageId?: string): Promise<ProductGalleryImage[]> {
  const route = `/api/Products/${id}/images${imageId ? '/' + imageId : ''}`
  const response = await fetch(resolveUrl(route), { ...options, headers: { ...authHeaders(token), ...options.headers } })
  if (!response.ok) {
    const problem = await response.json().catch(() => null)
    throw new Error(problem?.detail || (response.status === 413 ? 'This upload exceeds the server size limit.' : 'Could not update product images.'))
  }
  return response.json()
}

export function apiUploadProductImages(id: string, token: string, files: File[]) {
  const body = new FormData()
  files.forEach(file => body.append('files', file))
  return changeProductImages(id, token, { method: 'POST', body })
}

export function apiOrderProductImages(id: string, token: string, orderedImageIds: string[], primaryImageId: string) {
  return changeProductImages(id, token, {
    method: 'PUT', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ orderedImageIds, primaryImageId })
  })
}

export function apiRemoveProductImage(id: string, token: string, imageId: string) {
  return changeProductImages(id, token, { method: 'DELETE' }, imageId)
}

export async function apiUpdateProduct(id: string | number, payload: any, token?: string, expectedQuantity?: number) {
  const query = expectedQuantity === undefined ? '' : `?expectedQuantity=${encodeURIComponent(expectedQuantity)}`
  const url = resolveUrl(`/api/Products/${id}${query}`)
  const res = await fetch(url, {
    method: 'PUT',
    headers: {
      'Content-Type': 'application/json',
      ...authHeaders(token)
    },
    body: JSON.stringify(payload)
  })
  if (!res.ok) throw new Error(res.status === 409 ? await res.text() : 'Failed to update product')
  return true
}

export async function apiDeleteProduct(id: string | number, token?: string) {
  const url = resolveUrl(`/api/Products/${id}`)
  const res = await fetch(url, {
    method: 'DELETE',
    headers: {
      ...authHeaders(token)
    }
  })
  if (!res.ok) {
    const message = await res.text().catch(() => '')
    throw new Error(message || 'Failed to delete product')
  }
  return true
}

export async function apiArchiveProduct(id: string | number, token?: string) {
  const res = await fetch(resolveUrl(`/api/Products/${id}/archive`), {
    method: 'PUT',
    headers: {
      ...authHeaders(token)
    }
  })
  if (!res.ok) {
    const message = await res.text().catch(() => '')
    throw new Error(message || 'Failed to archive product')
  }
  return true
}

export async function apiRestoreProduct(id: string | number, token?: string) {
  const res = await fetch(resolveUrl(`/api/Products/${id}/restore`), {
    method: 'PUT',
    headers: {
      ...authHeaders(token)
    }
  })
  if (!res.ok) {
    const message = await res.text().catch(() => '')
    throw new Error(message || 'Failed to restore product')
  }
  return true
}


export type AdminProduct = {
  id: number
  name: string
  description?: string
  sku?: string
  price: number
  quantity: number
  imageFileName?: string
  unit?: number
  isLooseQuantity?: boolean
}

export async function apiAdminProducts(token?: string): Promise<AdminProduct[]> {
  const res = await fetch(resolveUrl('/api/Products'), {
    cache: 'no-store',
    headers: {
      ...authHeaders(token)
    }
  })
  if (!res.ok) throw new Error('Failed to load products')
  const data = await res.json()
  return (data || []).map((p: any) => ({
    id: Number(p.id ?? p.Id),
    name: String(p.name ?? p.Name),
    description: p.description ?? p.Description ?? undefined,
    sku: p.sku ?? p.SKU ?? undefined,
    price: Number(p.price ?? p.Price ?? 0),
    quantity: Number(p.quantity ?? p.Quantity ?? 0),
    imageFileName: p.imageFileName ?? p.ImageFileName ?? undefined,
    unit: p.unit ?? p.Unit ?? undefined,
    isLooseQuantity: Boolean(p.isLooseQuantity ?? p.IsLooseQuantity ?? false)
  }))
}

export type AdminPriceLine = { productId: number; quantity: number; unitPrice?: number; discountAmount?: number }

export type AdminPriceItem = { productId: number; productName?: string; quantity: number; unitPrice: number; discountAmount: number; lineTotal: number }
export type AdminPriceResponse = { totalItems: number; subtotal: number; discountTotal: number; total: number; items: AdminPriceItem[] }

export type AdminCreateOrderPayload = {
  clientId: number
  name: string
  email: string
  phone: string
  items: AdminPriceLine[]
  CustomerName: string
  Email: string
  Phone: string
  ShippingAddressId: number
  orderDate: string
  notes: string
  initialOrderStatus?: number
  paymentMethod?: number
  paymentAmount?: number
  paymentDate?: string
  applyCreditAmount?: number
}

export async function apiAdminPriceOrder(items: AdminPriceLine[], token?: string): Promise<AdminPriceResponse> {
  const res = await fetch(resolveUrl('/api/Orders/price'), {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      ...authHeaders(token)
    },
    body: JSON.stringify({ items })
  })
  if (!res.ok) throw new Error('Failed to price order')
  return res.json()
}

const pendingFinancialOperations = new Map<string, string>()

async function postFinancialOperation(path: string, payload: unknown, token?: string, resourceId?: number) {
  const body = JSON.stringify(payload)
  // Keep the key after an uncertain response even if the operator edits the form before retrying.
  const storageKey = `commerce-financial:${path}:${resourceId ?? ''}`
  let operationId = pendingFinancialOperations.get(storageKey)
  try { operationId ??= sessionStorage.getItem(storageKey) ?? undefined } catch { /* storage may be unavailable */ }
  operationId ??= crypto.randomUUID()
  pendingFinancialOperations.set(storageKey, operationId)
  try { sessionStorage.setItem(storageKey, operationId) } catch { /* retain the in-memory key */ }
  const response = await fetch(resolveUrl(path), {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      'Idempotency-Key': operationId,
      ...authHeaders(token)
    },
    body
  })
  if (response.ok) {
    await response.clone().text()
    pendingFinancialOperations.delete(storageKey)
    try { sessionStorage.removeItem(storageKey) } catch { /* storage may be unavailable */ }
  }
  return response
}

export async function apiAdminCreateOrder(payload: AdminCreateOrderPayload, token?: string) {
  const res = await postFinancialOperation('/api/Orders', payload, token)
  if (!res.ok) {
    const text = await res.text().catch(() => '')
    throw new Error(text || 'Failed to create order')
  }
  return res.json()
}

// --- Admin APIs (separate admin routes) ---

export type AdminDashboardSummary = {
  productsCount: number
  ordersCount: number
  revenue7d: number
  revenue30d: number
  unpaidInvoices: number
  partiallyPaidInvoices: number
}

export async function apiAdminDashboard(): Promise<AdminDashboardSummary> {
  const res = await fetch(resolveUrl('/api/admin/dashboard'), { cache: 'no-store', headers: authHeaders() })
  if (!res.ok) throw new Error('Failed to load dashboard')
  return res.json()
}

export type AdminOrder = {
  id: number
  orderDate?: string
  orderNumber?: string
  clientId?: number
  clientName?: string
  productId?: number
  productName?: string
  quantity: number
  unitPrice: number
  totalAmount: number
  adjustmentTotal?: number
  adjustedTotalAmount?: number
  adjustmentCount?: number
  status: string
  paymentMethod?: string
  invoiceStatus?: string
  amountPaid?: number
  appliedCreditAmount?: number
  settledAmount?: number
  createdAt?: string
  updatedAt?: string
  remainingAmount?: number
  deliveryMethod?: string | null
  hasDeliveryIssue: boolean
  hasActiveCancellation: boolean
  activeCancellationState?: number | null
  latestRefundIntentState?: number | null
  latestProviderRefundStatus?: number | null
}

import { fulfillmentStatusLabels } from './order-fulfillment'

const INVOICE_STATUS_LABELS: Record<number, string> = {
  1: 'Unpaid',
  2: 'Paid',
  3: 'PartiallyPaid'
}

const PAYMENT_METHOD_LABELS: Record<number, string> = {
  1: 'Cash',
  2: 'UPI',
  3: 'Cheque',
  4: 'Razorpay'
}

export function paymentMethodLabel(value: unknown): string | undefined {
  const key = String(value ?? '').trim().toLowerCase()
  return PAYMENT_METHOD_LABELS[Number(key)] ?? Object.values(PAYMENT_METHOD_LABELS).find(label => label.toLowerCase() === key)
}

function toLabel(value: unknown, labels: Record<number, string>, fallback = '-'): string {
  if (typeof value === 'string') {
    const trimmed = value.trim()
    const n = Number(trimmed)
    if (Number.isFinite(n) && labels[n]) return labels[n]
    return trimmed || fallback
  }
  const n = Number(value)
  return Number.isFinite(n) && labels[n] ? labels[n] : fallback
}

export async function apiAdminOrders(status?: string, cancellationsOnly = false): Promise<AdminOrder[]> {
  const params = new URLSearchParams()
  if (status) params.set('status', status)
  if (cancellationsOnly) params.set('cancellationsOnly', 'true')
  const qs = params.size ? `?${params}` : ''
  const res = await fetch(resolveUrl(`/api/admin/orders${qs}`), {
    cache: 'no-store',
    headers: authHeaders()
  })
  if (!res.ok) throw new Error('Failed to load orders')
  const data = await res.json()
  return (data || []).map((o: any) => ({
    id: Number(o.id ?? o.Id),
    orderNumber: o.orderNumber ?? o.OrderNumber ?? undefined,
    clientId: o.clientId ?? o.ClientId ?? undefined,
    clientName: o.clientName ?? o.ClientName ?? undefined,
    productId: o.productId ?? o.ProductId ?? undefined,
    productName: o.productName ?? o.ProductName ?? undefined,
    quantity: Number(o.quantity ?? o.Quantity ?? 0),
    unitPrice: Number(o.unitPrice ?? o.UnitPrice ?? 0),
    totalAmount: Number(o.totalAmount ?? o.TotalAmount ?? 0),
    adjustmentTotal: Number(o.adjustmentTotal ?? o.AdjustmentTotal ?? 0),
    adjustedTotalAmount: Number(o.adjustedTotalAmount ?? o.AdjustedTotalAmount ?? (o.totalAmount ?? o.TotalAmount ?? 0)),
    adjustmentCount: Number(o.adjustmentCount ?? o.AdjustmentCount ?? 0),
    status: toLabel(o.status ?? o.Status, fulfillmentStatusLabels, 'Pending'),
    deliveryMethod: o.deliveryMethod,
    hasDeliveryIssue: o.hasDeliveryIssue === true,
    hasActiveCancellation: o.hasActiveCancellation === true,
    activeCancellationState: o.activeCancellationState,
    latestRefundIntentState: o.latestRefundIntentState,
    latestProviderRefundStatus: o.latestProviderRefundStatus,
    paymentMethod: toLabel(o.paymentMethod ?? o.PaymentMethod, PAYMENT_METHOD_LABELS, '-'),
    invoiceStatus: toLabel(o.invoiceStatus ?? o.InvoiceStatus, INVOICE_STATUS_LABELS, 'Unpaid'),
    amountPaid: Number(o.amountPaid ?? o.AmountPaid ?? 0),
    appliedCreditAmount: Number(o.appliedCreditAmount ?? o.AppliedCreditAmount ?? 0),
    settledAmount: Number(o.settledAmount ?? o.SettledAmount ?? ((o.amountPaid ?? o.AmountPaid ?? 0) + (o.appliedCreditAmount ?? o.AppliedCreditAmount ?? 0))),
    orderDate: o.orderDate ?? o.OrderDate ?? undefined,
    createdAt: o.createdAt ?? o.CreatedAt ?? undefined,
    updatedAt: o.updatedAt ?? o.UpdatedAt ?? undefined,
    remainingAmount: Number(o.remainingAmount ?? o.RemainingAmount ?? 0)
  }))
}

export type AdminCancellation = {
  manualReceipts?: { id: number; number: string; method: number; reference?: string; date: string; amount: number; remaining: number }[]
  manualHistory?: { id: string; paymentInvoiceId: number; reference: string; method: number; amount: number; refundDate: string; confirmedBy: string; confirmedUtc: string; reason: string }[]
  requestedRefund?: number
  message: string
  adminCanInitiate: boolean
  requiresStoppedConfirmation: boolean
  canComplete: boolean
  paymentStatus: number
  refundState: number
  refundableAmount: number | null
  processedRefund: number
  pendingRefund: number
  history: { id: string; state: number; reason: number; comment?: string; decisionNote?: string;
    requestedAtUtc: string; decidedAtUtc?: string; completedAtUtc?: string; decidedByName?: string }[]
}

export async function recordManualRefund(orderId: number, body: {
  requestId: string; paymentInvoiceId: number; amount: number; method: number; refundDate: string
  reference: string; reason: string; confirmed: boolean
}): Promise<AdminCancellation> {
  const res = await fetch(resolveUrl(`/api/admin/orders/${orderId}/manual-refunds`), {
    method: 'POST', headers: { ...authHeaders(), 'Content-Type': 'application/json' }, body: JSON.stringify(body)
  })
  if (!res.ok) throw new Error(res.headers.get('content-type')?.includes('text/plain')
    ? await res.text() : 'Check the refund history before retrying.')
  return res.json()
}

export type ItemRequest = { requestId: string; productId: number; reason?: string; confirmation?: string;
  stopped?: boolean; saleable?: boolean; reject?: boolean }
export type ItemQuote = { product: string; quantity: number; value: number; discountChange: number; deliveryChange: number;
  includedTaxChange: number; remaining: number; refund: number; confirmation: string; approvalRequired: boolean }
export type ItemChanges = {
  lines: { productId: number; productName: string; quantity: number }[]
  canChange: boolean
  pending?: ItemRequest
  history: { action: string; product: string; refund: number; remaining: number; reconciled: boolean; seller: boolean; reason?: string }[]
}

export async function itemCancellation(orderId: number, input?: ItemRequest) {
  const res = await fetch(resolveUrl('/api/Orders/' + orderId + '/items/cancellation'), {
    method: input ? 'POST' : 'GET', cache: 'no-store',
    headers: { ...authHeaders(), ...(input ? { 'Content-Type': 'application/json' } : {}) },
    body: input ? JSON.stringify(input) : undefined
  })
  if (!res.ok) throw new Error(res.headers.get('content-type')?.includes('json')
    ? 'Refresh the order and check the item request.' : await res.text() || 'Cannot review item cancellation.')
  return res.json()
}

export async function apiAdminCancellation(orderId: number, change?: { requestId?: string; body: object }): Promise<AdminCancellation> {
  const path = change ? `/api/admin/orders/${orderId}/cancellation${change.requestId ? `/${change.requestId}` : ''}`
    : `/api/Orders/${orderId}/cancellation`
  const res = await fetch(resolveUrl(path), {
    method: change ? (change.requestId ? 'PUT' : 'POST') : 'GET', cache: 'no-store',
    headers: { ...authHeaders(), ...(change ? { 'Content-Type': 'application/json' } : {}) },
    body: change ? JSON.stringify(change.body) : undefined,
  })
  if (!res.ok) {
    const message = res.headers.get('content-type')?.includes('json')
      ? (await res.json().catch(() => null))?.title : await res.text()
    throw new Error(message || 'Could not load or update cancellation.')
  }
  return res.json()
}

export type AdminOrderRefund = {
  capturedAmount: number | null
  processedAmount: number
  pendingAmount: number
  remainingAmount: number | null
  canRequest: boolean
  submissionEnabled: boolean
  cancellationApproved: boolean
  intents: { id: string; state: number; amount: number | null; providerRefundId?: string; createdUtc: string; lastCheckedUtc?: string }[]
}

export class RefundRequestRejected extends Error {}

export type PaymentException = {
  requestedPaise?: number; pendingPaise: number; refundedPaise: number; hasFailedRefund: boolean
  id: string; createdUtc: string; amountPaise: number; status: string; customer?: string
  orderId?: number; paymentId?: string; gatewayOrderId?: string; orderNumber?: string
  history: { action: string; outcome: string; createdUtc: string; actorId: string }[]
}

export async function paymentExceptions(search: string, resolved: boolean, offset: number, signal: AbortSignal): Promise<PaymentException[]> {
  const query = new URLSearchParams({ search, resolved: String(resolved), offset: String(offset) })
  const res = await fetch(resolveUrl('/api/admin/payment-exceptions?' + query), { cache: 'no-store', headers: authHeaders(), signal })
  if (!res.ok) throw new Error('Could not load payment exceptions.')
  return res.json()
}

export async function resolvePayment(id: string, operation: 'check' | 'retry' | 'financialReview' | 'requestRefund' | 'release') {
  const res = await fetch(resolveUrl('/api/admin/payment-exceptions/' + encodeURIComponent(id) + '/' + operation),
    { method: 'POST', headers: authHeaders() })
  if (!res.ok) throw new Error(res.status === 400 && res.headers.get('content-type')?.includes('text/plain')
    ? await res.text() : 'Review the latest payment status before continuing.')
  return res.json() as Promise<{ status: string; orderId?: number }>
}

export async function apiAdminRefunds(orderId: number, change?: { requestId: string; amount: number | null; reason: string }, recheckId?: string): Promise<AdminOrderRefund> {
  const path = `/api/admin/orders/${orderId}/refunds`
  if (recheckId) {
    const result = await fetch(resolveUrl(`${path}/${recheckId}/recheck`), { method: 'PUT', headers: authHeaders() })
    if (!result.ok) throw new Error('Could not schedule a refund recheck. Refresh the order and try again.')
  }
  const result = await fetch(resolveUrl(path), {
    method: change ? 'POST' : 'GET', cache: 'no-store',
    headers: { ...authHeaders(), ...(change ? { 'Content-Type': 'application/json' } : {}) },
    body: change ? JSON.stringify(change) : undefined,
  })
  if (!result.ok) {
    const message = result.headers.get('content-type')?.includes('json')
      ? (await result.json().catch(() => null))?.title : await result.text()
    if (change && result.status === 400) throw new RefundRequestRejected(message || 'Check the refund reason and amount.')
    throw new Error(message || 'Could not load or save the refund request.')
  }
  return result.json()
}

export async function apiAdminUpdateOrderStatus(id: number, status: string, token?: string) {
  const statusValue = Object.keys(fulfillmentStatusLabels).find(key => fulfillmentStatusLabels[Number(key)] === status)
  if (!statusValue) throw new Error('Invalid order status.')

  const res = await fetch(resolveUrl(`/api/admin/orders/${id}/status`), {
    method: 'PUT',
    headers: {
      'Content-Type': 'application/json',
      ...authHeaders(token)
    },
    body: JSON.stringify(Number(statusValue))
  })
  if (!res.ok) {
    const message = await res.text().catch(() => '')
    throw new Error(message || 'Failed to update order status')
  }
  return res.json()
}

export type Assignment = { id: number; method: string; actorId: string; actorName?: string; createdUtc: string; actualCost: number | null; details?: Record<string, string | null> }

export async function apiHandover(id: number, input?: object): Promise<Assignment[]> {
  const res = await fetch(resolveUrl(`/api/admin/orders/${id}/handover`), {
    method: input ? 'PUT' : 'GET', cache: 'no-store',
    headers: { 'Content-Type': 'application/json', ...authHeaders() },
    body: input ? JSON.stringify(input) : undefined
  })
  if (!res.ok) throw new Error(await res.text() || 'Refresh the delivery assignment.')
  return input ? [] : res.json()
}

export async function apiAdminRecordDeliveryBooking(id: number, reference: string, bookedAt?: string) {
  const res = await fetch(resolveUrl(`/api/admin/orders/${id}/delivery-booking`), {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json', ...authHeaders() },
    body: JSON.stringify({ reference, bookedAt })
  })
  if (!res.ok) throw new Error(await res.text() || 'Failed to record delivery booking.')
}

export type AdminOrderDetailItem = {
  id: number
  productId: number
  productName?: string
  sku?: string
  quantity: number
  unitPrice: number
  discountAmount: number
  lineTotal: number
}

export type AdminOrderPayment = {
  isReceipt: boolean
  invoiceId: number
  invoiceNumber: string
  amount: number
  paymentMethod?: string
  isRecordedPayment?: boolean
  paymentInstrument?: string
  status: number
  referenceNumber?: string
  note?: string
  invoiceDate?: string
  createdAt?: string
}

export type AdminOrderDetailAdjustment = {
  id: number
  invoiceId?: number
  invoiceNumber?: string
  type: string
  amount: number
  reason: string
  note?: string
  createdUtc?: string
}

export type AdminOrderDetail = {
  id: number
  orderNumber: string
  orderDate?: string
  createdAt?: string
  updatedAt?: string
  status: string
  deliveryBooking?: { reference: string; bookedAtUtc: string } | null
  statusHistory: { previousStatus: string; newStatus: string; changedAtUtc: string; changedByUserId?: string; changedByName?: string }[]
  notes?: string
  clientId: number
  clientName?: string
  clientEmail?: string
  clientPhone?: string
  shippingAddress?: ClientAddressInput | null
  billingAddress?: ClientAddressInput | null
  items: AdminOrderDetailItem[]
  delivery?: { method?: string; window?: string; deliveryCharge: number; includedGst: number; gstTreatment?: string
    taxLines: { amount: number; gstRate: number; sacCode?: string; cgstAmount: number; sgstAmount: number; igstAmount: number }[] }
  totalAmount: number
  adjustmentTotal: number
  adjustedTotalAmount: number
  merchandiseSubtotal?: number | null
  merchandiseDiscount?: number | null
  couponCode?: string | null
  merchandiseCgst?: number
  merchandiseSgst?: number
  merchandiseIgst?: number
  billingSameAsShipping?: boolean
  amountPaid: number
  appliedCreditAmount: number
  settledAmount: number
  balanceDue: number
  invoiceId?: number
  invoiceNumber?: string
  invoiceDate?: string
  invoiceStatus: string
  paymentMethod?: string
  payments: AdminOrderPayment[]
  downloadableInvoiceId?: number
  manualRefunded: number
  refunds: { reference: string; amount: number; status: 'pending' | 'failed' | 'processed'; observedUtc: string }[]
  adjustments: AdminOrderDetailAdjustment[]
}

export async function apiAdminOrderDetails(id: number, token?: string): Promise<AdminOrderDetail> {
  const res = await fetch(resolveUrl(`/api/Orders/${id}`), {
    cache: 'no-store',
    headers: authHeaders(token)
  })
  if (!res.ok) throw new Error('Failed to load order details')
  const o = await res.json()
  return {
    id: Number(o.id ?? o.Id),
    orderNumber: String(o.orderNumber ?? o.OrderNumber ?? ''),
    orderDate: o.orderDate ?? o.OrderDate ?? undefined,
    createdAt: o.createdAt ?? o.CreatedAt ?? undefined,
    updatedAt: o.updatedAt ?? o.UpdatedAt ?? undefined,
    status: toLabel(o.status ?? o.Status, fulfillmentStatusLabels, 'Pending'),
    deliveryBooking: o.deliveryBooking,
    statusHistory: (o.statusHistory ?? []).map((change: { previousStatus: unknown; newStatus: unknown; changedAtUtc: string; changedByUserId?: string }) => ({
      ...change,
      previousStatus: toLabel(change.previousStatus, fulfillmentStatusLabels),
      newStatus: toLabel(change.newStatus, fulfillmentStatusLabels),
    })),
    notes: o.notes ?? o.Notes ?? undefined,
    clientId: Number(o.clientId ?? o.ClientId ?? 0),
    clientName: o.clientName ?? o.ClientName ?? undefined,
    clientEmail: o.clientEmail ?? o.ClientEmail ?? undefined,
    clientPhone: o.clientPhone ?? o.ClientPhone ?? undefined,
    shippingAddress: o.shippingAddress ?? o.ShippingAddress ?? null,
    billingAddress: o.billingAddress ?? o.BillingAddress ?? null,
    items: (o.items ?? o.Items ?? []).map((item: any) => ({
      id: Number(item.id ?? item.Id ?? 0),
      productId: Number(item.productId ?? item.ProductId ?? 0),
      productName: item.productName ?? item.ProductName ?? undefined,
      sku: item.sku ?? item.Sku ?? item.SKU ?? undefined,
      quantity: Number(item.quantity ?? item.Quantity ?? 0),
      unitPrice: Number(item.unitPrice ?? item.UnitPrice ?? 0),
      discountAmount: Number(item.discountAmount ?? item.DiscountAmount ?? 0),
      lineTotal: Number(item.lineTotal ?? item.LineTotal ?? 0),
    })),
    delivery: o.delivery,
    merchandiseSubtotal: o.merchandiseSubtotal,
    merchandiseDiscount: o.merchandiseDiscount,
    couponCode: o.couponCode,
    merchandiseCgst: o.merchandiseCgst,
    merchandiseSgst: o.merchandiseSgst,
    merchandiseIgst: o.merchandiseIgst,
    billingSameAsShipping: o.billingSameAsShipping,
    totalAmount: Number(o.totalAmount ?? o.TotalAmount ?? 0),
    adjustmentTotal: Number(o.adjustmentTotal ?? o.AdjustmentTotal ?? 0),
    adjustedTotalAmount: Number(o.adjustedTotalAmount ?? o.AdjustedTotalAmount ?? o.totalAmount ?? o.TotalAmount ?? 0),
    amountPaid: Number(o.amountPaid ?? o.AmountPaid ?? 0),
    appliedCreditAmount: Number(o.appliedCreditAmount ?? o.AppliedCreditAmount ?? 0),
    settledAmount: Number(o.settledAmount ?? o.SettledAmount ?? 0),
    balanceDue: Number(o.balanceDue ?? o.BalanceDue ?? 0),
    invoiceId: o.invoiceId ?? o.InvoiceId ?? undefined,
    invoiceNumber: o.invoiceNumber ?? o.InvoiceNumber ?? undefined,
    invoiceDate: o.invoiceDate ?? o.InvoiceDate ?? undefined,
    invoiceStatus: toLabel(o.invoiceStatus ?? o.InvoiceStatus, INVOICE_STATUS_LABELS, 'Unpaid'),
    paymentMethod: toLabel(o.paymentMethod ?? o.PaymentMethod, PAYMENT_METHOD_LABELS, '-'),
    payments: (o.payments ?? o.Payments ?? []).map((p: any) => ({
      isReceipt: !!p.isReceipt,
      invoiceId: Number(p.invoiceId ?? p.InvoiceId ?? 0),
      invoiceNumber: String(p.invoiceNumber ?? p.InvoiceNumber ?? ''),
      amount: Number(p.amount ?? p.Amount ?? 0),
      paymentMethod: paymentMethodLabel(p.paymentMethod ?? p.PaymentMethod),
      isRecordedPayment: p.isRecordedPayment,
      paymentInstrument: p.paymentInstrument ?? undefined,
      status: Number(p.status ?? p.Status ?? 0),
      referenceNumber: p.referenceNumber ?? p.ReferenceNumber ?? undefined,
      note: p.note ?? p.Note ?? undefined,
      invoiceDate: p.invoiceDate ?? p.InvoiceDate ?? undefined,
      createdAt: p.createdAt ?? p.CreatedAt ?? undefined,
    })),
    downloadableInvoiceId: o.downloadableInvoiceId ?? undefined,
    manualRefunded: Number(o.manualRefunded ?? 0),
    refunds: o.refunds ?? [],
    adjustments: (o.adjustments ?? o.Adjustments ?? []).map((a: any) => ({
      id: Number(a.id ?? a.Id ?? 0),
      invoiceId: a.invoiceId ?? a.InvoiceId ?? undefined,
      invoiceNumber: a.invoiceNumber ?? a.InvoiceNumber ?? undefined,
      type: adjustmentLabel(a.type ?? a.Type),
      amount: Number(a.amount ?? a.Amount ?? 0),
      reason: a.reason ?? a.Reason ?? '',
      note: a.note ?? a.Note ?? undefined,
      createdUtc: a.createdUtc ?? a.CreatedUtc ?? undefined,
    })),
  }
}

export type AdminInvoice = {
  isCancelled?: boolean
  id: number
  invoiceNumber: string
  isConsolidated: boolean
  orderId?: number
  orderNumber?: string
  clientName?: string
  amount: number
  paymentMethod: number
  referenceNumber?: string
  status: number
  notes?: string | null
  createdAt?: string
  updatedAt?: string
  orderTotalAmount?: number
  orderAdjustmentTotal?: number
  orderAdjustedTotalAmount?: number
  orderAdjustmentCount?: number
  orderAmountPaid?: number
  orderAppliedCreditAmount?: number
  orderSettledAmount?: number
  orderInvoiceStatus?: number
  presentationPaymentReceived: number
  presentationCreditApplied: number
  presentationPaymentMethod?: number | null
  explicitPaymentAllocationCount: number
}

export async function apiAdminInvoices(filters?: { orderId?: number; orderNumber?: string }, signal?: AbortSignal): Promise<AdminInvoice[]> {
  const params = new URLSearchParams()
  if (filters?.orderId) params.set('orderId', String(filters.orderId))
  const orderNumber = filters?.orderNumber?.trim()
  if (orderNumber) params.set('orderNumber', orderNumber)
  const qs = params.toString() ? `?${params.toString()}` : ''
  const res = await fetch(resolveUrl(`/api/admin/invoices${qs}`), {
    signal,
    cache: 'no-store',
    headers: authHeaders()
  })
  if (!res.ok) throw new Error('Failed to load invoices')
  return res.json()
}

export async function apiGetInvoicesForOrder(orderId: number, token?: string) {
  const res = await fetch(resolveUrl(`/api/Invoices/order/${orderId}`), {
    cache: 'no-store',
    headers: authHeaders(token)
  })
  if (!res.ok) throw new Error('Failed to load invoices for order')
  return res.json()
}
export async function apiAdminCreateInvoice(input: {
  orderId: number
  amount: number
  paymentMethod: number
  referenceNumber?: string
  notes?: string | null
}): Promise<AdminInvoice> {
  const res = await postFinancialOperation('/api/admin/invoices', input, undefined, input.orderId)
  if (!res.ok) throw new Error((await res.text().catch(() => '')) || 'Failed to create invoice')
  return res.json()
}

export async function apiAdminDownloadInvoicePdf(invoiceId: number): Promise<Blob> {
  const res = await fetch(resolveUrl(`/api/admin/invoices/${invoiceId}/pdf`), {
    cache: 'no-store',
    headers: authHeaders()
  })
  if (!res.ok) throw new Error('Failed to download invoice PDF')
  return res.blob()
}


export type OrderAdjustment = {
  id: number
  orderId: number
  invoiceId?: number
  invoiceNumber?: string
  tenantId: number
  type: string
  amount: number
  reason: string
  note?: string | null
  createdUtc: string
}

export type CreateOrderAdjustmentPayload = {
  amount: number
  type?: number
  reason: string
  note?: string
}

const ORDER_ADJUSTMENT_LABELS: Record<number, string> = {
  1: 'Discount',
  2: 'Commercial credit (non-statutory)',
  3: 'Adjustment'
}

function adjustmentLabel(value: unknown) {
  return value === 'CreditNote' ? ORDER_ADJUSTMENT_LABELS[2] : toLabel(value, ORDER_ADJUSTMENT_LABELS)
}

export async function apiAdminOrderAdjustments(orderId: number, token?: string): Promise<OrderAdjustment[]> {
  const res = await fetch(resolveUrl(`/api/admin/orders/${orderId}/adjustments`), {
    cache: 'no-store',
    headers: authHeaders(token)
  })
  if (!res.ok) throw new Error('Failed to load order adjustments')
  const data = await res.json()
  return (data || []).map((a: any) => ({
    id: Number(a.id ?? a.Id),
    orderId: Number(a.orderId ?? a.OrderId),
    invoiceId: a.invoiceId ?? a.InvoiceId ?? undefined,
    invoiceNumber: a.invoiceNumber ?? a.InvoiceNumber ?? undefined,
    tenantId: Number(a.tenantId ?? a.TenantId ?? 0),
    type: adjustmentLabel(a.type ?? a.Type),
    amount: Number(a.amount ?? a.Amount ?? 0),
    reason: a.reason ?? a.Reason ?? '',
    note: a.note ?? a.Note ?? undefined,
    createdUtc: a.createdUtc ?? a.CreatedUtc ?? ''
  }))
}

export async function apiAdminCreateOrderAdjustment(orderId: number, input: CreateOrderAdjustmentPayload, token?: string): Promise<OrderAdjustment> {
  const res = await postFinancialOperation(`/api/admin/orders/${orderId}/adjustments`, input, token)
  if (!res.ok) {
    const message = await res.text().catch(() => '')
    throw new Error(message || 'Failed to create order adjustment')
  }
  const a = await res.json()
  return {
    id: Number(a.id ?? a.Id),
    orderId: Number(a.orderId ?? a.OrderId),
    invoiceId: a.invoiceId ?? a.InvoiceId ?? undefined,
    invoiceNumber: a.invoiceNumber ?? a.InvoiceNumber ?? undefined,
    tenantId: Number(a.tenantId ?? a.TenantId ?? 0),
    type: adjustmentLabel(a.type ?? a.Type),
    amount: Number(a.amount ?? a.Amount ?? 0),
    reason: a.reason ?? a.Reason ?? '',
    note: a.note ?? a.Note ?? undefined,
    createdUtc: a.createdUtc ?? a.CreatedUtc ?? ''
  }
}

export type AdminMonthlyPoint = { month: number; total: number }

export async function apiAdminMonthlyRevenue(year: number): Promise<AdminMonthlyPoint[]> {
  const res = await fetch(resolveUrl('/api/admin/analytics/monthly/' + year), {
    cache: 'no-store',
    headers: authHeaders()
  })
  if (!res.ok) throw new Error('Failed to load monthly revenue')
  return res.json()
}

export async function apiAdminTotalForRange(startDate: string, endDate: string): Promise<number> {
  const res = await fetch(resolveUrl(`/api/admin/analytics/total?startDate=${encodeURIComponent(startDate)}&endDate=${encodeURIComponent(endDate)}`), {
    cache: 'no-store',
    headers: authHeaders()
  })
  if (!res.ok) throw new Error('Failed to load totals')
  const data = await res.json()
  return data.total ?? 0
}


export type AdminInventoryItem = {
  productId: number
  name: string
  quantity: number
  price: number
  unit: number
  isLooseQuantity: boolean
  isActive: boolean
}

export async function apiAdminInventory(params: {
  q?: string
  page?: number
  pageSize?: number
  token?: string
} = {}): Promise<AdminInventoryItem[]> {
  const qs = new URLSearchParams()
  if (params.q) qs.set('q', params.q)
  if (params.page) qs.set('page', String(params.page))
  if (params.pageSize) qs.set('pageSize', String(params.pageSize))
  const url = resolveUrl(`/api/admin/inventory${qs.toString() ? `?${qs.toString()}` : ''}`)
  const res = await fetch(url, {
    cache: 'no-store',
    headers: authHeaders(params.token)
  })
  if (!res.ok) throw new Error('Failed to load inventory')
  return res.json()
}

export type PackingLine = { id: number; orderNumber: string; status: number; productId: number; quantity: number; name: string; unit?: string; pack?: string }
export type OrderOperation = {
  id: number; actorId: string; createdUtc: string; note: string; kind: number; attemptAt?: string; issue?: number
  contactOutcome?: string; next?: number; rescheduledFor?: string; disposition?: number; productId?: number; quantity?: number
}
export type Operations = { history: OrderOperation[]; staff?: Record<string, string>; cancelledAfterPreparation: boolean; hold?: string }

async function staffOrders<T>(route: string, body?: object): Promise<T> {
  const res = await fetch(resolveUrl('/api/admin/orders/' + route), {
    method: body ? 'POST' : 'GET', cache: 'no-store', headers: { ...authHeaders(), ...(body ? { 'Content-Type': 'application/json' } : {}) },
    body: body ? JSON.stringify(body) : undefined,
  })
  if (res.status === 204) return undefined as T
  if (!res.ok) throw new Error(res.status === 400 && res.headers.get('content-type')?.includes('text/plain') ?
    await res.text() : 'Could not load or save the order history. Refresh and check the order.')
  return res.json()
}

export const packingSheet = (day?: string) => staffOrders<{ day: string; lines: PackingLine[] }>('packing' + (day ? '?day=' + encodeURIComponent(day) : ''))
export const orderOperations = (id: number) => staffOrders<Operations>(id + '/operations')
export const recordOperation = (id: number, body: object) => staffOrders<void>(id + '/operations', body)

export async function apiAdminAdjustInventory(input: {
  productId: number
  qtyDelta: number
  reason: string
  note?: string
  effectiveDate?: string
  token?: string
}) {
  const { token, ...payload } = input
  const res = await postFinancialOperation('/api/admin/inventory/adjust', payload, token, input.productId)
  if (!res.ok) {
    const message = await res.text().catch(() => '')
    throw new Error(message || 'Failed to adjust inventory')
  }
  return res.json()
}

export type AdminInventoryTransaction = {
  id: number
  effectiveDate: string
  productId: number
  productName?: string
  quantityDelta: number
  reason: string
  referenceType: string
  referenceId?: string
  note?: string
  createdUtc: string
  createdByUserId?: string
}

export async function apiAdminInventoryTransactions(params: {
  productId?: number
  from?: string
  to?: string
  page?: number
  pageSize?: number
  token?: string
} = {}): Promise<AdminInventoryTransaction[]> {
  const qs = new URLSearchParams()
  if (params.productId) qs.set('productId', String(params.productId))
  if (params.from) qs.set('from', params.from)
  if (params.to) qs.set('to', params.to)
  if (params.page) qs.set('page', String(params.page))
  if (params.pageSize) qs.set('pageSize', String(params.pageSize))
  const url = resolveUrl(`/api/admin/inventory/transactions${qs.toString() ? `?${qs.toString()}` : ''}`)
  const res = await fetch(url, {
    cache: 'no-store',
    headers: authHeaders(params.token)
  })
  if (!res.ok) throw new Error('Failed to load inventory transactions')
  return res.json()
}

// Client profile (linked to AspNetUsers)
export type ClientProfile = {
  id?: string
  userId?: string
  name?: string
  email?: string | null
  phone?: string
  addressLine1?: string
  addressLine2?: string
  city?: string
  state?: string
  postalCode?: string
  country?: string
}

export async function apiGetMyClientProfile(token: string): Promise<ClientProfile | null> {
  const url = resolveUrl('/api/Clients/me')
  const res = await fetch(url, { headers: authHeaders(token), cache: 'no-store' })
  if (res.status === 404) return null
  if (!res.ok) throw new Error('Failed to fetch client profile')
  return res.json()
}

export async function apiUpsertMyClientProfile(payload: ClientProfile, token: string): Promise<ClientProfile> {
  const url = resolveUrl('/api/Clients/me')
  const res = await fetch(url, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      ...authHeaders(token)
    },
    body: JSON.stringify(payload)
  })
  if (!res.ok) throw new Error('Failed to save client profile')
  return res.json()
}

// Multiple saved addresses (optional extension)
export type ClientAddress = {
  id: string | number
  clientId?: number
  label?: string
  isDefault?: boolean
  name?: string
  phone?: string
  addressLine1: string
  addressLine2?: string
  city: string
  state: string
  postalCode: string
  country?: string
}

export async function apiListMyAddresses(token: string): Promise<ClientAddress[]> {
  const url = resolveUrl('/api/Clients/addresses')
  const res = await fetch(url, { headers: authHeaders(token), cache: 'no-store' })
  if (res.status === 404) return []
  if (!res.ok) throw new Error('Failed to fetch addresses')
  return res.json()
}

export type ClientAddressInput = {
  label?: string
  isDefault?: boolean
  name?: string
  phone?: string
  addressLine1: string
  addressLine2?: string
  city: string
  state: string
  postalCode: string
  country?: string
}

export async function apiAddMyAddress(payload: ClientAddressInput, token: string): Promise<ClientAddress> {
  const url = resolveUrl('/api/Clients/addresses')
  const res = await fetch(url, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      ...authHeaders(token)
    },
    body: JSON.stringify(payload)
  })
  if (!res.ok) throw new Error('Failed to add address')
  return res.json()
}

export async function apiUpdateMyAddress(id: string | number, payload: ClientAddressInput, token: string): Promise<ClientAddress> {
  const url = resolveUrl(`/api/Clients/addresses/${id}`)
  const res = await fetch(url, {
    method: 'PUT',
    headers: {
      'Content-Type': 'application/json',
      ...authHeaders(token)
    },
    body: JSON.stringify(payload)
  })
  if (!res.ok) throw new Error('Failed to update address')
  return res.json()
}

export async function apiDeleteMyAddress(id: string | number, token: string): Promise<boolean> {
  const url = resolveUrl(`/api/Clients/addresses/${id}`)
  const res = await fetch(url, { method: 'DELETE', headers: authHeaders(token) })
  if (res.status === 204) return true
  if (!res.ok) throw new Error('Failed to delete address')
  return true
}

export async function apiAdminClientAddresses(clientId: number, token?: string): Promise<ClientAddress[]> {
  const res = await fetch(resolveUrl(`/api/Clients/${clientId}/addresses`), {
    cache: 'no-store',
    headers: authHeaders(token)
  })
  if (!res.ok) throw new Error('Failed to load client addresses')
  return res.json()
}

export async function apiAdminCreateClientAddress(clientId: number, payload: ClientAddressInput, token?: string): Promise<ClientAddress> {
  const res = await fetch(resolveUrl(`/api/Clients/${clientId}/addresses`), {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', ...authHeaders(token) },
    body: JSON.stringify(payload)
  })
  if (!res.ok) throw new Error('Failed to create address')
  return res.json()
}

export async function apiAdminUpdateClientAddress(clientId: number, id: number | string, payload: ClientAddressInput, token?: string): Promise<ClientAddress> {
  const res = await fetch(resolveUrl(`/api/Clients/${clientId}/addresses/${id}`), {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json', ...authHeaders(token) },
    body: JSON.stringify(payload)
  })
  if (!res.ok) throw new Error('Failed to update address')
  return res.json()
}

export async function apiAdminDeleteClientAddress(clientId: number, id: number | string, token?: string): Promise<boolean> {
  const res = await fetch(resolveUrl(`/api/Clients/${clientId}/addresses/${id}`), {
    method: 'DELETE',
    headers: authHeaders(token)
  })
  if (res.status === 204) return true
  if (!res.ok) throw new Error('Failed to delete address')
  return true
}


export type AdminClient = {
  id: number
  name: string
  referenceName: string
  companyName?: string | null
  gstin?: string | null
  email?: string | null
  phoneNumber?: string | null
  clientType: string
  totalPurchases?: number
  creditLimit?: number
  taxIdentificationNumber?: string | null
  preferredPaymentMethod?: string | null
  firstPurchaseDate?: string
  lastPurchaseDate?: string
  isActive: boolean
  billingMode?: number
  billingFrequency?: number
  billingDay?: number | null
  paymentTermsDays?: number | null
  notes?: string | null
  tenantId?: number
  createdAt?: string
  updatedAt?: string
  userId?: string
}

export async function apiAdminClients(token?: string, includeInactive?: boolean): Promise<AdminClient[]> {
  const qs = includeInactive ? '?includeInactive=true' : ''
  const res = await fetch(resolveUrl(`/api/Clients${qs}`), {
    cache: 'no-store',
    headers: {
      ...authHeaders(token)
    }
  })
  if (!res.ok) throw new Error('Failed to load clients')
  return res.json()
}

export async function apiAdminCreateClient(input: Partial<AdminClient>, token?: string): Promise<AdminClient> {
  const res = await fetch(resolveUrl('/api/Clients'), {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      ...authHeaders(token)
    },
    body: JSON.stringify(input)
  })
  if (!res.ok) {
    const message = await res.text().catch(() => '')
    throw new Error(message || 'Failed to create client')
  }
  return res.json()
}

export async function apiAdminUpdateClient(id: number, input: AdminClient, token?: string): Promise<void> {
  const res = await fetch(resolveUrl(`/api/Clients/${id}`), {
    method: 'PUT',
    headers: {
      'Content-Type': 'application/json',
      ...authHeaders(token)
    },
    body: JSON.stringify(input)
  })
  if (!res.ok) {
    const message = await res.text().catch(() => '')
    throw new Error(message || 'Failed to update client')
  }
}


export async function apiAdminRestoreClient(id: number, token?: string): Promise<void> {
  const res = await fetch(resolveUrl(`/api/Clients/${id}/restore`), {
    method: 'PUT',
    headers: {
      ...authHeaders(token)
    }
  })
  if (!res.ok) throw new Error('Failed to restore client')
}

export async function apiAdminDeleteClient(id: number, token?: string): Promise<void> {
  const res = await fetch(resolveUrl(`/api/Clients/${id}`), {
    method: 'DELETE',
    headers: {
      ...authHeaders(token)
    }
  })
  if (!res.ok) {
    const message = await res.text().catch(() => '')
    throw new Error(message || 'Failed to delete client')
  }
}

export type ClientCreditBalance = {
  clientId: number
  clientName?: string
  availableCredit: number
  outstandingAmount: number
}

export type ConsolidatedInvoiceLine = {
  orderId: number
  orderNumber: string
  orderDate: string
  productName: string
  unit: number
  quantity: number
  unitPrice: number
  hsnCode?: string | null
  gstRate: number
  taxableAmount: number
  cgstAmount: number
  sgstAmount: number
  igstAmount: number
  lineTotal: number
}

export type ConsolidatedInvoice = {
  invoiceId?: number | null
  invoiceNumber?: string | null
  clientId: number
  clientName: string
  fromDate: string
  toDate: string
  dueDate?: string | null
  taxableAmount: number
  cgstAmount: number
  sgstAmount: number
  igstAmount: number
  totalAmount: number
  settledAmount: number
  balanceDue: number
  status: number
  lines: ConsolidatedInvoiceLine[]
}

export async function apiAdminPreviewConsolidatedInvoice(clientId: number, fromDate: string, toDate: string, token?: string): Promise<ConsolidatedInvoice> {
  const params = new URLSearchParams({ fromDate, toDate })
  const res = await fetch(resolveUrl(`/api/admin/clients/${clientId}/consolidated-invoice/preview?${params.toString()}`), {
    cache: 'no-store',
    headers: authHeaders(token)
  })
  if (!res.ok) {
    const message = await res.text().catch(() => '')
    throw new Error(message || 'Failed to preview consolidated invoice')
  }
  return res.json()
}

export async function apiAdminCreateConsolidatedInvoice(clientId: number, fromDate: string, toDate: string, token?: string): Promise<ConsolidatedInvoice> {
  const res = await postFinancialOperation(`/api/admin/clients/${clientId}/consolidated-invoice`, { fromDate, toDate }, token)
  if (!res.ok) {
    const message = await res.text().catch(() => '')
    throw new Error(message || 'Failed to generate consolidated invoice')
  }
  return res.json()
}

export async function apiAdminClientCreditBalances(token?: string): Promise<ClientCreditBalance[]> {
  const res = await fetch(resolveUrl('/api/admin/clients/credit-balances'), {
    cache: 'no-store',
    headers: authHeaders(token)
  })
  if (!res.ok) throw new Error('Failed to load client credit balances')
  return res.json()
}

export async function apiAdminClientCreditBalance(clientId: number, token?: string): Promise<ClientCreditBalance> {
  const res = await fetch(resolveUrl(`/api/admin/clients/${clientId}/credit-balance`), {
    cache: 'no-store',
    headers: authHeaders(token)
  })
  if (!res.ok) throw new Error('Failed to load client credit balance')
  return res.json()
}

export type ClientAdvancePaymentPayload = {
  amount: number
  paymentMethod: number
  referenceNumber?: string
  note?: string
  effectiveDate?: string
}

export type ClientAccountTransaction = {
  id: number
  clientId: number
  tenantId: number
  type: number
  amount: number
  paymentMethod?: number
  referenceType: string
  referenceId?: string
  referenceNumber?: string
  note?: string
  effectiveDate: string
  createdUtc: string
}

export async function apiAdminClientCreditLedger(clientId: number, token?: string): Promise<ClientAccountTransaction[]> {
  const res = await fetch(resolveUrl(`/api/admin/clients/${clientId}/credit-ledger`), {
    cache: 'no-store',
    headers: authHeaders(token)
  })
  if (!res.ok) throw new Error('Failed to load client credit ledger')
  const rows = await res.json()
  return (rows || []).map((item: any) => ({
    id: Number(item.id ?? item.Id ?? 0),
    clientId: Number(item.clientId ?? item.ClientId ?? 0),
    tenantId: Number(item.tenantId ?? item.TenantId ?? 0),
    type: Number(item.type ?? item.Type ?? 0),
    amount: Number(item.amount ?? item.Amount ?? 0),
    paymentMethod: item.paymentMethod ?? item.PaymentMethod ?? undefined,
    referenceType: item.referenceType ?? item.ReferenceType ?? '',
    referenceId: item.referenceId ?? item.ReferenceId ?? undefined,
    referenceNumber: item.referenceNumber ?? item.ReferenceNumber ?? undefined,
    note: item.note ?? item.Note ?? undefined,
    effectiveDate: item.effectiveDate ?? item.EffectiveDate ?? '',
    createdUtc: item.createdUtc ?? item.CreatedUtc ?? ''
  }))
}

export type ClientLedgerEntry = {
  date: string
  type: string
  reference?: string | null
  description: string
  debit: number
  credit: number
  balance: number
}

export type ClientLedger = {
  clientId: number
  clientName: string
  outstanding: number
  availableCredit: number
  netBalance: number
  entries: ClientLedgerEntry[]
}

export async function apiAdminClientLedger(
  clientId: number,
  filters?: { fromDate?: string; toDate?: string },
  token?: string
): Promise<ClientLedger> {
  const params = new URLSearchParams()
  if (filters?.fromDate) params.set('fromDate', filters.fromDate)
  if (filters?.toDate) params.set('toDate', filters.toDate)
  const query = params.toString() ? `?${params.toString()}` : ''
  const res = await fetch(resolveUrl(`/api/admin/clients/${clientId}/ledger${query}`), {
    cache: 'no-store',
    headers: authHeaders(token)
  })
  if (!res.ok) {
    const message = await res.text().catch(() => '')
    throw new Error(message || 'Failed to load client ledger')
  }
  return res.json()
}

export async function apiAdminRecordAdvancePayment(clientId: number, payload: ClientAdvancePaymentPayload, token?: string) {
  const res = await postFinancialOperation(`/api/admin/clients/${clientId}/advance-payments`, payload, token)
  if (!res.ok) {
    const message = await res.text().catch(() => '')
    throw new Error(message || 'Failed to record advance payment')
  }
  return res.json()
}

// Orders
export type StoreOrderItem = {
  productId?: string | number
  name?: string
  quantity: number
  unitPrice?: number
  lineTotal?: number
}

export type StoreOrder = {
  id: string | number
  orderId?: string | number
  status?: string
  subtotal?: number
  taxes?: number
  total?: number
  createdAt?: string
  paymentMethod?: string
  shippingAddress?: any
  billingAddress?: any
  items?: StoreOrderItem[]
}

export async function apiGetOrder(id: string | number, token?: string): Promise<StoreOrder> {
  const url = `${STORE_API_BASE}/orders/${id}`
  const res = await fetch(url, {
    headers: {
      ...authHeaders(token)
    },
    cache: 'no-store'
  })
  if (!res.ok) throw new Error('Failed to fetch order')
  const o = await res.json()
  // normalize properties defensively
  const items = (o.items || o.Lines || o.lines || []).map((l: any) => ({
    productId: l.productId ?? l.ProductId ?? l.id ?? l.Id,
    name: l.name ?? l.Name,
    quantity: Number(l.qty ?? l.quantity ?? l.Qty ?? l.Quantity ?? 0),
    unitPrice: Number(l.unitPrice ?? l.UnitPrice ?? l.price ?? l.Price ?? 0),
    lineTotal: Number(l.lineTotal ?? l.LineTotal ?? l.total ?? l.Total ?? 0),
  }))
  return {
    id: o.id ?? o.Id ?? id,
    orderId: o.orderId ?? o.OrderId ?? o.id ?? o.Id ?? id,
    status: o.status ?? o.Status ?? 'Placed',
    subtotal: Number(o.subtotal ?? o.Subtotal ?? 0),
    taxes: Number(o.taxes ?? o.Taxes ?? 0),
    total: Number(o.total ?? o.Total ?? 0),
    createdAt: o.createdAt ?? o.CreatedAt ?? o.created ?? o.Created,
    paymentMethod: o.paymentMethod ?? o.PaymentMethod ?? undefined,
    shippingAddress: o.shippingAddress ?? o.ShippingAddress ?? null,
    billingAddress: o.billingAddress ?? o.BillingAddress ?? null,
    items
  }
}

