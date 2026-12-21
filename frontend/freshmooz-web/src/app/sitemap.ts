import type { MetadataRoute } from 'next'
import { fetchProducts } from '@/lib/api'
import { compareStorefrontVariants, groupStorefrontProducts, normalizeStorefrontProducts } from '@/lib/storefront'

export const dynamic = 'force-dynamic'

export default async function sitemap(): Promise<MetadataRoute.Sitemap> {
  const base = 'https://freshmooz.com'
  const products = await fetchProducts({ fresh: true }).catch(() => [])
  const prodEntries = groupStorefrontProducts(normalizeStorefrontProducts(products))
    .map(variants => variants.sort(compareStorefrontVariants)[0]).map(p => ({
    url: `${base}/product/${p.slug}`,
    lastModified: new Date(),
    changeFrequency: 'weekly' as const,
    priority: 0.8
  }))
  return [
    { url: `${base}/`, lastModified: new Date() },
    { url: `${base}/products`, lastModified: new Date(), changeFrequency: 'daily', priority: 0.7 },
    ...['/about', '/contact', '/privacy-policy', '/terms-and-conditions',
      '/shipping-and-delivery-policy', '/cancellation-and-refund-policy'].map(route => ({ url: base + route })),
    ...prodEntries
  ]
}
