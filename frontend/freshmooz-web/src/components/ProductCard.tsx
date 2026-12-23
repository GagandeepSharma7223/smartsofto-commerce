"use client"
import { useState } from 'react'
import Link from 'next/link'
import ImageWithFallback from '@/components/ImageWithFallback'
import { weightToGrams, unitPrice, hasPopularPrimaryImage, formatStorefrontPrice, type StorefrontProduct } from '@/lib/storefront'
import AddToCartButton from './AddToCartButton'

export default function ProductCard({ product: initial, variants = [initial], popular }: {
  product: StorefrontProduct; variants?: StorefrontProduct[]; popular?: boolean
}) {
  const [selection, select] = useState(initial.id)
  const product = variants.find(p => p.id === selection) ?? initial
  const packs = [...variants].sort((a,b) => weightToGrams(a.size) - weightToGrams(b.size))
  const image = hasPopularPrimaryImage(product) ? product.primaryImageUrl :
    product.image === product.primaryImageUrl ? product.legacyImage : product.image
  const href = `/product/${product.slug}`
  const currentPrice = formatStorefrontPrice(product.price, product.currency)
  const compareAt = product.compareAtPrice && product.compareAtPrice > product.price
    ? formatStorefrontPrice(product.compareAtPrice, product.currency)
    : null
  const availability = product.isSample ? 'Sample product' : product.availability === 'sold_out'
    ? 'Out of stock'
    : product.availability === 'limited'
      ? 'Limited'
      : 'Available'

  return (
    <article className={'product-card catalog-product-card storefront-surface' + (popular ? ' popular-product-card' : '')}>
      <Link href={href} className={popular ? "catalog-product-card__media popular-product-card__media" : "catalog-product-card__media"} aria-label={["View details for " + product.name, product.size, currentPrice, availability].filter(Boolean).join(", ")}>
        <ImageWithFallback
          key={product.id} src={image || '/media/placeholder.svg'}
          fallbackSrc={product.primaryImageUrl ? product.legacyImage : undefined}
          alt={product.name}
          fill
          sizes="(min-width: 1024px) 25vw, (min-width: 768px) 33vw, (min-width: 360px) 50vw, 100vw"
          className="object-contain p-2"
        />
        {product.badge ? <span className="catalog-product-card__badge">{product.badge}</span> : null}
      </Link>

      <div className="catalog-product-card__body">
        <div className="min-w-0">
          <div className="catalog-product-card__meta-row">
            <p className="catalog-product-card__category">{product.category}</p>
            <span className="storefront-status" data-status={product.availability}>{availability}</span>
          </div>
          <Link href={href} className="catalog-product-card__title-link">
            <h3 className="catalog-product-card__title">{product.name}</h3>
          </Link>
        </div>

        <div className="catalog-product-card__footer">
          <div className="catalog-product-card__price-row">
            {packs.length > 1 ? <select className="catalog-product-card__size" aria-label={'Pack size for ' + product.name}
              value={product.id} onChange={e => select(e.target.value)}>
              {packs.map(p => <option key={p.id} value={p.id} disabled={p.availability==='sold_out'}>
                {p.size || p.name}{p.availability==='sold_out' ? ' · Out of stock' : ''}
              </option>)}
            </select> : <span className="catalog-product-card__size">{product.size}</span>}
            <span className="catalog-product-card__prices">
              <span className="catalog-product-card__price">{currentPrice}</span>
              {compareAt ? <span className="catalog-product-card__compare">{compareAt}</span> : null}
            </span>
          </div>
          {unitPrice(product) && <span className="text-xs text-[var(--color-text-muted)]">{unitPrice(product)}</span>}
          <div className="catalog-product-card__actions">
            <AddToCartButton
              key={product.id} id={product.id} stock={product.quantity} inline
              disabled={product.isSample || product.availability === 'sold_out'}
              label={product.isSample ? 'Preview only' : product.availability === 'sold_out' ? 'Sold out' : 'Add to cart'}
              className="catalog-product-card__button catalog-product-card__button--primary"
            />
          </div>
        </div>
      </div>
    </article>
  )
}
