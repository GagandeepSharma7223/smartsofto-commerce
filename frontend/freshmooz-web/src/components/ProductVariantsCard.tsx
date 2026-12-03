"use client"
import Link from 'next/link'
import { useState } from 'react'
import ImageWithFallback from '@/components/ImageWithFallback'
import { formatStorefrontPrice } from '@/lib/storefront'

type Variant = { id: string; label: string; price: number; currency?: string; slug?: string; availability?: 'available' | 'limited' | 'sold_out'; image?: string; fallbackImage?: string }
type Group = { baseName: string; description?: string; defaultSlug?: string; image?: string; fallbackImage?: string; category?: string; variants: Variant[] }

export default function ProductVariantsCard({ group }: { group: Group }) {
  const firstAvailable = group.variants.find((variant) => variant.availability !== 'sold_out') || group.variants[0]
  const [selectedId, setSelectedId] = useState<string>()
  const selected = group.variants.find(variant => variant.id === selectedId)
  const slug = selected?.slug || group.defaultSlug || firstAvailable?.slug
  const href = slug ? `/product/${slug}` : '/products'
  const prices = group.variants.map((variant) => variant.price).filter((price) => Number.isFinite(price))
  const minPrice = prices.length ? Math.min(...prices) : 0
  const maxPrice = prices.length ? Math.max(...prices) : 0
  const currency = (selected ?? firstAvailable)?.currency === 'USD' ? 'USD' : 'INR'
  const money = (value: number) => formatStorefrontPrice(value, currency)
  const price = selected ? money(selected.price) : minPrice === maxPrice ? money(minPrice) : `${money(minPrice)} – ${money(maxPrice)}`
  const allSoldOut = group.variants.every((variant) => variant.availability === 'sold_out')
  const soldOut = selected ? selected.availability === 'sold_out' : allSoldOut
  const availability = soldOut
    ? 'Out of stock'
    : group.variants.some((variant) => variant.availability === 'limited')
      ? 'Limited'
      : 'Available'

  return (
    <article className="product-card catalog-product-card storefront-surface">
      <Link href={href} className="catalog-product-card__media" aria-label={`View options for ${group.baseName}`}>
        <ImageWithFallback
          src={(selected ? selected.image : group.image) || '/media/placeholder.svg'}
          fallbackSrc={selected ? selected.fallbackImage : group.fallbackImage}
          alt={group.baseName}
          fill
          sizes="(min-width: 1280px) 20vw, (min-width: 768px) 42vw, 92vw"
          style={{ objectFit: 'contain', padding: '0.95rem' }}
        />
        <span className="catalog-product-card__badge">{group.variants.length} options</span>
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
            <div className="catalog-product-card__size flex flex-wrap gap-2">
              {group.variants.map((variant) => variant.slug && variant.label && (
                <button
                  key={variant.id}
                  type="button"
                  onClick={() => setSelectedId(variant.id)}
                  aria-pressed={selected?.id === variant.id}
                  aria-label={`${group.baseName} ${variant.label}${variant.availability === 'sold_out' ? ', sold out' : ''}`}
                  className="rounded-md border border-[var(--color-border)] px-2 py-1 aria-pressed:border-[var(--color-primary)] aria-pressed:bg-[var(--color-primary-soft)]"
                >
                  {variant.label}
                </button>
              ))}
            </div>
            <span className="catalog-product-card__prices">
              <span className="catalog-product-card__price">{price}</span>
            </span>
          </div>
          <div className="catalog-product-card__actions">
            <Link href={href} className="catalog-product-card__button catalog-product-card__button--primary">
              {selected ? 'View selected pack' : 'Choose options'}
            </Link>
            <span className="catalog-product-card__option-note">{group.variants.length} sizes</span>
          </div>
        </div>
      </div>
    </article>
  )
}
