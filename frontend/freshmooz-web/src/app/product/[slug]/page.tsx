import { cache } from 'react'
import { notFound } from 'next/navigation'
import { findBySlug, SAMPLE_PRODUCT_PREFIX } from '@/lib/products'
import { fetchProduct } from '@/lib/api'
import ImageWithFallback from '@/components/ImageWithFallback'
import AddToCartButton from '@/components/AddToCartButton'
import Link from 'next/link'
import type { Metadata } from 'next'

export const dynamic = 'force-dynamic'

type Props = { params: { slug: string } }

const loadProduct = cache(async (slug: string) => {
  if (slug.startsWith(SAMPLE_PRODUCT_PREFIX)) {
    const product = findBySlug(slug.slice(SAMPLE_PRODUCT_PREFIX.length))
    return product ? { kind: 'sample', product } as const : { kind: 'missing' } as const
  }
  try {
    const product = await fetchProduct(slug)
    return product ? { kind: 'live', product } as const : { kind: 'missing' } as const
  } catch {
    return { kind: 'unavailable' } as const
  }
})

export async function generateMetadata({ params }: Props): Promise<Metadata> {
  const result = await loadProduct(params.slug)
  if (result.kind !== 'live') {
    return {
      title: result.kind === 'sample' ? `${result.product.name} (sample)` : 'Product unavailable',
      robots: { index: false }
    }
  }
  const p = result.product
  const url = `/product/${p.id}`
  return {
    title: p.name,
    description: p.description,
    alternates: { canonical: url },
    openGraph: {
      title: p.name,
      description: p.description,
      url,
      type: 'website'
    }
  }
}

export default async function ProductPage({ params }: Props) {
  const result = await loadProduct(params.slug)
  if (result.kind === 'missing') notFound()
  if (result.kind === 'unavailable') {
    return (
      <main id="main-content" className="storefront-shell storefront-section space-y-3">
        <h1 className="storefront-heading">Product details temporarily unavailable</h1>
        <p className="storefront-copy">Please try again in a moment or return to the catalogue.</p>
        <Link href="/products" className="storefront-button-secondary">Back to products</Link>
      </main>
    )
  }
  const p = result.product
  const isSample = result.kind === 'sample'
  const inStock = result.kind === 'live' && Number(result.product.quantity) > 0
  const price = new Intl.NumberFormat('en-IN', { style: 'currency', currency: p.currency === 'USD' ? 'USD' : 'INR' }).format(p.price)

  const jsonLd = {
    '@context': 'https://schema.org',
    '@type': 'Product',
    name: p.name,
    description: p.description,
    sku: p.id,
    offers: {
      '@type': 'Offer',
      priceCurrency: p.currency,
      price: p.price,
      availability: inStock ? 'https://schema.org/InStock' : 'https://schema.org/OutOfStock'
    }
  }

  return (
    <div className="landing">

      <main id="main-content" className="max-w-7xl mx-auto px-4 py-8 grid md:grid-cols-2 gap-8">
      <div className="relative aspect-square bg-[#f7f3ea] rounded-2xl overflow-hidden">
        <ImageWithFallback src={p.image || '/media/placeholder.svg'} alt={p.name} fill sizes="(min-width: 768px) 50vw, 100vw" unoptimized={p.image?.startsWith('http://')} style={{objectFit:'cover'}} />
      </div>
      <div className="space-y-4">
        <h1 className="text-3xl font-semibold">{p.name}</h1>
        <div className="text-slate-700">{p.description}</div>
        <div className="text-2xl font-bold">{price}</div>
        {isSample ? (
          <p className="text-sm text-slate-600">Sample product. Price and availability are for preview only.</p>
        ) : (
          <>
            <p className="storefront-status" data-status={inStock ? 'available' : 'sold_out'}>{inStock ? 'Available' : 'Out of stock'}</p>
            <AddToCartButton
              id={p.id}
              disabled={!inStock}
              label={inStock ? 'Add to Cart' : 'Sold out'}
              className="bg-[#6FAF3D] hover:bg-[#5F9B34] text-white px-4 py-2"
            />
            <script
              type="application/ld+json"
              dangerouslySetInnerHTML={{ __html: JSON.stringify(jsonLd).replace(/</g, '\\u003c') }}
            />
          </>
        )}
      </div>
      </main>
    </div>
  )
}
