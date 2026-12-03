import ProductsClientVariants from './ProductsClientVariants'
import { fetchStorefrontCategories } from '@/lib/api'

export const metadata = {
  title: 'Products',
  description: 'Browse the FreshMooz catalogue of dairy, traditional favourites, and everyday essentials.'
}

export default async function CatalogPage({ searchParams }: { searchParams: { category?: string | string[] } }) {
  const categories = await fetchStorefrontCategories().catch(() => [])
  const categorySlug = typeof searchParams.category === 'string' ? searchParams.category : ''
  return (
    <main id="main-content" className="storefront-shell space-y-6 py-10">
      <div className="flex flex-col gap-4">
        <div className="space-y-3">
          <div className="storefront-kicker">Catalogue</div>
          <div>
            <h1 className="text-3xl font-semibold tracking-tight">Browse products</h1>
            <p className="storefront-copy max-w-[31ch] break-words sm:max-w-2xl">Explore the live FreshMooz catalogue with the same product links and cart behavior used on the homepage.</p>
          </div>
        </div>
      </div>

      <ProductsClientVariants categories={categories} categorySlug={categorySlug} />
    </main>
  )
}
