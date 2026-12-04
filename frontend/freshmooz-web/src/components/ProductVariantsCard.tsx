"use client"
import Link from 'next/link'
import ImageWithFallback from '@/components/ImageWithFallback'
import { formatStorefrontPrice } from '@/lib/storefront'

type Variant = { id: string; label: string; price: number; availability: 'available' | 'limited' | 'sold_out' }
type Group = { baseName: string; description?: string; defaultSlug?: string; image?: string; fallbackImage?: string; category?: string; variants: Variant[] }

export default function ProductVariantsCard({ group }: { group: Group }) {
  const href = `/product/${group.defaultSlug}`
  const price = formatStorefrontPrice(Math.min(...group.variants.map(variant => variant.price)), 'INR')
  const soldOut = group.variants.every(variant => variant.availability === 'sold_out')
  const availability = soldOut
    ? 'Out of stock'
    : !group.variants.some(variant => variant.availability === 'available')
      ? 'Limited'
      : 'Available'

  return (
    <article className="product-card catalog-product-card storefront-surface">
      <Link href={href} className="catalog-product-card__media" aria-label={`View options for ${group.baseName}`}>
        <ImageWithFallback
          src={group.image || '/media/placeholder.svg'}
          fallbackSrc={group.fallbackImage}
          alt={group.baseName}
          fill
          sizes="(min-width: 1024px) 25vw, (min-width: 768px) 33vw, (min-width: 360px) 50vw, 100vw"
          className="object-contain p-2"
        />
      </Link>

      <div className="catalog-product-card__body">
        <div className="min-w-0">
          <div className="catalog-product-card__meta-row">
            <p className="catalog-product-card__category">{group.category || 'Options'}</p>
            <span className="storefront-status" data-status={soldOut ? 'sold_out' : 'available'}>{availability}</span>
          </div>
          <Link href={href} className="catalog-product-card__title-link">
            <h3 className="catalog-product-card__title">{group.baseName}</h3>
          </Link>
          {group.description?.trim() && <p className="catalog-product-card__blurb">{group.description}</p>}
        </div>

        <div className="catalog-product-card__footer">
          <div className="catalog-product-card__price-row">
            <span className="catalog-product-card__size">
              {[...new Set(group.variants.map(variant => variant.label.trim()).filter(Boolean))].join(' · ')}
            </span>
            <span className="catalog-product-card__prices">
              <span className="catalog-product-card__price">From {price}</span>
            </span>
          </div>
          <div className="catalog-product-card__actions">
            <Link href={href} className="catalog-product-card__button catalog-product-card__button--primary">
              Choose options
            </Link>
          </div>
        </div>
      </div>
    </article>
  )
}
