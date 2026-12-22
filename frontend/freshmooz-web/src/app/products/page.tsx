import ProductsClientVariants from './ProductsClientVariants'
import Link from 'next/link'
import { fetchStorefrontCategories } from '@/lib/api'

export const metadata = {
  title: 'Products',
  description: 'Browse the FreshMooz catalogue of dairy, traditional favourites, and everyday essentials.'
}

export default async function CatalogPage({ searchParams }: { searchParams: Promise<{ q?: string; category?: string | string[] }> }) {
  const { category: selectedCategory, q } = await searchParams
  const categories = await fetchStorefrontCategories().catch(() => [])
  const categorySlug = typeof selectedCategory === 'string' ? selectedCategory : ''
  const category = categories.find(option => option.slug === categorySlug)
  return (
    <main id="main-content" className="storefront-shell space-y-5 py-6 sm:py-8">
      <nav aria-label="Breadcrumb" className="flex flex-wrap items-center gap-2 text-sm text-[var(--color-text-muted)]">
        <Link href="/" className="hover:underline">Home</Link>
        <span aria-hidden="true">/</span>
        {category ? <>
          <Link href="/products" className="hover:underline">Products</Link>
          <span aria-hidden="true">/</span>
          <span aria-current="page">{category.name}</span>
        </> : <span aria-current="page">Products</span>}
      </nav>
      <h1 className="text-3xl font-bold tracking-tight sm:text-4xl">{category?.name ?? 'Shop products'}</h1>

      <ProductsClientVariants initialQuery={typeof q === 'string' ? q : ''} categories={categories} categorySlug={categorySlug} />
    </main>
  )
}
