"use client"
import { useEffect, useMemo, useState } from 'react'
import Link from 'next/link'
import { useSearchParams } from 'next/navigation'
import { fetchProducts, priceCart } from '@/lib/api'
import ProductCard from '@/components/ProductCard'
import { readCart, subscribeToCart, matchesCartQuote } from '@/lib/cart'
import { formatStorefrontPrice, compareStorefrontVariants, groupStorefrontProducts, normalizeStorefrontProducts, storefrontGroupKey, matchesProduct, type StorefrontProduct } from '@/lib/storefront'

export default function ProductsClientVariants() {
  const params = useSearchParams()
  const categorySlug = params.get('category') || ''
  const query = params.get('q') || ''
  const stockOnly = params.get('stock') === '1'
  const sort = params.get('sort') || 'featured'
  const [attempt, retry] = useState(0)
  function filter(key: string, value: string) {
    const url = new URL(location.href)
    if (value) url.searchParams.set(key, value)
    else url.searchParams.delete(key)
    window.history.replaceState(null, '', url)
  }
  const [items, setItems] = useState<StorefrontProduct[] | null>(null)
  const [loadFailed, setLoadFailed] = useState(false)
  useEffect(() => {
    const controller = new AbortController()
    const timeout = setTimeout(() => controller.abort(), 5000)
    let current = true
    fetchProducts({ fresh: true, signal: controller.signal })
      .then(products => { if (current) setItems(normalizeStorefrontProducts(products)) })
      .catch(() => { if (current) setLoadFailed(true) }).finally(() => clearTimeout(timeout))
    return () => { current = false; clearTimeout(timeout); controller.abort() }
  }, [attempt])

  useEffect(() => {
    if (!items) return
    const y = window.history.state?.shopScroll
    if (typeof y === 'number') window.scrollTo({top: y, behavior: 'instant'})
  }, [items])

  const catalogueItems = useMemo(() => items || [], [items])

  const grouped = useMemo(() => {
    const normalizedQuery = query.trim().toLowerCase()
    return groupStorefrontProducts(catalogueItems).filter(variants =>
      (!stockOnly || variants.some(item => item.availability !== 'sold_out')) && variants.some(item => {
      return (!categorySlug || item.categorySlug === categorySlug)
        && matchesProduct(item, normalizedQuery)
    })).map(variants => [...variants].sort((a,b) => {
      if (sort === 'price-low' || sort === 'price-high') {
        return Number(a.availability === 'sold_out') - Number(b.availability === 'sold_out')
          || a.price - b.price || compareStorefrontVariants(a,b)
      }
      return compareStorefrontVariants(a,b)
    })).sort((a, b) => {
      if (sort === 'price-low' || sort === 'price-high') {
        return (a[0].price - b[0].price) * (sort === 'price-low' ? 1 : -1)
      }
      if (sort === 'name') return a[0].name.localeCompare(b[0].name)
      return Number(b.some(p => p.availability !== 'sold_out')) - Number(a.some(p => p.availability !== 'sold_out'))
        || (a[0].featuredRank ?? Infinity) - (b[0].featuredRank ?? Infinity)
        || a[0].name.localeCompare(b[0].name)
    })
  }, [catalogueItems, categorySlug, query, sort, stockOnly])

  return (
    <section className="catalog-main-area" aria-label="Product catalogue">
      <MobileBasket />
      <div className="catalog-toolbar">
        <p className="catalog-toolbar__count" aria-live="polite">
          {items && <>
          {grouped.length} {grouped.length === 1 ? 'product' : 'products'}
          </>}
        </p>

        <div className="catalog-toolbar__controls">
          <label className="flex min-h-11 items-center gap-2 text-sm font-semibold">
            <input type="checkbox" className="size-5 accent-[var(--color-primary)]" checked={stockOnly}
              onChange={e=>filter('stock', e.target.checked ? '1' : '')} />
            In stock only
          </label>

          <label className="catalog-toolbar__field">
            <span>Sort</span>
            <select className="catalog-toolbar__select" value={sort} onChange={(event) => filter('sort', event.target.value === 'featured' ? '' : event.target.value)}>
              <option value="featured">Featured</option>
              <option value="name">Name A-Z</option>
              <option value="price-low">Price: low to high</option>
              <option value="price-high">Price: high to low</option>
            </select>
          </label>
        </div>
      </div>

      {loadFailed ? (
        <p role="status" className="catalog-empty-state">Products are temporarily unavailable. <button className="underline" onClick={()=>{setLoadFailed(false); retry(n=>n+1)}}>Try again</button></p>
      ) : !items ? (
        <p role="status" className="catalog-empty-state">Loading products…</p>
      ) : grouped.length ? (
        <div className="catalog-product-grid" onClickCapture={e=>{
          if ((e.target as Element).closest('a') && !e.ctrlKey && !e.metaKey && !e.shiftKey)
            window.history.replaceState({shopScroll: window.scrollY}, '')
        }}>
          {grouped.map(list => {
            const cover = list[0]
            return <ProductCard key={storefrontGroupKey(cover) + ":" + cover.id} product={cover} variants={list} />
          })}
        </div>
      ) : (
        <div className="catalog-empty-state">
          <p>{query || categorySlug || stockOnly ? 'No products match your filters.' : 'No products are available to browse right now.'}</p>
          {(query || categorySlug || stockOnly) && <button type="button" onClick={() => { window.location.assign('/products') }}>
            Clear filters
          </button>}
        </div>
      )}
    </section>
  )
}

function MobileBasket() {
  const [count, setCount] = useState(0)
  const [subtotal, setSubtotal] = useState<number>()
  useEffect(() => {
    const mobile = window.matchMedia('(max-width: 767px)')
    let pending: AbortController | undefined
    let timer: ReturnType<typeof setTimeout>
    function cancel() {
      clearTimeout(timer)
      pending?.abort()
    }
    function sync() {
      cancel()
      const items = readCart()
      setCount(items.reduce((sum, line) => sum + line.qty, 0))
      setSubtotal(undefined)
      if (!mobile.matches || !items.length) return
      const { signal } = pending = new AbortController()
      timer = setTimeout(async () => {
        try {
          const quote = await priceCart(items.map(i => ({ productId:i.id, qty:i.qty })), signal)
          if (!signal.aborted && matchesCartQuote(items, quote))
            setSubtotal(quote.subtotal + (quote.promotion?.discount ?? 0))
        } catch { /* Cart provides validation and retry when a quote is unavailable. */ }
      }, 250)
    }
    const stop = subscribeToCart(sync)
    mobile.addEventListener('change', sync)
    return () => { cancel(); stop(); mobile.removeEventListener('change', sync) }
  }, [])
  return count ? <Link href="/cart" className="mobile-shop-action">
    <span aria-live="polite">{count} {count === 1 ? 'item' : 'items'}
      {subtotal != null && ' · Subtotal ' + formatStorefrontPrice(subtotal, 'INR')}</span>
    <strong>View cart</strong>
  </Link> : null
}
