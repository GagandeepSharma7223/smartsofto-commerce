"use client"

import Link from 'next/link'
import { Suspense, useEffect, useMemo, useRef, useState } from 'react'
import { usePathname, useRouter, useSearchParams } from 'next/navigation'
import CartIcon from '@/components/CartIcon'
import ImageWithFallback from '@/components/ImageWithFallback'
import UserMenu from '@/components/UserMenu'
import { CommandDialog, CommandEmpty, CommandGroup, CommandInput, CommandItem, CommandList } from '@/components/ui/command'
import { Sheet, SheetClose, SheetContent, SheetDescription, SheetHeader, SheetTitle, SheetTrigger } from '@/components/ui/sheet'
import { fetchProducts, fetchStorefrontCategories, type StorefrontCategory } from '@/lib/api'
import { categoryHref, compareStorefrontVariants, formatStorefrontPrice, groupStorefrontProducts, normalizeStorefrontProducts, storefrontGroupKey, type StorefrontProduct } from '@/lib/storefront'

const mainNav = [
  { label: 'Shop', href: '/products' },
  { label: 'Categories', href: '/#categories' },
  { label: 'Our Quality', href: '/#quality' },
  { label: 'About Us', href: '/about' },
  { label: 'Contact Us', href: '/contact' }
]

export default function SiteHeader() {
  const pathname = usePathname()
  const header = useRef<HTMLElement>(null)
  const isShop = (label: string) => pathname === '/products' && label === 'Shop'
  useEffect(() => {
    const element = header.current
    if (!element) return
    const root = document.documentElement
    let tracking = true
    let frame = 0
    const align = () => {
      cancelAnimationFrame(frame)
      frame = requestAnimationFrame(() => {
        if (!tracking || pathname !== '/') return
        const target = document.getElementById(location.hash.slice(1))
        if (target?.matches('main section')) target.scrollIntoView({ behavior: 'instant' })
      })
    }
    const resume = () => { tracking = true; align() }
    const stop = () => { tracking = false }
    const observer = new ResizeObserver(() => {
      root.style.setProperty('--storefront-header-height', element.offsetHeight + 'px')
      align()
    })
    observer.observe(element)
    observer.observe(document.body)
    window.addEventListener('hashchange', resume)
    window.addEventListener('pageshow', resume)
    window.addEventListener('popstate', resume)
    window.addEventListener('wheel', stop)
    window.addEventListener('touchmove', stop)
    window.addEventListener('keydown', stop)
    return () => {
      observer.disconnect()
      cancelAnimationFrame(frame)
      window.removeEventListener('hashchange', resume)
      window.removeEventListener('pageshow', resume)
      window.removeEventListener('popstate', resume)
      window.removeEventListener('wheel', stop)
      window.removeEventListener('touchmove', stop)
      window.removeEventListener('keydown', stop)
    }
  }, [pathname])
  const router = useRouter()
  const [isDrawerOpen, setIsDrawerOpen] = useState(false)
  const searchLauncher = useRef<HTMLButtonElement>(null)
  const menuLauncher = useRef<HTMLButtonElement>(null)
  const fromDrawer = useRef(false)
  const [isSearchOpen, setIsSearchOpen] = useState(false)
  const [isElevated, setIsElevated] = useState(false)
  const [query, setQuery] = useState('')
  const [products, setProducts] = useState<StorefrontProduct[]>([])
  const [searchFailed, setSearchFailed] = useState(false)
  const [categories, setCategories] = useState<StorefrontCategory[]>([])
  const navigation = mainNav.flatMap(item => item.href !== '/#categories' ? [item] : categories.length
    ? [{ ...item, href: categories.some(category => category.showOnHomepage) ? item.href : '/products' }] : [])

  useEffect(() => {
    let current = true
    setCategories([])
    fetchStorefrontCategories().then(data => { if (current) setCategories(data) }).catch(() => {})
    return () => { current = false }
  }, [pathname])

  useEffect(() => {
    if (!isSearchOpen) return
    let current = true
    setProducts([]); setSearchFailed(false)
    fetchProducts({ fresh: true })
      .then(items => { if (current) setProducts(normalizeStorefrontProducts(items)) })
      .catch(() => { if (current) setSearchFailed(true) })
    return () => { current = false }
  }, [isSearchOpen])

  useEffect(() => {
    const onScroll = () => setIsElevated(window.scrollY > 8)
    onScroll()
    window.addEventListener('scroll', onScroll, { passive: true })
    return () => window.removeEventListener('scroll', onScroll)
  }, [])

  useEffect(() => {
    setIsDrawerOpen(false)
    setIsSearchOpen(false)
    setQuery('')
  }, [pathname])

  const filteredProducts = useMemo(() => {
    const normalized = query.trim().toLowerCase()
    return groupStorefrontProducts(products).flatMap(variants => {
      const matching = variants.filter(product => `${product.name} ${product.category} ${product.blurb} ${product.size}`
        .toLowerCase().includes(normalized))
      const product = matching.sort(compareStorefrontVariants)[0]
      if (!product) return []
      return [{ product, variantCount: variants.length, price: Math.min(...variants.map(variant => variant.price)) }]
    }).slice(0, normalized ? 6 : 5)
  }, [products, query])

  const showCategoryStrip = categories.length > 0 && pathname !== '/checkout' && pathname !== '/order/success'

  return (
    <>
      <div className="top-announcement border-b border-[var(--color-border)] bg-[var(--color-primary-strong)] text-[0.82rem] text-white">
        <div className="storefront-shell flex min-h-10 min-w-0 items-center justify-center px-2 text-center font-medium leading-snug">
          <span className="hidden sm:inline">Quality products. Honest information. Easy ordering.</span>
          <span className="sm:hidden">Quality products. Easy ordering.</span>
        </div>
      </div>

      <header ref={header} className={`sticky top-0 z-[var(--z-header)] border-b border-[var(--color-border)] bg-[rgba(251,248,241,0.92)] backdrop-blur transition-shadow ${isElevated ? 'shadow-[0_12px_30px_rgba(29,36,31,0.08)]' : ''}`}>
        <div className="storefront-shell flex min-h-[4.75rem] items-center gap-2 py-3 sm:gap-3">
          <Sheet open={isDrawerOpen} onOpenChange={setIsDrawerOpen}>
            <SheetTrigger asChild>
              <button ref={menuLauncher}
                type="button"
                className="inline-flex h-11 w-11 shrink-0 items-center justify-center rounded-full border border-[var(--color-border)] bg-white lg:hidden"
                aria-label="Open navigation menu"
              >
                <MenuIcon />
              </button>
            </SheetTrigger>
            <SheetContent side="left" onCloseAutoFocus={e => { if (isSearchOpen) e.preventDefault() }} className="flex flex-col bg-[var(--color-page)] p-5 lg:hidden">
              <SheetHeader className="mb-6 pr-12">
                <img src="/media/logo.png" alt="FreshMooz logo" className="h-12 w-auto self-start" />
                <SheetTitle className="sr-only">FreshMooz navigation</SheetTitle>
                <SheetDescription className="sr-only">Browse FreshMooz shopping and account destinations.</SheetDescription>
              </SheetHeader>
              <button type="button" className="storefront-button-secondary mb-4 w-full" onClick={() => { fromDrawer.current = true; setIsDrawerOpen(false); setIsSearchOpen(true) }}>
                <SearchIcon />
                Search products
              </button>
              <div className="mb-6 rounded-[var(--radius-md)] border border-[var(--color-border)] bg-white p-3">
                <UserMenu />
              </div>
              <nav className="grid gap-2">
                {navigation.map(item => {
                  const NavLink = item.href.startsWith('/#') ? 'a' : Link
                  return (
                    <SheetClose asChild key={item.label}>
                      <NavLink href={item.href} aria-current={isShop(item.label) ? 'page' : undefined} className="rounded-[var(--radius-md)] border border-[var(--color-border)] bg-white px-4 py-3 font-semibold text-[var(--color-text)] aria-[current=page]:text-[var(--color-primary)]">
                        {item.label}
                      </NavLink>
                    </SheetClose>
                  )
                })}
                <SheetClose asChild>
                  <Link href="/orders" className="rounded-[var(--radius-md)] border border-[var(--color-border)] bg-white px-4 py-3 font-semibold text-[var(--color-text)]">
                    Account Orders
                  </Link>
                </SheetClose>
              </nav>
            </SheetContent>
          </Sheet>

          <Link href="/" className="min-w-0 shrink">
            <img src="/media/logo.png" alt="FreshMooz logo" className="h-11 max-w-[8rem] object-contain sm:h-16 sm:max-w-none" />
          </Link>

          <nav className="hidden flex-1 items-center justify-center gap-1 lg:flex">
            {navigation.map(item => {
              const NavLink = item.href.startsWith('/#') ? 'a' : Link
              return (
                <NavLink
                  key={item.label}
                  aria-current={isShop(item.label) ? 'page' : undefined}
                  href={item.href}
                  className={`rounded-full px-4 py-2 text-sm font-semibold transition focus-visible:outline-2 ${isShop(item.label) ? 'bg-[var(--color-primary)] text-white' : 'text-[var(--color-text)] hover:underline'}`}
                >
                  {item.label}
                </NavLink>
              )
            })}
          </nav>

          <div className="ml-auto flex items-center gap-2">
            <button
              type="button"
              className="hidden h-11 w-11 shrink-0 items-center justify-center gap-2 rounded-full border border-[var(--color-border)] bg-white px-0 text-sm font-semibold text-[var(--color-primary-strong)] transition hover:border-[var(--color-primary)] min-[430px]:inline-flex sm:w-auto sm:px-4"
              ref={searchLauncher}
              aria-label="Search products"
              onClick={() => { fromDrawer.current = false; setIsSearchOpen(true) }}
            >
              <SearchIcon />
              <span className="hidden sm:inline">Search</span>
            </button>
            <div className="hidden md:block">
              <UserMenu />
            </div>
            <CartIcon size="lg" showLabel={false} />
          </div>
        </div>

        {showCategoryStrip && (
          <Suspense fallback={null}>
            <CategoryNavigation categories={categories} isCatalogue={pathname === '/products'} />
          </Suspense>
        )}
      </header>

      <CommandDialog
        open={isSearchOpen}
        onOpenChange={setIsSearchOpen}
        onCloseAutoFocus={event => {
          const buttons = fromDrawer.current ? [menuLauncher, searchLauncher] : [searchLauncher, menuLauncher]
          const trigger = buttons.find(button => button.current?.getClientRects().length)?.current
          if (trigger) {
            event.preventDefault()
            trigger.focus({ preventScroll: true })
          }
        }}
        title="Search FreshMooz"
        description="Find products by name, category, or description."
      >
              <CommandInput
                value={query}
                onValueChange={setQuery}
                placeholder="Search products and categories"
                autoFocus
              />
              <CommandList>
                <CommandEmpty>{searchFailed ? 'The live catalogue is temporarily unavailable.' : 'No matching products. Try a simpler search.'}</CommandEmpty>
                <CommandGroup heading={query ? 'Matching products' : 'Popular products'}>
                  {filteredProducts.map(({ product, variantCount, price }) => (
                  <CommandItem
                    key={storefrontGroupKey(product)}
                    value={storefrontGroupKey(product)}
                    onSelect={() => {
                      setIsSearchOpen(false)
                      router.push(`/product/${product.slug}`)
                    }}
                  >
                    <div className="relative size-12 shrink-0 overflow-hidden rounded-[var(--radius-sm)] border border-[var(--color-border)] bg-white sm:size-14">
                      <ImageWithFallback src={product.primaryImageUrl || product.image || '/media/placeholder.svg'} fallbackSrc={product.legacyImage}
                        alt="" fill sizes="(min-width: 640px) 56px, 48px" className="object-contain p-1" />
                    </div>
                    <div className="flex min-w-0 flex-1 flex-wrap items-baseline justify-between gap-x-3 gap-y-1">
                      <div className="min-w-0">
                        <p className="break-words font-bold text-[var(--color-primary-strong)]">{product.name}</p>
                        <p className="text-xs text-[var(--color-text-muted)]">{[product.category, variantCount > 1 ? `${variantCount} options` : product.size].filter(Boolean).join(' · ')}</p>
                      </div>
                      <span className="shrink-0 text-sm font-semibold tabular-nums text-[var(--color-primary)]">
                        {variantCount > 1 && 'From '}{formatStorefrontPrice(price, product.currency)}
                      </span>
                    </div>
                  </CommandItem>
                  ))}
                </CommandGroup>
              </CommandList>
      </CommandDialog>
    </>
  )
}

function CategoryNavigation({ categories, isCatalogue }: { categories: StorefrontCategory[]; isCatalogue: boolean }) {
  const searchParams = useSearchParams()
  const selectedCategory = isCatalogue ? searchParams.get('category') : null

  return (
    <nav aria-label="Product categories" className="border-t border-[var(--color-border)] bg-white/75">
      <div className="hide-scrollbar storefront-shell flex gap-3 overflow-x-auto py-3 text-sm font-medium text-[var(--color-text-muted)] md:flex-wrap md:justify-center md:overflow-visible">
        {categories.map(category => (
          <Link
            key={category.id}
            href={categoryHref(category.slug)}
            aria-current={selectedCategory === category.slug ? 'page' : undefined}
            className="shrink-0 whitespace-nowrap rounded-full border border-[var(--color-border)] bg-white px-4 py-2 transition hover:border-[var(--color-primary)] hover:text-[var(--color-primary)] aria-[current=page]:border-[var(--color-primary)] aria-[current=page]:bg-[var(--color-primary)] aria-[current=page]:text-white"
          >
            {category.name}
          </Link>
        ))}
      </div>
    </nav>
  )
}

function SearchIcon() {
  return (
    <svg aria-hidden="true" viewBox="0 0 24 24" className="h-4 w-4" fill="none" stroke="currentColor" strokeWidth="2">
      <circle cx="11" cy="11" r="7" />
      <path d="M20 20l-3.5-3.5" />
    </svg>
  )
}

function MenuIcon() {
  return (
    <svg aria-hidden="true" viewBox="0 0 24 24" className="h-5 w-5" fill="none" stroke="currentColor" strokeWidth="2">
      <path d="M4 7h16M4 12h16M4 17h16" />
    </svg>
  )
}
