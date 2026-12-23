"use client"

import Link from 'next/link'
import { Suspense, useEffect, useMemo, useRef, useState } from 'react'
import { usePathname, useRouter, useSearchParams } from 'next/navigation'
import { Menu, Search, X, ArrowRight } from 'lucide-react'
import CartIcon from '@/components/CartIcon'
import ImageWithFallback from '@/components/ImageWithFallback'
import UserMenu from '@/components/UserMenu'
import { DeliveryButton, useDelivery } from './DeliveryLocation'
import { Sheet, SheetClose, SheetContent, SheetHeader, SheetTitle, SheetTrigger, SheetDescription } from './ui/sheet'
import { fetchProducts, fetchStorefrontCategories, type StorefrontCategory } from '@/lib/api'
import { categoryHref, compareStorefrontVariants, formatStorefrontPrice, groupStorefrontProducts, normalizeStorefrontProducts, matchesProduct, type StorefrontProduct } from '@/lib/storefront'

const information = [['Our Quality', '/#quality'], ['About Us', '/about'], ['Contact Us', '/contact']]

export default function SiteHeader() {
  const pathname = usePathname()
  const header = useRef<HTMLElement>(null)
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
  const [drawer, setDrawer] = useState(false)
  const menu = useRef<HTMLButtonElement>(null)
  const delivery = useDelivery()
  const [categories, setCategories] = useState<StorefrontCategory[]>([])
  useEffect(() => {
    let current = true
    fetchStorefrontCategories().then(list => { if (current) setCategories(list) }).catch(() => {})
    return () => { current = false }
  }, [])
  const threshold = delivery.terms?.freeDeliveryThreshold
  const announcement = !delivery.terms ? 'Check delivery availability in your area'
    : !delivery.terms.serviceable ? 'Check another delivery location'
    : threshold && delivery.terms.deliveryCharge !== 0 ? 'Free delivery on orders of ' + formatStorefrontPrice(threshold,'INR') + ' or more after discounts'
    : 'Delivering to ' + delivery.pin
  const links = [['Shop all products','/products'],['Categories',categories.some(c=>c.showOnHomepage)?'/#categories':'/products'],
    ['Account','/profile'],['My orders','/orders'],...information,['Help and support','/contact']]

  return <>
    <div className="top-announcement bg-[var(--color-primary-strong)] text-white">
      <div className="storefront-shell flex min-h-10 items-center justify-between gap-4 text-sm">
        <DeliveryButton className="announcement-action">{announcement}</DeliveryButton>
        <nav aria-label="About FreshMooz" className="hidden shrink-0 gap-6 lg:flex">
          {information.map(([label,href])=><a key={href} href={href} className="hover:underline">{label}</a>)}
        </nav>
      </div>
    </div>
    <header ref={header} className="shopping-header">
      <div className="storefront-shell shopping-row">
        <Sheet open={drawer} onOpenChange={setDrawer}>
          <SheetTrigger asChild>
            <button ref={menu} className="grid size-11 place-items-center lg:hidden" aria-label="Open navigation menu"><Menu /></button>
          </SheetTrigger>
          <SheetContent side="left" className="overflow-y-auto bg-white p-5">
            <SheetHeader><SheetTitle>FreshMooz navigation</SheetTitle><SheetDescription>Shopping and account</SheetDescription></SheetHeader>
            <nav className="mt-5 grid gap-1 text-sm font-semibold">
              <button className="min-h-11 text-left text-[var(--color-primary)]" onClick={() => {
                setDrawer(false)
                if (menu.current) delivery.open(menu.current)
              }}>Check delivery availability</button>
              {links.map(([label,href])=><SheetClose asChild key={label}>
                <a aria-current={pathname===href?'page':undefined} className="border-b border-[var(--color-border)] py-3" href={href}>{label}</a>
              </SheetClose>)}
            </nav>
          </SheetContent>
        </Sheet>
        <Link href="/" className="min-w-0"><img src="/media/logo.png" alt="FreshMooz logo" className="shopping-logo" /></Link>
        <div className="hidden lg:block"><DeliveryButton>{delivery.pin ? undefined : "Set PIN code"}</DeliveryButton></div>
        <Suspense><LiveSearch key={pathname} categories={categories} /></Suspense>
        <UserMenu />
        <CartIcon className="shopping-cart" />
      </div>
    </header>
    {pathname !== '/checkout' && pathname !== '/order/success' &&
      <Suspense><CategoryNavigation categories={categories} /></Suspense>}
  </>
}

function shopUrl(search: string, key: string, value: string) {
  const params = new URLSearchParams(search)
  if (value) params.set(key, value)
  else params.delete(key)
  return params.size ? '/products?' + params : '/products'
}

function CategoryNavigation({categories}: {categories: StorefrontCategory[]}) {
  const path = usePathname()
  const params = useSearchParams()
  const selected = path === '/products' ? params.get('category') ?? '' : null
  const link = (slug: string) => shopUrl(selected === null ? '' : params.toString(), 'category', slug)
  return <nav className="shopping-categories" aria-label="Product categories">
    <div className="storefront-shell flex items-center gap-2 overflow-x-auto py-2">
      <Link href={link("")} aria-current={selected===''?'page':undefined}>Shop all</Link>
      {categories.map(c=><Link key={c.id} href={link(c.slug)} aria-current={selected===c.slug?'page':undefined}>{c.name}</Link>)}
    </div>
  </nav>
}

function LiveSearch({categories}: {categories: StorefrontCategory[]}) {
  const router = useRouter()
  const input = useRef<HTMLInputElement>(null)
  const box = useRef<HTMLDivElement>(null)
  const onShop = usePathname() === '/products'
  const params = useSearchParams()
  const filter = onShop ? params.get('q') ?? '' : ''
  const [query, setQuery] = useState(filter)
  useEffect(() => setQuery(filter), [filter])
  const [open, setOpen] = useState(false)
  const [active, setActive] = useState(-1)
  const [products, setProducts] = useState<StorefrontProduct[]>()
  const [error, setError] = useState(false)
  const [ready, setReady] = useState('')
  const term = query.trim().toLowerCase()
  const show = open && term.length >= 2
  const all = shopUrl(onShop ? params.toString() : '', 'q', query.trim())
  useEffect(() => {
    if (!show) return
    const controller = new AbortController()
    const timeout = setTimeout(()=>controller.abort(), 8300)
    let current = true
    const timer = setTimeout(async () => {
      try {
        if (!products) {
          const items = await fetchProducts({fresh:true,signal:controller.signal})
          if (current) setProducts(normalizeStorefrontProducts(items.filter(item=>item.isActive !== false)))
        }
      } catch { if (current) setError(true) }
      finally { if (current) setReady(term) }
    },300)
    return () => { current=false; clearTimeout(timer); clearTimeout(timeout); controller.abort() }
  },[term,show])
  const matches = useMemo(() => groupStorefrontProducts(products ?? []).map(family =>
    family.filter(p=>matchesProduct(p,term)).sort(compareStorefrontVariants)[0])
    .filter(Boolean).sort((a,b)=>Number(b.name.toLowerCase().startsWith(term))-Number(a.name.toLowerCase().startsWith(term)))
    .slice(0,5),[products,term])
  const choices = [
    ...matches.map(p=>({href:'/product/'+p.slug, label:p.name, product:p})),
    ...categories.filter(c=>c.name.toLowerCase().includes(term)).slice(0,3).map(c=>({href:categoryHref(c.slug),label:'Shop '+c.name,product:null})),
    {href:all,label:'View all results',product:null}
  ]
  const loaded = ready===term && !error
  function dismiss(restore=false) {
    setOpen(false); setActive(-1); setReady(''); setError(false); setProducts(undefined)
    if (restore) input.current?.focus({preventScroll:true})
  }
  useEffect(()=>{
    if (!show) return
    const outside = (event:PointerEvent) => { if (!box.current?.contains(event.target as Node)) dismiss() }
    document.addEventListener('pointerdown',outside)
    return ()=>document.removeEventListener('pointerdown',outside)
  },[show])
  useEffect(()=>{ if(active>=0) document.getElementById('suggestion-'+active)?.scrollIntoView({block:'nearest'}) },[active])
  return <div className="live-search" ref={box} onBlur={e=>{if(!e.currentTarget.contains(e.relatedTarget))dismiss()}}
    onKeyDown={e=>{ if(e.key==='Escape' && show){e.preventDefault();dismiss(true)} }}>
    <Search size={20} aria-hidden="true" />
    <input ref={input} role="combobox" aria-label="Search products" aria-autocomplete="list" aria-expanded={show}
      aria-controls={show?'shop-suggestions':undefined} aria-activedescendant={show && active>=0?'suggestion-'+active:undefined}
      autoComplete="off" placeholder="Search for paneer, ghee, sweets and more..." value={query}
      type="search" onClick={()=>setOpen(!onShop)}
      onChange={e=>{
        const next = e.target.value
        setQuery(next)
        if (onShop) {
          window.history.replaceState(null, '', shopUrl(location.search, 'q', next))
          window.scrollTo(0, 0)
        }
        if(next.trim().toLowerCase()===term)return
        setOpen(!onShop);setActive(-1);setError(false);setReady('')
      }}
      onKeyDown={e=>{
        if (e.nativeEvent.isComposing) return
        if (e.key==='Enter' && term) {
          e.preventDefault()
          const href = show && loaded && active>=0 ? choices[active].href : all
          dismiss(); router.push(href)
        } else if (['ArrowUp','ArrowDown'].includes(e.key) && term.length>=2) {
          e.preventDefault();setOpen(true)
          if(loaded)setActive(i=>e.key==='ArrowDown'?(i+1)%choices.length:i<=0?choices.length-1:i-1)
        }
      }} />
    {show && <button aria-label="Close search" className="grid size-11 place-items-center" onClick={()=>dismiss(true)}><X size={18}/></button>}
    {show && <div className="search-panel">
      <div role="status" className="text-sm">
        {error ? 'The live catalogue is temporarily unavailable. Try again.' : !loaded ? 'Searching…' : choices.length===1 ? 'No matching products.' : ''}
      </div>
      <div role="listbox" aria-label="Search suggestions" id="shop-suggestions">
        {loaded && choices.map(({href,label,product:p},i)=><Link key={href} role="option" id={'suggestion-'+i} aria-selected={i===active}
          href={href} onClick={()=>dismiss()} prefetch={false}>
          {p && <ImageWithFallback src={p.primaryImageUrl || p.image || '/media/placeholder.svg'} alt="" width={44} height={44} className="size-11 object-contain" />}
          <span className="min-w-0 flex-1 break-words">{label}
            {p && <small className="block font-normal">{p.size}{p.availability==='sold_out'?' · Out of stock':''}</small>}</span>
          {p ? formatStorefrontPrice(p.price,p.currency) : <ArrowRight size={16}/>}
        </Link>)}
      </div>
    </div>}
  </div>
}
