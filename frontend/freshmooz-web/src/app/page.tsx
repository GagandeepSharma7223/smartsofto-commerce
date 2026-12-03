import Link from 'next/link'
import CategoryCard from '@/components/CategoryCard'
import CollectionBanner from '@/components/CollectionBanner'
import FeatureStrip from '@/components/FeatureStrip'
import HomeHero from '@/components/HomeHero'
import { NewsletterCard } from '@/components/HomeSupportForms'
import PopularProductCard from '@/components/PopularProductCard'
import { ShoppingSteps, WhyFreshMooz } from '@/components/StorefrontFeatures'
import { fetchProducts, fetchStorefrontCategories } from '@/lib/api'
import {
  compareStorefrontVariants,
  groupStorefrontProducts,
  getPopularProducts,
  normalizeStorefrontProducts,
  trustPoints,
} from '@/lib/storefront'

export default async function HomePage() {
  const [products, liveCategories] = await Promise.all([
    fetchProducts({ fresh: true }).then(items => normalizeStorefrontProducts(items)).catch(() => []),
    fetchStorefrontCategories().catch(() => []),
  ])
  const categories = liveCategories.filter(category => category.showOnHomepage)
  const popularProducts = getPopularProducts(products)
  const availablePicks = products.filter(product => product.categoryId != null).sort(compareStorefrontVariants)
  const featured = groupStorefrontProducts([...popularProducts, ...availablePicks]).slice(0, 3).map(variants => variants[0])
  return (
    <main id="main-content">
      <HomeHero products={featured} hasCategories={categories.length > 0} />
      <FeatureStrip items={trustPoints} />

      {categories.length > 0 && <section id="categories" className="storefront-section category-browser-section">
        <div className="storefront-shell space-y-5">
          <SectionIntro kicker="Shop by category" title="Good food starts with dependable essentials." copy="Browse everyday dairy, cooking staples, and traditional favourites for the recipes you make most." />
          <div className={`category-grid grid gap-3 ${categories.length === 5
            ? 'sm:grid-cols-4 lg:grid-cols-6 sm:[&>*]:col-span-2 sm:[&>*:last-child]:col-start-2 lg:[&>*:nth-child(4)]:col-start-2 lg:[&>*:last-child]:col-start-4'
            : 'sm:grid-cols-2 lg:grid-cols-3'}`}>
            {categories.map(category => (
              <CategoryCard key={category.id} category={category} />
            ))}
          </div>
        </div>
      </section>}

      <section id="popular-products" className="storefront-section bg-white">
        <div className="storefront-shell space-y-8">
          <div className="flex flex-col gap-5 md:flex-row md:items-end md:justify-between">
            <SectionIntro kicker="FreshMooz favourites" title="Popular picks" copy="Find familiar favourites and pantry essentials for the meals you love to make." />
            <Link href="/products" className="storefront-button-secondary shrink-0">View all products</Link>
          </div>
          {popularProducts.length ? (
            <div className="popular-products-grid grid grid-cols-2 items-stretch gap-3 md:grid-cols-3 lg:grid-cols-4">
              {popularProducts.map(product => <PopularProductCard key={product.id} product={product} />)}
            </div>
          ) : (
            <p className="storefront-copy">No featured products are available to display right now.</p>
          )}
        </div>
      </section>

      <CollectionBanner />
      <WhyFreshMooz />
      <ShoppingSteps />
      {process.env.NEXT_PUBLIC_NEWSLETTER_ENDPOINT?.trim() && (
        <section id="newsletter" className="newsletter-section storefront-section bg-[var(--color-accent-soft)]">
          <div className="storefront-shell grid gap-6 lg:grid-cols-[0.86fr,1.14fr] lg:items-center">
            <SectionIntro kicker="FreshMooz updates" title="Get FreshMooz updates" copy="Occasional notes about product additions and seasonal availability." />
            <NewsletterCard />
          </div>
        </section>
      )}
    </main>
  )
}

function SectionIntro({ kicker, title, copy }: { kicker: string; title: string; copy: string }) {
  return (
    <div className="max-w-2xl">
      <div className="storefront-kicker">{kicker}</div>
      <h2 className="storefront-heading">{title}</h2>
      <p className="mt-3 storefront-copy">{copy}</p>
    </div>
  )
}
