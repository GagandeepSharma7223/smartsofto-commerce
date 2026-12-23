import { getValidTokenOrLogout, isJwtExpired, logout } from '@/lib/auth'

function resolveApiBase() {
  if (process.env.NEXT_PUBLIC_API_BASE) return process.env.NEXT_PUBLIC_API_BASE.trim()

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
const CART_PRICE_ENDPOINT = process.env.NEXT_PUBLIC_CART_PRICE_ENDPOINT || '/api/Orders/price'
const REQUEST_TIMEOUT_MS = 4000
const PAYMENT_REQUEST_TIMEOUT_MS = 25000

export function requestSignal(signal: AbortSignal | undefined, timeoutMs: number): AbortSignal {
  if (!signal) return AbortSignal.timeout(timeoutMs)
  if (signal.aborted) return signal
  const combined = new AbortController()
  const abort = () => combined.abort()
  signal.addEventListener('abort', abort, { once: true, signal: combined.signal })
  AbortSignal.timeout(timeoutMs).addEventListener('abort', abort, { once: true, signal: combined.signal })
  return combined.signal
}

export function resolveUrl(path: string) {
  if (/^https?:/i.test(path)) return path
  const base = API_BASE.replace(/\/+$/, '')
  return base + (path.startsWith('/') ? '' : '/') + path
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
  sku?: string
  gstRate?: number
  storefrontProductGroupId?: number | null
  categoryId?: number | null
  categorySlug?: string | null
  categoryName?: string | null
  packLabel?: string | null
  featuredRank?: number | null
  ingredients?: string | null
  allergens?: string | null
  nutrition?: string | null
  storageInstructions?: string | null
  currency: string
  description: string
  image?: string
  primaryImageUrl?: string
  legacyImage?: string
  images?: ProductGalleryImage[]
  quantity?: number
  isActive?: boolean
}

export type ProductGalleryImage = { id: string; url: string; sortOrder: number; isPrimary: boolean }

function mapApiProduct(p: any): ApiProduct {
  const id = String(p.id ?? p.Id)
  const name = String(p.name ?? p.Name)
  const sku = String(p.sku ?? p.SKU ?? p.Sku ?? '').trim()
  const quantity = p.quantity ?? p.Quantity
  return {
    id,
    slug: p.slug ?? p.Slug ?? (slugify(sku) || `${slugify(name)}-${id}`),
    name,
    price: Number(p.price ?? p.Price ?? 0),
    sku: sku || undefined,
    gstRate: p.gstRate ?? p.GstRate,
    storefrontProductGroupId: p.storefrontProductGroupId,
    categoryId: p.categoryId,
    categorySlug: p.categorySlug,
    categoryName: p.categoryName,
    packLabel: p.packLabel,
    featuredRank: p.featuredRank,
    ingredients: p.ingredients,
    allergens: p.allergens,
    nutrition: p.nutrition,
    storageInstructions: p.storageInstructions,
    currency: p.currency ?? p.Currency ?? 'INR',
    description: String(p.description ?? p.Description ?? ''),
    image: resolveImagePath(p.image ?? p.imageUrl ?? p.imageFileName ?? p.ImageFileName),
    primaryImageUrl: p.primaryImageUrl ?? undefined,
    legacyImage: resolveImagePath(p.legacyImageFileName),
    images: Array.isArray(p.images) ? p.images : undefined,
    quantity: quantity == null ? undefined : Number(quantity),
    isActive: p.isActive ?? p.IsActive,
  }
}

export async function fetchProducts({ fresh = false, signal }: { fresh?: boolean; signal?: AbortSignal } = {}): Promise<ApiProduct[]> {
  const url = resolveUrl(PRODUCTS_ENDPOINT)
  if (DEBUG_FETCH) console.log('[products] fetching', url)
  const res = await fetch(url, {
    ...(fresh || DEBUG_FETCH ? { cache: 'no-store' as const } : { next: { revalidate: 60 } }),
    signal: signal ?? AbortSignal.timeout(REQUEST_TIMEOUT_MS)
  })
  if (!res.ok) throw new Error('Failed to fetch products from ' + url)
  const data = await res.json()
  if (!Array.isArray(data)) throw new Error('Invalid product catalogue response')
  return data.map(mapApiProduct)
}

export type StorefrontCategory = {
  id: number; name: string; slug: string; description: string | null; sortOrder: number
  showOnHomepage: boolean; primaryImageUrl: string | null
}

export async function fetchStorefrontCategories(): Promise<StorefrontCategory[]> {
  const response = await fetch(resolveUrl('/api/storefront/categories'), {
    cache: 'no-store', signal: AbortSignal.timeout(REQUEST_TIMEOUT_MS),
  })
  if (!response.ok) throw new Error('Failed to load storefront categories')
  return response.json()
}

export async function fetchProduct(slug: string): Promise<ApiProduct | null> {
  if (!/^[1-9]\d*$/.test(slug)) {
    const list = await fetchProducts({ fresh: true })
    const match = list.find(p => p.slug === slug && p.isActive !== false)
    if (!match || !/^[1-9]\d*$/.test(match.id)) return match ?? null
    return fetchProduct(match.id)
  }
  const res = await fetch(resolveUrl(`/api/Products/${slug}`), {
    cache: 'no-store',
    signal: AbortSignal.timeout(REQUEST_TIMEOUT_MS)
  })
  if (res.status === 404) return null
  if (!res.ok) throw new Error('Failed to fetch product')
  const product = mapApiProduct(await res.json())
  return product.isActive === false ? null : product
}

export type CartLine = { productId: string | number; qty: number }

export type DeliveryMethod = 'Flexible' | 'Priority'
export type DeliveryOption = { method: DeliveryMethod; window?: string; charge: number | null; nextThreshold?: number | null; nextCharge?: number | null }

export type DeliveryQuote = {
  includedGst?: number
  method?: DeliveryMethod
  window?: string
  options?: DeliveryOption[]
  pinCode: string
  serviceable: boolean
  canCheckout: boolean
  paidDeliveryDisabled: boolean
  minimumOrderShortfall: number
  deliveryCharge: number | null
  freeDeliveryThreshold: number | null
  freeDeliveryRemaining: number | null
}

export type CartPrice = {
  subtotal: number
  taxes?: number
  total: number
  delivery?: DeliveryQuote | null
  promotion?: PromotionQuote | null
  welcomeOffer?: PromotionQuote | null
  items: { productId: number; productName?: string; quantity: number; unitPrice: number; lineTotal: number }[]
}

export type PromotionQuote = { code: string; applied: boolean; message: string; discount: number; freeDelivery: boolean }
type QuoteAddress = { line1: string; line2: string; city: string; state: string; pincode: string; country: string }

export async function priceCart(items: CartLine[], signal?: AbortSignal,
  delivery?: { pin: string; token?: string; shippingAddress?: QuoteAddress } | { shippingAddressId: number; token: string },
  couponCode?: string, accountToken?: string, deliveryMethod?: DeliveryMethod, shippingPhone?: string): Promise<CartPrice> {
  const url = resolveStoreUrl(CART_PRICE_ENDPOINT)
  const savedAddress = delivery && 'shippingAddressId' in delivery ? delivery : undefined
  const token = delivery?.token ?? accountToken
  const res = await fetch(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', ...(token ? authHeaders(token) : {}) },
    body: JSON.stringify({
      items: items.map(({ productId, qty }) => ({ productId: Number(productId), quantity: qty })),
      deliveryPin: delivery && 'pin' in delivery ? delivery.pin : undefined,
      shippingAddressId: savedAddress?.shippingAddressId,
      shippingPhone,
      shippingAddress: delivery && 'shippingAddress' in delivery ? delivery.shippingAddress : undefined,
      couponCode: couponCode || undefined,
      deliveryMethod,
    }),
    signal: requestSignal(signal, REQUEST_TIMEOUT_MS)
  })
  if (!res.ok) {
    if (res.status === 400 && res.headers.get('content-type')?.includes('text/plain')) {
      throw new Error(await res.text())
    }
    throw new Error('Could not verify cart prices. Please try again.')
  }
  return res.json()
}

export type PendingCheckout = {
  id: string; createdUtc: string; amountPaise: number; items: string; status: string
  requestedPaise?: number; pendingPaise: number; refundedPaise: number; hasFailedRefund: boolean
}

export async function pendingCheckouts(token: string, signal: AbortSignal): Promise<PendingCheckout[]> {
  const response = await fetch(resolveStoreUrl('/api/checkout/razorpay/recovery'), {
    cache: 'no-store', headers: authHeaders(token),
    signal: requestSignal(signal, REQUEST_TIMEOUT_MS)
  })
  if (!response.ok) throw new Error('Unable to check previous payments.')
  return response.json()
}

export function recoverPayment(id: string, action: 'check' | 'release', token: string, signal?: AbortSignal) {
  return postRazorpayCheckout('/recovery/' + encodeURIComponent(id) + '/' + action, {}, token, undefined, signal)
}

export type RazorpayCheckoutRequest = {
  items: { productId: number; quantity: number }[]
  couponCode?: string
  expectedAmountPaise: number
  saveShippingAddress?: boolean
  resumeExisting?: boolean
  deliveryMethod?: DeliveryMethod
} & (
  { shippingAddressId: number; shippingPhone?: string; saveDeliveryPhone?: boolean; shippingAddress?: never } |
  { shippingAddressId?: never; shippingPhone?: never; saveDeliveryPhone?: never; shippingAddress: {
    name: string; phone?: string; line1: string; line2: string
    city: string; state: string; pincode: string; country: string
  } }
)

export type RazorpayPaymentProof = {
  razorpay_order_id: string
  razorpay_payment_id: string
  razorpay_signature: string
}

export type RazorpayCheckoutResult = {
  checkoutId: string
  razorpayOrderId: string | null
  keyId: string
  amountPaise: number
  currency: string
  status: 'pending' | 'authorized' | 'resumable' | 'unsent' | 'failed' | 'failedReleased' | 'captured' | 'completed' | 'verifying' | 'assistance' | 'financialReview' | 'released' | 'refunded' | 'refundPending'
  orderId: number | null
}

async function postRazorpayCheckout(
  path: string, body: unknown, token: string, headers?: Record<string, string>, signal?: AbortSignal
): Promise<RazorpayCheckoutResult> {
  const res = await fetch(resolveStoreUrl(`/api/checkout/razorpay${path}`), {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', ...authHeaders(token), ...headers },
    body: JSON.stringify(body),
    signal: requestSignal(signal, PAYMENT_REQUEST_TIMEOUT_MS)
  })
  if (!res.ok) {
    if (res.status === 503) throw new Error('Online payment is currently unavailable.')
    if (res.status === 401) throw new Error('Please sign in again to continue checkout.')
    if (res.status === 400) {
      const contentType = res.headers.get('content-type')
      if (contentType?.includes('text/plain')) {
        const message = await res.text()
        if (path === '/orders' && message === 'The checkout total changed. Review the updated order summary before paying.')
          throw new CheckoutTotalChanged(message)
        if (path === '/orders' && message === 'Review your existing payment in checkout before starting a new payment.')
          throw new CheckoutPaymentReviewRequired(message)
        throw new Error(message)
      }
    }
    throw new Error('Checkout could not be reached. Try again to resume the same checkout.')
  }
  return res.json()
}

export class CheckoutTotalChanged extends Error {}
export class CheckoutPaymentReviewRequired extends Error {}

export function startRazorpayCheckout(payload: RazorpayCheckoutRequest, key: string, token: string) {
  return postRazorpayCheckout('/orders', payload, token, { 'Idempotency-Key': key })
}

export type DeliveryTerms = {
  serviceable: boolean
  flexibleDelivery?: DeliveryOption
  minimumOrder?: number
  deliveryCharge?: number | null
  freeDeliveryThreshold?: number | null
}

export async function checkDeliveryPin(pin: string, token: string | undefined, signal: AbortSignal): Promise<DeliveryTerms> {
  const res = await fetch(resolveStoreUrl(`/api/delivery/serviceability?pin=${encodeURIComponent(pin)}&details=true`), {
    headers: token ? authHeaders(token) : undefined,
    cache: 'no-store',
    signal,
  })
  if (!res.ok) throw new Error('Could not check delivery availability.')
  const result = await res.json()
  if (typeof result?.serviceable !== 'boolean') throw new Error('Invalid delivery response.')
  return result
}

export function verifyRazorpayCheckout(checkoutId: string, proof: RazorpayPaymentProof, token: string) {
  return postRazorpayCheckout(`/orders/${encodeURIComponent(checkoutId)}/verify`, {
    razorpayOrderId: proof.razorpay_order_id,
    razorpayPaymentId: proof.razorpay_payment_id,
    razorpaySignature: proof.razorpay_signature
  }, token)
}

export type ContactChannel = 'email' | 'mobile'
export type ContactStatus = { required: boolean; available: boolean; destination: string | null; verifiedAtUtc: string | null; challenge?: ContactChallenge | null }
export type VerificationStatus = Record<ContactChannel, ContactStatus>
export type ContactChallenge = { id: string; expiresAt: string; resendAfterSeconds: number }

async function contactVerificationRequest<T>(token: string, path = '', body?: object, signal?: AbortSignal): Promise<T> {
  const res = await fetch(resolveUrl(`/api/customer/contact-verification${path}`), {
    method: body ? 'POST' : 'GET',
    headers: { ...authHeaders(token), ...(body ? { 'Content-Type': 'application/json' } : {}) },
    body: body ? JSON.stringify(body) : undefined,
    cache: 'no-store',
    signal: signal ?? AbortSignal.timeout(REQUEST_TIMEOUT_MS),
  })
  if (!res.ok) {
    const error = await res.json().catch(() => null) as { message?: string } | null
    throw new Error(error?.message || 'Could not complete contact verification. Please try again.')
  }
  return res.json()
}

export const getContactVerification = (token: string, signal?: AbortSignal) =>
  contactVerificationRequest<VerificationStatus>(token, '', undefined, signal)

export const requestContactCode = (token: string, channel: ContactChannel, destination?: string, password?: string) =>
  contactVerificationRequest<ContactChallenge>(token, '/request', { channel, destination, password })

export const confirmContactCode = (token: string, challengeId: string, code: string) =>
  contactVerificationRequest<VerificationStatus>(token, '/confirm', { challengeId, code })

export async function apiLogin(email: string, password: string) {
  const url = resolveUrl('/api/auth/customer/login')
  const res = await fetch(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ email, password })
  })
  if (!res.ok) throw new Error(res.status === 401 ? 'Invalid email or password.' : 'Sign in is unavailable. Try again.')
  return res.json()
}

export async function apiRegister(input: { email: string; password: string; firstName?: string; lastName?: string; confirmPassword?: string }) {
  const url = resolveUrl('/api/auth/customer/register')
  const res = await fetch(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(input)
  })
  if (!res.ok) {
    const data = await res.json().catch(() => null)
    throw new Error(data?.errors?.join?.(' ') || data?.message || 'Registration failed.')
  }
  return res.json()
}

export async function apiForgotPassword(email: string) {
  const url = resolveUrl('/api/auth/customer/forgot-password')
  const res = await fetch(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ email })
  })
  if (!res.ok) {
    const data = await res.json().catch(() => null)
    throw new Error(data?.message || 'Failed to send reset link')
  }
  return res.json()
}



export class InvalidResetLinkError extends Error {}

export async function apiValidateReset(input: { email: string; token: string }, signal?: AbortSignal): Promise<{ email: string }> {
  const res = await fetch(resolveUrl('/api/auth/customer/validate-reset'), {
    method: 'POST', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(input), signal, cache: 'no-store', referrerPolicy: 'no-referrer'
  })
  if (!res.ok) {
    const data = await res.json().catch(() => null)
    if (data?.code === 'invalid_reset_link') throw new InvalidResetLinkError()
    throw new Error(data?.message || 'Could not check the link. Try again.')
  }
  return res.json()
}

export async function apiResetPassword(input: { email: string; token: string; newPassword: string }) {
  const url = resolveUrl('/api/auth/customer/reset-password')
  const res = await fetch(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    cache: 'no-store',
    referrerPolicy: 'no-referrer',
    body: JSON.stringify({
      email: input.email,
      token: input.token,
      newPassword: input.newPassword
    })
  })
  if (!res.ok) {
    const data = await res.json().catch(() => null)
    if (data?.code === 'invalid_reset_link') throw new InvalidResetLinkError()
    const message = data?.message || 'Reset failed'
    const errors = Array.isArray(data?.errors) ? data.errors.join(', ') : ''
    throw new Error(errors ? `${message}: ${errors}` : message)
  }
}
// Admin: create product in InventoryManagement.API
export async function apiCreateProduct(payload: {
  name: string
  description?: string
  sku: string
  price: number
  costPrice: number
  quantity: number
  type: number
  unit: number
  imageFileName?: string
}, token?: string) {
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
      quantity: payload.quantity,
      type: payload.type,
      unit: payload.unit,
      imageFileName: payload.imageFileName || null
    })
  })
  if (!res.ok) throw new Error('Failed to create product')
  return res.json()
}

export async function apiGetProduct(id: string | number) {
  const url = resolveUrl(`/api/Products/${id}`)
  const res = await fetch(url, { cache: 'no-store' })
  if (!res.ok) throw new Error('Failed to fetch product')
  return res.json()
}

export async function apiUpdateProduct(id: string | number, payload: any, token?: string) {
  const url = resolveUrl(`/api/Products/${id}`)
  const res = await fetch(url, {
    method: 'PUT',
    headers: {
      'Content-Type': 'application/json',
      ...authHeaders(token)
    },
    body: JSON.stringify(payload)
  })
  if (!res.ok) throw new Error('Failed to update product')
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
  if (!res.ok) throw new Error('Failed to delete product')
  return true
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
  const res = await fetch(resolveUrl('/api/admin/dashboard'), { cache: 'no-store' })
  if (!res.ok) throw new Error('Failed to load dashboard')
  return res.json()
}

export type AdminOrder = {
  id: number
  orderNumber?: string
  clientId?: number
  clientName?: string
  productId?: number
  productName?: string
  quantity: number
  unitPrice: number
  totalAmount: number
  status: string
  paymentMethod?: string
  invoiceStatus?: string
  amountPaid?: number
  createdAt?: string
  updatedAt?: string
  remainingAmount?: number
}

export async function apiAdminOrders(status?: string): Promise<AdminOrder[]> {
  const qs = status ? `?status=${encodeURIComponent(status)}` : ''
  const res = await fetch(resolveUrl(`/api/admin/orders${qs}`), { cache: 'no-store' })
  if (!res.ok) throw new Error('Failed to load orders')
  return res.json()
}

export async function apiAdminUpdateOrderStatus(id: number, status: string) {
  const res = await fetch(resolveUrl(`/api/admin/orders/${id}/status`), {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(status)
  })
  if (!res.ok) throw new Error('Failed to update order status')
  return res.json()
}

export type AdminInvoice = {
  id: number
  invoiceNumber: string
  orderId: number
  orderNumber?: string
  clientName?: string
  amount: number
  paymentMethod: number
  referenceNumber?: string
  status: number
  notes?: string
  createdAt?: string
  updatedAt?: string
}

export async function apiAdminInvoices(orderId?: number): Promise<AdminInvoice[]> {
  const qs = orderId ? `?orderId=${orderId}` : ''
  const res = await fetch(resolveUrl(`/api/admin/invoices${qs}`), { cache: 'no-store' })
  if (!res.ok) throw new Error('Failed to load invoices')
  return res.json()
}

export async function apiAdminCreateInvoice(input: {
  orderId: number
  amount: number
  paymentMethod: number
  referenceNumber?: string
  notes?: string
}): Promise<AdminInvoice> {
  const res = await fetch(resolveUrl('/api/admin/invoices'), {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(input)
  })
  if (!res.ok) throw new Error('Failed to create invoice')
  return res.json()
}

export type AdminMonthlyPoint = { month: number; total: number }

export async function apiAdminMonthlyRevenue(year: number): Promise<AdminMonthlyPoint[]> {
  const res = await fetch(resolveUrl(`/api/admin/analytics/monthly/${year}`), { cache: 'no-store' })
  if (!res.ok) throw new Error('Failed to load monthly revenue')
  return res.json()
}

export async function apiAdminTotalForRange(startDate: string, endDate: string): Promise<number> {
  const res = await fetch(resolveUrl(`/api/admin/analytics/total?startDate=${encodeURIComponent(startDate)}&endDate=${encodeURIComponent(endDate)}`), { cache: 'no-store' })
  if (!res.ok) throw new Error('Failed to load totals')
  const data = await res.json()
  return data.total ?? 0
}

// Client profile (linked to AspNetUsers)
export type ClientProfile = {
  id?: string
  hasClientProfile?: boolean
  userId?: string
  name?: string
  email?: string
  phone?: string
  phoneNumber?: string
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
  if (res.status === 409) throw new Error('This phone number is already in use.')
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

// Customer orders
type StoreOrderItem = {
  id?: number
  productId: number
  productName?: string | null
  quantity: number
  unitPrice: number
  lineTotal: number
}

export type StoreOrderSummary = {
  id: number
  orderNumber: string
  orderDate: string
  createdAt: string
  totalAmount: number
  status: number
  invoiceStatus?: number | null
  items?: StoreOrderItem[]
  productName?: string | null
  quantity?: number
}

export type StoreOrderAddress = {
  name?: string | null
  phone?: string | null
  line1?: string | null
  line2?: string | null
  city?: string | null
  state?: string | null
  postalCode?: string | null
  country?: string | null
}

export type StoreOrder = StoreOrderSummary & {
  amountPaid: number; appliedCreditAmount: number; adjustmentTotal: number; balanceDue: number
  merchandiseSubtotal?: number | null
  merchandiseDiscount?: number | null
  couponCode?: string | null
  adjustedTotalAmount?: number
  refunds?: { amount: number; status: string; observedUtc: string }[]
  statusHistory?: { newStatus: number; changedAtUtc: string }[]
  payments: { invoiceId: number; invoiceNumber: string; isReceipt: boolean; amount: number;
    paymentMethod?: number | string; invoiceDate?: string; isRecordedPayment?: boolean; referenceNumber?: string }[]
  delivery?: DeliveryQuote & { includedGst: number }
  invoiceStatus: number
  downloadableInvoiceId?: number | null
  shippingAddress?: StoreOrderAddress | null
  items: StoreOrderItem[]
  productId: number
  productName?: string | null
  quantity: number
  unitPrice: number
}

async function getCustomerOrders<T>(path: string, token: string, signal?: AbortSignal): Promise<T> {
  const res = await fetch(resolveUrl(`/api/Orders${path}`), {
    headers: authHeaders(token),
    cache: 'no-store',
    signal,
  })
  if (res.status === 401 || res.status === 403) throw new Error('Please sign in again to view your orders.')
  if (res.status === 404 && path) throw new Error('Order not found.')
  if (!res.ok) throw new Error(path ? 'Could not load this order.' : 'Could not load your orders.')
  return res.json()
}

export function apiGetOrders(token: string, signal?: AbortSignal) {
  return getCustomerOrders<StoreOrderSummary[]>('', token, signal)
}

export type CustomerCancellation = {
  action: number
  message: string
  requestedRefund?: number | null
  refundState: number
  refundableAmount: number | null
  processedRefund: number
  pendingRefund: number
  history: { id: string; state: number; reason: number; comment?: string; decisionNote?: string; requestedAtUtc: string }[]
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

export async function itemCancellation(id: string, token: string, input?: ItemRequest) {
  const res = await fetch(resolveUrl('/api/Orders/' + encodeURIComponent(id) + '/items/cancellation'), {
    method: input ? 'POST' : 'GET', cache: 'no-store',
    headers: { ...authHeaders(token), ...(input ? { 'Content-Type': 'application/json' } : {}) },
    body: input ? JSON.stringify(input) : undefined
  })
  if (!res.ok) throw new Error(res.headers.get('content-type')?.includes('json')
    ? 'Refresh the order and check the item request.' : await res.text() || 'Cannot review item cancellation.')
  return res.json()
}

export async function apiOrderCancellation(id: string, token: string,
  request?: { requestId: string; reason: number; comment?: string }, signal?: AbortSignal): Promise<CustomerCancellation> {
  const res = await fetch(resolveUrl(`/api/Orders/${encodeURIComponent(id)}/cancellation`), {
    method: request ? 'POST' : 'GET',
    cache: 'no-store',
    headers: { ...authHeaders(token), ...(request ? { 'Content-Type': 'application/json' } : {}) },
    body: request ? JSON.stringify(request) : undefined,
    signal,
  })
  if (!res.ok) {
    const message = res.headers.get('content-type')?.includes('json')
      ? (await res.json().catch(() => null))?.title : await res.text()
    throw new Error(message || 'Could not check or update cancellation.')
  }
  return res.json()
}

export function apiGetOrder(id: string, token: string, signal?: AbortSignal) {
  return getCustomerOrders<StoreOrder>(`/${encodeURIComponent(id)}`, token, signal)
}

export async function apiDownloadOrderInvoice(id: number, token: string, receiptId?: number): Promise<Blob> {
  const response = await fetch(resolveUrl(`/api/Orders/${id}/invoice/pdf${receiptId ? `?receiptId=${receiptId}` : ''}`), {
    headers: authHeaders(token),
    cache: 'no-store',
  })
  if (response.status === 401 || response.status === 403) throw new Error('Please sign in again to download your invoice.')
  if (response.status === 404) throw new Error('An invoice is no longer available for this order.')
  if (!response.ok) throw new Error('Could not download your invoice. Please try again.')
  return response.blob()
}










