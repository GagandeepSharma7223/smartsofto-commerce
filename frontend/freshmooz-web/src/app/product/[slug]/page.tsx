import { cache } from 'react'
import { notFound } from 'next/navigation'
import { fetchProduct, fetchProducts } from '@/lib/api'
import { categoryHref, compareStorefrontVariants, formatStorefrontPrice, groupStorefrontProducts, hasPopularPrimaryImage, normalizeStorefrontProducts, storefrontGroupKey, weightToGrams } from '@/lib/storefront'
import ProductImageGallery from '@/components/ProductImageGallery'
import ImageWithFallback from '@/components/ImageWithFallback'
import ProductPurchaseControls from './ProductPurchaseControls'
import Link from 'next/link'
import type { Metadata } from 'next'
import type { ReactNode } from 'react'

export const dynamic = 'force-dynamic'

type Props = { params: Promise<{ slug: string }> }
const loadCatalogue = cache(() => fetchProducts({ fresh: true }))

const loadProduct = cache(async (slug: string) => {
  try {
    const id = /^[1-9]\d*$/.test(slug) ? slug : (await loadCatalogue()).find(item => item.slug === slug && item.isActive !== false)?.id
    const product = id ? await fetchProduct(id) : null
    return product ? { kind: 'live', product } as const : { kind: 'missing' } as const
  } catch {
    return { kind: 'unavailable' } as const
  }
})

export async function generateMetadata({ params }: Props): Promise<Metadata> {
  const result = await loadProduct((await params).slug)
  if (result.kind !== 'live') {
    return {
      title: 'Product unavailable',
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
  const [result, list] = await Promise.all([
    loadProduct((await params).slug),
    loadCatalogue().catch(() => [])
  ])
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
  const live = result.product
  const [p] = normalizeStorefrontProducts([live])
  const category = p.categorySlug && p.categoryName ? { href: categoryHref(p.categorySlug), name: p.categoryName } : null
  const catalogue = normalizeStorefrontProducts(list.filter(item => item.isActive !== false && item.id !== p.id))
  const group = storefrontGroupKey(p)
  const variants = [p, ...catalogue.filter(item => storefrontGroupKey(item) === group)]
    .map(item => ({ item, size: item.size.trim() }))
    .sort((a, b) => weightToGrams(a.size) - weightToGrams(b.size))
  const related = groupStorefrontProducts(catalogue.filter(item => storefrontGroupKey(item) !== group
    && item.availability === 'available' && hasPopularPrimaryImage(item)))
    .map(items => items.sort(compareStorefrontVariants)[0])
    .sort((a, b) => Number(b.categoryId === p.categoryId) - Number(a.categoryId === p.categoryId)).slice(0, 4)
  const stock = p.availability === 'available' ? Math.max(0, Math.floor(live.quantity ?? 0)) : 0
  const inStock = stock > 0
  const images = live.images ?? []

  const jsonLd = {
    '@context': 'https://schema.org',
    '@type': 'Product',
    name: p.name,
    description: p.description,
    sku: live?.sku,
    offers: {
      '@type': 'Offer',
      priceCurrency: p.currency,
      price: p.price,
      availability: inStock ? 'https://schema.org/InStock' : 'https://schema.org/OutOfStock'
    }
  }

  return (
    <main id="main-content" className="storefront-shell space-y-8 py-6 sm:space-y-10 sm:py-10">
      <nav aria-label="Breadcrumb" className="text-sm text-[var(--color-text-muted)]">
        <ol className="flex flex-wrap items-center gap-x-2 gap-y-1">
          <li><Link href="/" className="hover:underline">Home</Link></li>
          <li><span aria-hidden="true" className="mr-2">/</span><Link href="/products" className="hover:underline">Products</Link></li>
          {category && <li><span aria-hidden="true" className="mr-2">/</span><Link href={category.href} className="hover:underline">{category.name}</Link></li>}
          <li aria-current="page" className="font-semibold text-[var(--color-primary-strong)]"><span aria-hidden="true" className="mr-2">/</span>{p.name}</li>
        </ol>
      </nav>

      <div className="grid items-start gap-6 md:grid-cols-2 lg:gap-12">
        <ProductImageGallery key={p.id} name={p.name} image={live.primaryImageUrl || p.image} legacyImage={live.legacyImage} images={images} />
        <div className="storefront-surface min-w-0 space-y-5 p-5 sm:p-6 lg:p-8">
          <div className="space-y-2">
            {category && <Link href={category.href} className="storefront-kicker hover:underline">{category.name}</Link>}
            <h1 className="storefront-heading break-words">{p.name}</h1>
            <div className="flex flex-wrap items-center gap-x-3 gap-y-2">
              <span className="text-sm font-semibold text-[var(--color-text-muted)]">Pack size: {p.size.trim() || 'Not specified'}</span>
              <span className="storefront-status" data-status={inStock ? 'available' : 'sold_out'}>{inStock ? 'In stock' : 'Out of stock'}</span>
            </div>
          </div>

          <div className="space-y-1 border-b border-[var(--color-border)] pb-4">
            <p className="text-3xl font-bold text-[var(--color-primary-strong)]">{formatStorefrontPrice(p.price, p.currency)}</p>
            {Number(live.gstRate) > 0 && <p className="text-sm text-[var(--color-text-muted)]">Inclusive of GST</p>}
            {live.sku && <p className="break-words text-sm text-[var(--color-text-muted)]">SKU: {live.sku}</p>}
          </div>

          {variants.length > 1 && (
            <fieldset className="min-w-0">
              <legend className="mb-2 text-sm font-semibold">Pack size</legend>
              <ul className="flex flex-wrap gap-2">
                {variants.map(({ item, size }) => (
                  <li key={item.id}>
                    <Link href={`/product/${item.slug}`} prefetch={false} scroll={false}
                      aria-current={item.id === p.id ? 'page' : undefined}
                      className="inline-flex min-h-11 flex-col items-center justify-center gap-0.5 rounded-[var(--radius-md)] border border-[var(--color-border)] bg-white px-4 py-2 text-sm font-semibold hover:border-[var(--color-primary)] aria-[current=page]:border-[var(--color-primary)] aria-[current=page]:bg-[var(--color-primary-soft)]">
                      {size || `Pack size not specified · Product ${item.id}`}
                      {item.availability === 'sold_out' && <span className="text-xs font-normal text-[var(--color-text-muted)]">Sold out</span>}
                    </Link>
                  </li>
                ))}
              </ul>
            </fieldset>
          )}

          <div className="break-words rounded-lg border border-[var(--color-border)] p-3 text-sm">
            <strong>Allergen information</strong>
            {p.allergens?.trim() ? <p className="whitespace-pre-line">{p.allergens}</p> :
              <p>Allergen details are unavailable. <Link className="underline" href="/contact#enquiry">Check with us before ordering</Link>.</p>}
          </div>
          <ProductPurchaseControls key={p.id} id={p.id} stock={stock} />
        </div>
      </div>

      <section aria-label="Product information" className="storefront-surface divide-y divide-[var(--color-border)] overflow-hidden">
        {p.description.trim() && <InformationSection title="Description" initiallyOpen><p className="whitespace-pre-line">{p.description}</p></InformationSection>}
        {(p.ingredients?.trim() || p.nutrition?.trim()) && (
          <InformationSection title="Ingredients & Nutrition">
            {p.ingredients?.trim() && <p className="whitespace-pre-line"><strong>Ingredients:</strong> {p.ingredients}</p>}
            {p.nutrition?.trim() && <p className="whitespace-pre-line"><strong>Nutrition:</strong> {p.nutrition}</p>}
            {images.length > 0 && <a href="#product-gallery" className="font-semibold underline">View packaging photos</a>}
          </InformationSection>
        )}
        {p.storageInstructions?.trim() && <InformationSection title="Storage instructions"><p className="whitespace-pre-line">{p.storageInstructions}</p></InformationSection>}
        <InformationSection title="Shipping & Returns">
          <ul className="flex flex-wrap gap-x-5 gap-y-2">
            <li><Link href="/shipping-and-delivery-policy" className="font-semibold underline">Shipping and Delivery Policy</Link></li>
            <li><Link href="/cancellation-and-refund-policy" className="font-semibold underline">Cancellation and Refund Policy</Link></li>
          </ul>
        </InformationSection>
      </section>

      {related.length > 0 && (
        <section aria-labelledby="related-products-title" className="space-y-4">
          <h2 id="related-products-title" className="storefront-heading">You may also like</h2>
          <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
            {related.map(item => (
              <Link key={item.id} href={`/product/${item.slug}`} className="popular-product-card storefront-surface flex min-w-0 flex-col overflow-hidden focus-visible:ring-2 focus-visible:ring-[var(--color-primary)] focus-visible:ring-offset-2">
                <div className="popular-product-card__media">
                  <ImageWithFallback src={item.primaryImageUrl || '/media/placeholder.svg'} fallbackSrc={item.legacyImage}
                    alt="" fill sizes="(min-width: 1024px) 25vw, 50vw" className="object-contain p-3" />
                </div>
                <div className="flex flex-1 flex-col gap-1 border-t border-[var(--color-border)] p-3 text-[var(--color-primary-strong)]">
                  <h3 className="break-words text-base font-semibold leading-tight">{item.name}</h3>
                  <p className="mt-auto font-semibold tabular-nums">{formatStorefrontPrice(item.price, item.currency)}</p>
                </div>
              </Link>
            ))}
          </div>
        </section>
      )}
      <script type="application/ld+json" dangerouslySetInnerHTML={{ __html: JSON.stringify(jsonLd).replace(/</g, '\\u003c') }} />
    </main>
  )
}

function InformationSection({ title, initiallyOpen, children }: { title: string; initiallyOpen?: boolean; children: ReactNode }) {
  return (
    <details open={initiallyOpen} className="group">
      <summary className="flex min-h-12 cursor-pointer list-none items-center justify-between gap-3 px-5 py-3 font-semibold text-[var(--color-primary-strong)] sm:px-6 [&::-webkit-details-marker]:hidden">
        {title}<span aria-hidden="true" className="transition-transform group-open:rotate-45">+</span>
      </summary>
      <div className="px-5 pb-4 text-sm leading-7 text-[var(--color-text-muted)] sm:px-6">{children}</div>
    </details>
  )
}
