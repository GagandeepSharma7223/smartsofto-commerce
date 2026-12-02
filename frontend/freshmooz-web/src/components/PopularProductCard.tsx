import Link from 'next/link'
import ImageWithFallback from '@/components/ImageWithFallback'
import { formatStorefrontPrice, hasPopularPrimaryImage, type StorefrontProduct } from '@/lib/storefront'
import AddToCartButton from './AddToCartButton'

export default function PopularProductCard({ product }: { product: StorefrontProduct }) {
  const href = `/product/${product.slug}`
  const hasPrimary = hasPopularPrimaryImage(product)
  const image = (hasPrimary ? product.primaryImageUrl :
    product.image === product.primaryImageUrl ? product.legacyImage : product.image) || '/media/placeholder.svg'
  const price = formatStorefrontPrice(product.price, product.currency)
  const availability = product.isSample ? 'Sample product' : product.availability === 'sold_out'
    ? 'Out of stock'
    : product.availability === 'limited'
      ? 'Limited'
      : 'Available'

  return (
    <article className="popular-product-card storefront-surface flex h-full min-w-0 flex-col overflow-hidden">
      <Link
        href={href}
        className="popular-product-card__media group"
        aria-label={`View details for ${[product.name, product.size, price, availability].filter(Boolean).join(', ')}`}
      >
        <ImageWithFallback
          src={image}
          fallbackSrc={hasPrimary ? product.legacyImage : undefined}
          alt={product.name}
          fill
          sizes="(min-width: 1280px) 310px, (min-width: 1024px) 25vw, (min-width: 768px) 33vw, 50vw"
          className="object-contain p-3"
        />
        {product.badge ? <span className="popular-product-card__badge">{product.badge}</span> : null}
      </Link>

      <div className="flex flex-1 flex-col p-2.5 sm:p-3">
        <div className="min-w-0 space-y-1">
          <p className="text-xs font-bold uppercase tracking-[0.09em] text-[var(--color-accent)]">{product.category}</p>
          <Link href={href} className="block rounded-sm focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--color-primary)] focus-visible:ring-offset-2">
            <h3 className="break-words text-base font-semibold leading-tight text-[var(--color-primary-strong)] sm:text-lg">{product.name}</h3>
          </Link>
          <span className="storefront-status" data-status={product.availability}>{availability}</span>
        </div>

        <div className="mt-auto pt-2">
          <div className="flex flex-wrap items-baseline justify-between gap-x-2 gap-y-0.5 border-t border-[var(--color-border)] pt-2">
            {product.size && <span className="text-xs font-medium text-[var(--color-text-muted)]">{product.size}</span>}
            <span className="ml-auto text-base font-semibold tabular-nums text-[var(--color-primary-strong)] sm:text-lg">{price}</span>
          </div>

          <div className="mt-2">
            <AddToCartButton
              id={product.id}
              disabled={product.availability === 'sold_out'}
              label={product.isSample ? 'Preview only' : product.availability === 'sold_out' ? 'Sold out' : 'Add to cart'}
              className="min-h-11 w-full rounded-[var(--radius-md)] bg-[var(--color-primary)] px-2 py-2 text-sm text-white hover:bg-[var(--color-primary-strong)] focus-visible:ring-2 focus-visible:ring-[var(--color-primary)] focus-visible:ring-offset-2"
            />
          </div>
        </div>
      </div>
    </article>
  )
}
