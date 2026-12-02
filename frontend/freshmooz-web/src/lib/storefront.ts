import { getAllProducts, SAMPLE_PRODUCT_PREFIX, type Product } from '@/lib/products'

export type StorefrontProduct = Product & {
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

type ProductLike = {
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

export type StorefrontCategory = {
  key: string
  name: string
  description: string
  href: string
  representativeNames: readonly string[]
}

export const storefrontCategories: StorefrontCategory[] = [
  { key: 'paneer', name: 'Paneer', description: 'A favourite for curries, grills, and quick meals.', href: '/products?category=paneer', representativeNames: ['malai paneer'] },
  { key: 'ghee-butter', name: 'Ghee & Butter', description: 'Rich essentials for cooking, finishing, and serving.', href: '/products?category=ghee-butter', representativeNames: ['cow ghee'] },
  { key: 'khoya', name: 'Khoya', description: 'A traditional ingredient for sweets and festive recipes.', href: '/products?category=khoya', representativeNames: ['fresh khoya', 'khoya'] },
  { key: 'soya-chaap', name: 'Soya Chaap', description: 'Make it your own in curries, grills, and snacks.', href: '/products?category=soya-chaap', representativeNames: ['veg soya chaap', 'soya chaap'] },
  { key: 'jaggery', name: 'Jaggery', description: 'Traditional sweetness for drinks, desserts, and everyday recipes.', href: '/products?category=jaggery', representativeNames: ['organic jaggery', 'paan jaggery'] }
]

export const trustPoints = [
  'Carefully selected products',
  'Clear product information',
  'Careful packaging',
  'Reliable customer support'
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
    { label: 'All Products', href: '/products' },
    { label: 'Categories', href: '/#categories' },
    { label: 'Popular Picks', href: '/#popular-products' }
  ],
  freshmooz: [
    { label: 'About Us', href: '/about' },
    { label: 'Our Quality', href: '/#quality' },
    { label: 'How Shopping Works', href: '/#shopping-steps' }
  ],
  help: [
    { label: 'Contact Us', href: '/contact' },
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

const packPattern = /\b(\d+(?:\.\d+)?)\s*(kg|kilograms?|g|grams?|gm|ml|millilit(?:re|er)s?|l|lts?|ltr?s?|lit(?:re|er)s?)\b/i

export function splitBaseVariant(name: string) {
  const match = name.trim().match(/^(.*?)[\s-]*((\d+(?:\.\d+)?)\s?(g|kg|gram|kilogram|ml|l|liter|litre))$/i)
  if (!match) return { base: name.trim(), label: '' }
  const unit = match[4].toLowerCase()
  const normalizedUnit = unit.startsWith('kg') ? 'kg' : unit.startsWith('g') ? 'g' : unit.startsWith('l') ? 'L' : unit
  return { base: match[1].trim(), label: `${match[3]}${normalizedUnit}` }
}

export function weightToGrams(label: string) {
  const match = label.match(/(\d+(?:\.\d+)?)\s*(kg|g|ml|l)/i)
  if (!match) return Number.MAX_SAFE_INTEGER
  const unit = match[2].toLowerCase()
  return Number(match[1]) * (unit === 'kg' || unit === 'l' ? 1000 : 1)
}

const launchPatterns = [
  ['paneer', /\bpaneer\b(?!\s+analogue\b)/],
  ['ghee-butter', /\b(?:ghee|butter)\b/],
  ['khoya', /\b(?:khoya|khoa|mawa)\b/],
  ['soya-chaap', /\bsoya? chaap\b/],
  ['jaggery', /\bjaggery\b/],
] as const

function productFamily(name: string) {
  return name.toLowerCase().replace(packPattern, '').replace(/\bsoya? chap\b/g, 'soya chaap')
    .replace(/\b(?:pack|loose)\b/g, '').replace(/[^a-z0-9]+/g, ' ').replace(/\s+/g, ' ').trim()
}

export function normalizeStorefrontProducts(items: ProductLike[], isSample = false): StorefrontProduct[] {
  return items.map(item => {
    const family = productFamily(item.name)
    const key = launchPatterns.find(([, matches]) => matches.test(family))?.[0]
    const category = storefrontCategories.find(option => option.key === key)?.name ?? 'Other products'
    const pack = item.name.match(packPattern)
    const unit = pack?.[2].toLowerCase()
    const size = pack && unit ? pack[1] + ' ' + (unit.startsWith('k') ? 'kg' : unit.startsWith('m') ? 'ml' : unit.startsWith('l') ? 'L' : 'g') : ''

    return {
      ...item,
      slug: isSample ? SAMPLE_PRODUCT_PREFIX + item.slug : item.id,
      currency: item.currency === 'USD' ? 'USD' : 'INR',
      category,
      size,
      availability: isSample || item.isActive === false || !(Number(item.quantity) > 0) ? 'sold_out' : 'available',
      isSample,
      blurb: item.description.trim()
    }
  })
}

export function getFallbackStorefrontProducts(): StorefrontProduct[] {
  return normalizeStorefrontProducts(getAllProducts(), true)
}

export function getCategoryRepresentative(products: StorefrontProduct[], key: string, uploadedOnly = false) {
  const category = storefrontCategories.find(option => option.key === key)
  if (!category) return undefined
  const matching = products.filter(product =>
    product.category === category.name && category.representativeNames.includes(productFamily(product.name))
    && (!uploadedOnly || product.primaryImageUrl)
  )
  return matching.sort((a, b) =>
    Number(b.availability === 'available') - Number(a.availability === 'available')
    || Number(Boolean(b.primaryImageUrl)) - Number(Boolean(a.primaryImageUrl))
    || Number(Boolean(b.size)) - Number(Boolean(a.size))
    || category.representativeNames.indexOf(productFamily(a.name)) - category.representativeNames.indexOf(productFamily(b.name))
    || a.id.localeCompare(b.id, 'en', { numeric: true })
  )[0]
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
  const ranked = products.filter(product => !product.isSample && storefrontCategories.some(option => option.name === product.category))
    .sort((a, b) => Number(b.availability !== 'sold_out') - Number(a.availability !== 'sold_out')
      || Number(hasPopularPrimaryImage(b)) - Number(hasPopularPrimaryImage(a))
      || a.id.localeCompare(b.id, 'en', { numeric: true }))
  const selected: StorefrontProduct[] = []
  const categories = new Set<string>()
  const families = new Set<string>()
  const photographedStock = ranked.filter(product => product.availability !== 'sold_out' && hasPopularPrimaryImage(product))
  for (const candidates of [photographedStock, ranked]) {
    for (const distinctCategory of [true, false]) {
      for (const product of candidates) {
        if (selected.length === 4) return selected
        const family = productFamily(product.name)
        if (families.has(family) || (distinctCategory && categories.has(product.category))) continue
        selected.push(product)
        families.add(family)
        categories.add(product.category)
      }
    }
  }
  return selected
}

export function formatStorefrontPrice(price: number, currency: 'INR' | 'USD') {
  return new Intl.NumberFormat('en-IN', { style: 'currency', currency, minimumFractionDigits: 0 }).format(price)
}
