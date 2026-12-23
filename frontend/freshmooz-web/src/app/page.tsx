import Link from 'next/link'
import CategoryCard from '@/components/CategoryCard'
import CollectionBanner from '@/components/CollectionBanner'
import FeatureStrip from '@/components/FeatureStrip'
import HomeHero from '@/components/HomeHero'
import { NewsletterCard } from '@/components/HomeSupportForms'
import ProductCard from '@/components/ProductCard'
import { ShoppingSteps, WhyFreshMooz } from '@/components/StorefrontFeatures'
import { fetchProducts, fetchStorefrontCategories } from '@/lib/api'
import {
  compareStorefrontVariants,
  groupStorefrontProducts,
  storefrontGroupKey, hasPopularPrimaryImage,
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
  const eligible = products.filter(p => p.availability !== 'sold_out')
  const popularProducts = getPopularProducts(eligible)
  const availablePicks = eligible.filter(product => product.categoryId != null).sort(compareStorefrontVariants)
  const families = groupStorefrontProducts(products)
  const popularGroups = new Set(popularProducts.map(storefrontGroupKey))
  const alternatives = availablePicks.filter(p => hasPopularPrimaryImage(p) && !popularGroups.has(storefrontGroupKey(p)))
  const featured = groupStorefrontProducts([...alternatives, ...popularProducts, ...availablePicks]).slice(0, 3).map(variants => variants[0])
  return (
    <main id="main-content" className="home-page">
      <HomeHero products={featured} />
      <FeatureStrip items={trustPoints} />

      {categories.length > 0 && <section id="categories" className="storefront-section category-browser-section">
        <div className="storefront-shell space-y-5">
          <SectionIntro title="Shop by category" copy="Find your everyday favourites." />
          <div className="category-grid flex flex-wrap justify-center gap-3">
            {categories.map(category => (
              <CategoryCard key={category.id} category={category} />
            ))}
          </div>
        </div>
      </section>}

      {popularProducts.length > 0 && <section id="popular-products" className="storefront-section bg-white">
        <div className="storefront-shell space-y-8">
          <div className="flex flex-col gap-5 md:flex-row md:items-end md:justify-between">
            <SectionIntro kicker="FreshMooz favourites" title="Popular picks" copy="Find familiar favourites and pantry essentials for the meals you love to make." />
            <Link href="/products" className="storefront-button-secondary shrink-0">View all products</Link>
          </div>
          <div className="popular-products-grid grid grid-cols-2 items-stretch gap-3 md:grid-cols-3 lg:grid-cols-4">
            {popularProducts.map(product => <ProductCard popular key={product.id} product={product} variants={families.find(list => list.includes(product))} />)}
          </div>
        </div>
      </section>}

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

function SectionIntro({ kicker, title, copy }: { kicker?: string; title: string; copy: string }) {
  return (
    <div className="max-w-2xl">
      {kicker && <div className="storefront-kicker">{kicker}</div>}
      <h2 className="storefront-heading">{title}</h2>
      <p className="mt-3 storefront-copy">{copy}</p>
    </div>
  )
}
