import { type Product } from '@/lib/products'

export const businessOperatorStatement = 'FreshMooz is operated by Standard Paneer Gurugram.'

type GroupFields = {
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
}

export type StorefrontProduct = Product & GroupFields & {
  quantity?: number
  primaryImageUrl?: string
  legacyImage?: string
  category: string
  size: string
  compareAtPrice?: number
  availability: 'available' | 'limited' | 'sold_out'
  isSample?: boolean
  badge?: string
  blurb: string
}

type ProductLike = GroupFields & {
  id: string
  slug: string
  name: string
  description: string
  price: number
  currency: 'INR' | 'USD' | string
  image?: string
  primaryImageUrl?: string
  legacyImage?: string
  tags?: string[]
  quantity?: number
  isActive?: boolean
}

export const categoryHref = (slug: string) => `/products?category=${encodeURIComponent(slug)}`

export const trustPoints = [
  'Fresh dairy and traditional foods',
  'Transparent pricing',
  'Careful packaging',
  'Support with your order'
]

export const qualityPrinciples = [
  {
    title: 'Thoughtful product selection',
    text: 'FreshMooz focuses on dependable essentials and traditional favourites people buy repeatedly.'
  },
  {
    title: 'Clear information',
    text: 'The storefront keeps pricing, pack details, and product links easy to compare before checkout.'
  },
  {
    title: 'Careful packaging',
    text: 'Product presentation and checkout flows are designed to reduce confusion and improve order confidence.'
  },
  {
    title: 'Customer-first support',
    text: 'Account access, order history, and cart updates remain part of the live experience.'
  }
]

export const shoppingSteps = [
  'Browse products',
  'Add favourites to cart',
  'Place your order online'
]

export const confidencePoints = [
  'Focused assortment built around everyday usefulness',
  'Simple cart flow with instant quantity and count updates',
  'Product pages for more detail before purchase',
  'Account access for order history and repeat shopping'
]

export const footerGroups = {
  shop: [
    { label: 'Categories', href: '/#categories' },
    { label: 'Delivery information', href: '/shipping-and-delivery-policy' }
  ],
  freshmooz: [
    { label: 'Contact Us', href: '/contact' },
    { label: 'About Us', href: '/about' },
    { label: 'Our Quality', href: '/#quality' },
    { label: 'How delivery works', href: '/#shopping-steps' }
  ],
  help: [
    { label: 'Help Centre', href: '/contact' },
    { label: 'Bulk orders & B2B', href: '/bulk-orders' },
    { label: 'Privacy Policy', href: '/privacy-policy' },
    { label: 'Terms and Conditions', href: '/terms-and-conditions' },
    { label: 'Shipping and Delivery Policy', href: '/shipping-and-delivery-policy' },
    { label: 'Cancellation and Refund Policy', href: '/cancellation-and-refund-policy' }
  ],
  account: [
    { label: 'Sign In', href: '/login' },
    { label: 'Create Account', href: '/register' },
    { label: 'My Orders', href: '/orders' }
  ]
}

export function weightToGrams(label: string) {
  const match = label.match(/(\d+(?:\.\d+)?)\s*(kg|g|ml|l)/i)
  if (!match) return Number.MAX_SAFE_INTEGER
  const unit = match[2].toLowerCase()
  return Number(match[1]) * (unit === 'kg' || unit === 'l' ? 1000 : 1)
}

export function normalizeStorefrontProducts(items: ProductLike[]): StorefrontProduct[] {
  return items.map(item => {
    const category = item.categoryName ?? 'Other products'

    return {
      ...item,
      slug: item.id,
      currency: item.currency === 'USD' ? 'USD' : 'INR',
      category,
      size: item.packLabel ?? '',
      availability: item.isActive === false || !(Number(item.quantity) > 0) ? 'sold_out' : 'available',
      blurb: item.description.trim()
    }
  })
}

export function matchesProduct(item: StorefrontProduct, term: string) {
  return [item.name, item.category, item.size, item.description].join(' ').toLowerCase().includes(term)
}

export function storefrontGroupKey(product: StorefrontProduct) {
  return product.storefrontProductGroupId == null ? `sku:${product.id}` : `group:${product.storefrontProductGroupId}`
}

export function groupStorefrontProducts(products: StorefrontProduct[]) {
  const groups = new Map<string, StorefrontProduct[]>()
  for (const product of products) {
    const key = storefrontGroupKey(product)
    const variants = groups.get(key)
    if (variants) variants.push(product)
    else groups.set(key, [product])
  }
  return Array.from(groups.values())
}

export function compareStorefrontVariants(a: StorefrontProduct, b: StorefrontProduct) {
  return Number(a.availability === 'sold_out') - Number(b.availability === 'sold_out')
    || Number(hasPopularPrimaryImage(b)) - Number(hasPopularPrimaryImage(a))
    || a.id.localeCompare(b.id, 'en', { numeric: true })
}

export function hasPopularPrimaryImage(product: StorefrontProduct) {
  const source = product.primaryImageUrl
  if (!source || !/^(?:https?:\/\/|\/(?!\/))/i.test(source)) return false
  try {
    const url = new URL(source, 'https://freshmooz.com')
    return !/(?:^|\/)placeholder(?:[./_-]|$)/i.test(url.pathname)
  } catch {
    return false
  }
}

export function getPopularProducts(products: StorefrontProduct[]) {
  return groupStorefrontProducts(products.filter(product => product.featuredRank != null))
    .map(variants => variants.sort(compareStorefrontVariants)[0])
    .sort((a, b) => (a.featuredRank ?? Infinity) - (b.featuredRank ?? Infinity) || compareStorefrontVariants(a, b)).slice(0, 4)
}

// Only explicit, single metric pack labels are comparable. Never parse descriptions or multipacks.
export function unitPrice(product: StorefrontProduct) {
  const match = /^(\d+(?:\.\d+)?)\s*(kg|g|ml|l)$/i.exec(product.size.trim())
  if (!match) return null
  const unit = match[2].toLowerCase()
  const amount = Number(match[1]) * (unit === 'kg' || unit === 'l' ? 1000 : 1)
  const rate = product.price * 100 / amount
  if (!(amount > 0) || !Number.isFinite(rate) || rate < 0.01) return null
  return formatStorefrontPrice(rate, product.currency) + ' / 100 ' + (unit.endsWith('l') ? 'ml' : 'g')
}

export function formatStorefrontPrice(price: number, currency: 'INR' | 'USD') {
  return new Intl.NumberFormat('en-IN', { style: 'currency', currency, minimumFractionDigits: Number.isInteger(price) ? 0 : 2 }).format(price)
}

export const storefrontDate = new Intl.DateTimeFormat('en-GB', {
  day: 'numeric', month: 'short', year: 'numeric', timeZone: 'Asia/Kolkata'
})
