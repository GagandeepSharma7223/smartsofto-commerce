"use client"
import { useEffect, useMemo, useState } from 'react'
import { useRouter } from 'next/navigation'
import { fetchProducts, type StorefrontCategory } from '@/lib/api'
import ProductCard from '@/components/ProductCard'
import ProductVariantsCard from '@/components/ProductVariantsCard'
import { categoryHref, compareStorefrontVariants, groupStorefrontProducts, normalizeStorefrontProducts, storefrontGroupKey, weightToGrams, type StorefrontProduct } from '@/lib/storefront'

export default function ProductsClientVariants({ categories, categorySlug }: { categories: StorefrontCategory[]; categorySlug: string }) {
  const router = useRouter()
  const [items, setItems] = useState<StorefrontProduct[] | null>(null)
  const [loadFailed, setLoadFailed] = useState(false)
  const [sort, setSort] = useState('featured')
  const [query, setQuery] = useState('')
  const selectCategory = (slug: string) => router.replace(slug ? categoryHref(slug) : '/products', { scroll: false })

  useEffect(() => {
    const controller = new AbortController()
    const timeout = setTimeout(() => controller.abort(), 5000)
    let current = true
    fetchProducts({ fresh: true, signal: controller.signal })
      .then(products => { if (current) setItems(normalizeStorefrontProducts(products)) })
      .catch(() => { if (current) setLoadFailed(true) }).finally(() => clearTimeout(timeout))
    return () => { current = false; clearTimeout(timeout); controller.abort() }
  }, [])

  const catalogueItems = useMemo(() => items || [], [items])

  const grouped = useMemo(() => {
    const normalizedQuery = query.trim().toLowerCase()
    return groupStorefrontProducts(catalogueItems).filter(variants => variants.some(item => {
      return (!categorySlug || item.categorySlug === categorySlug)
        && `${item.name} ${item.category} ${item.size} ${item.description}`.toLowerCase().includes(normalizedQuery)
    })).sort((a, b) => {
      if (sort === 'price-low') return Math.min(...a.map(p => p.price)) - Math.min(...b.map(p => p.price))
      if (sort === 'price-high') return Math.min(...b.map(p => p.price)) - Math.min(...a.map(p => p.price))
      if (sort === 'name') return a[0].name.localeCompare(b[0].name)
      return Number(b.some(p => p.availability !== 'sold_out')) - Number(a.some(p => p.availability !== 'sold_out'))
        || (a[0].featuredRank ?? Infinity) - (b[0].featuredRank ?? Infinity)
        || a[0].name.localeCompare(b[0].name)
    })
  }, [catalogueItems, categorySlug, query, sort])

  return (
    <section className="catalog-main-area" aria-label="Product catalogue">
      {categories.length > 0 && (
        <div className="flex flex-wrap gap-2" role="group" aria-label="Filter by category">
          {[{ slug: '', name: 'All products' }, ...categories].map(option => (
            <button key={option.slug} type="button" aria-pressed={categorySlug === option.slug}
              onClick={() => selectCategory(option.slug)}
              className="rounded-full border border-[var(--color-border)] bg-white px-3 py-1.5 text-sm font-semibold text-[var(--color-primary-strong)] hover:border-[var(--color-primary)] aria-pressed:border-[var(--color-primary)] aria-pressed:bg-[var(--color-primary)] aria-pressed:text-white">
              {option.name}
            </button>
          ))}
        </div>
      )}
      <div className="catalog-toolbar">
        <p className="catalog-toolbar__count" aria-live="polite">
          {items && <>
          {grouped.length} {grouped.length === 1 ? 'product' : 'products'}
          </>}
        </p>

        <div className="catalog-toolbar__controls">
          <label className="catalog-toolbar__field">
            <span>Search</span>
            <input
              value={query}
              onChange={(event) => setQuery(event.target.value)}
              placeholder="Search products"
              className="catalog-toolbar__input"
              type="search"
            />
          </label>

          <label className="catalog-toolbar__field">
            <span>Sort</span>
            <select className="catalog-toolbar__select" value={sort} onChange={(event) => setSort(event.target.value)}>
              <option value="featured">Featured</option>
              <option value="name">Name A-Z</option>
              <option value="price-low">Price: low to high</option>
              <option value="price-high">Price: high to low</option>
            </select>
          </label>
        </div>
      </div>

      {loadFailed ? (
        <p role="status" className="catalog-empty-state">Products are temporarily unavailable.</p>
      ) : !items ? (
        <p role="status" className="catalog-empty-state">Loading products…</p>
      ) : grouped.length ? (
        <div className="catalog-product-grid">
          {grouped.map(list => {
            if (list.length <= 1) {
              return <ProductCard key={list[0].id} product={list[0]} />
            }
            const variants = list
              .map((p) => ({
                id: p.id,
                label: p.size,
                price: p.price,
                availability: p.availability,
              }))
              .sort((a, b) => weightToGrams(a.label) - weightToGrams(b.label))
            const cover = [...list].sort(compareStorefrontVariants)[0]
            return <ProductVariantsCard key={storefrontGroupKey(cover)} group={{ baseName: cover.name, description: cover.description,
              image: cover.primaryImageUrl || cover.image, fallbackImage: cover.legacyImage, category: cover.category, defaultSlug: cover.slug, variants }} />
          })}
        </div>
      ) : (
        <div className="catalog-empty-state">
          <p>{query || categorySlug ? 'No products match your filters.' : 'No products are available to browse right now.'}</p>
          {(query || categorySlug) && <button type="button" onClick={() => { selectCategory(''); setSort('featured'); setQuery('') }}>
            Clear filters
          </button>}
        </div>
      )}
    </section>
  )
}
