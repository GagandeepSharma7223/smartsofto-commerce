import { DeliveryButton } from './DeliveryLocation'
import Link from 'next/link'
import { ArrowRight, CheckCircle2 } from 'lucide-react'
import ImageWithFallback from '@/components/ImageWithFallback'
import { formatStorefrontPrice, type StorefrontProduct } from '@/lib/storefront'

export default function HomeHero({ products }: {
  products: StorefrontProduct[]
}) {
  return (
    <section className="home-hero overflow-hidden">
      <div className="storefront-shell grid min-w-0 items-center gap-8 py-5 md:py-11 lg:min-h-[28rem] lg:grid-cols-[0.94fr,1.06fr] lg:py-9">
        <div className="relative z-10 min-w-0 max-w-2xl">
          <h1 className="hero-heading mt-2 text-[var(--color-primary-strong)]">
            Everyday freshness, delivered with care.
          </h1>
          <p className="mt-4 max-w-xl text-base leading-7 text-[var(--color-text-muted)] sm:text-lg">
            Discover fresh dairy, traditional favourites and everyday essentials, all in one place.
          </p>
          <div className="mt-5 flex flex-wrap gap-3">
            <Link href="/products" className="hero-cta storefront-button-primary">
              Shop now <ArrowRight className="h-4 w-4" aria-hidden="true" />
            </Link>
            <DeliveryButton className="hero-cta storefront-button-secondary"><span className="sm:hidden">Check PIN</span><span className="hidden sm:inline">Check delivery availability</span></DeliveryButton>
          </div>
          <div className="mt-5 hidden md:flex flex-wrap gap-2 text-xs sm:text-sm font-medium text-[var(--color-primary-strong)] sm:flex-row sm:flex-wrap sm:gap-x-5">
            <span className="inline-flex items-center gap-2"><CheckCircle2 className="h-4 w-4 text-[var(--color-primary)]" aria-hidden="true" /> Secure payments</span>
            <span className="inline-flex items-center gap-2"><CheckCircle2 className="h-4 w-4 text-[var(--color-primary)]" aria-hidden="true" /> Order tracking</span>
            <span className="inline-flex items-center gap-2"><CheckCircle2 className="h-4 w-4 text-[var(--color-primary)]" aria-hidden="true" /> Customer support</span>
          </div>
        </div>

        {products.length > 0 && <div className="hero-showcase relative mx-auto min-w-0 w-full max-w-2xl" aria-label="Featured FreshMooz products">
          <div className="absolute -inset-7 rounded-full bg-[rgba(37,79,61,0.08)] blur-3xl" aria-hidden="true" />
          <div className="hero-floating-stage">

            <FeaturedProduct product={products[0]} position="main" />
            <FeaturedProduct product={products[1]} position="paneer" />
            <FeaturedProduct product={products[2]} position="jaggery" />
          </div>
        </div>}
      </div>
    </section>
  )
}

function FeaturedProduct({ product, position }: {
  product?: StorefrontProduct
  position: 'main' | 'paneer' | 'jaggery'
}) {
  if (!product) return null
  const main = position === 'main'
  const href = product ? '/product/' + product.slug : '/products'
  const details = product ? [product.size, formatStorefrontPrice(product.price, product.currency)].filter(Boolean).join(' · ') : ''

  return (
    <Link href={href} className={'hero-floating-product hero-floating-product-' + position}
      aria-label={product ? [product.name, details].filter(Boolean).join(', ') : 'Shop products'}>
      {main && <span className="hero-product-label hero-floating-badge">{product.featuredRank == null ? 'Featured pack' : 'FreshMooz Favourite'}</span>}
      <span className={main ? 'hero-floating-image-wrap' : 'hero-floating-thumb'}>
        <ImageWithFallback
          src={product?.primaryImageUrl || product?.image || '/media/placeholder.svg'}
          fallbackSrc={product?.primaryImageUrl ? product.legacyImage : undefined}
          alt=""
          fill
          priority={main}
          sizes={main ? '(min-width: 1024px) 27vw, (min-width: 640px) 58vw, 92vw' : '(min-width: 1024px) 19vw, (min-width: 640px) 42vw, 92vw'}
          className="hero-floating-image"
        />
      </span>
      <span className={main ? 'hero-floating-copy' : 'hero-floating-mini-copy'}>
        <span className="min-w-0">
          {product?.categoryName && <span className="hero-commerce-category">{product.categoryName}</span>}
          <span className={'hero-commerce-name break-words' + (main ? ' text-xl sm:text-2xl' : '')}>{product?.name ?? 'Browse products'}</span>
          {details && <span className="hero-floating-meta">{details}</span>}
        </span>
        <span className={main ? 'hero-commerce-action' : 'hero-commerce-action hero-commerce-action-icon'}>
          {main && <span>{product ? 'View product' : 'Shop products'}</span>}
          <ArrowRight className="hero-commerce-arrow h-4 w-4" aria-hidden="true" />
        </span>
      </span>
    </Link>
  )
}

