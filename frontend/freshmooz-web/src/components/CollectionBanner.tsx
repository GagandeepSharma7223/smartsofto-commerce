import Image from 'next/image'
import Link from 'next/link'
import { ArrowRight } from 'lucide-react'
import lifestyleImage from '../../../public/media/homepage/traditional-collection.webp'

export default function CollectionBanner() {
  return (
    <section className="storefront-section py-8 sm:py-12">
      <div className="storefront-shell">
        <div className="collection-banner overflow-hidden rounded-[var(--radius-xl)] text-white shadow-[var(--shadow-soft)]">
          <div className="collection-banner-grid grid items-center gap-6 p-6 sm:p-8 lg:grid-cols-[0.92fr,1.08fr] lg:p-10">
            <div className="relative z-10 max-w-xl">
              <div className="collection-banner-kicker">MADE FOR INDIAN KITCHENS</div>
              <h2 className="mt-3 max-w-lg text-3xl font-semibold leading-tight text-white sm:text-4xl">Bring home the taste you love.</h2>
              <p className="collection-banner-copy mt-3 max-w-lg text-base leading-7 text-white/78">From everyday meals to special occasions, discover ingredients that make every recipe memorable.</p>
              <Link href="/products" className="collection-banner-cta mt-6 inline-flex min-h-12 items-center justify-center gap-2 rounded-[var(--radius-md)] bg-white px-6 py-3 font-bold text-[var(--color-primary-strong)] transition">
                Shop kitchen essentials <ArrowRight className="collection-banner-arrow h-4 w-4" aria-hidden="true" />
              </Link>
            </div>
            <div className="relative aspect-square overflow-hidden rounded-[var(--radius-lg)] sm:aspect-[4/3]">
              <Image src={lifestyleImage} alt="Indian dishes with flatbread and lime" fill sizes="(min-width: 1024px) 48vw, 88vw" className="object-cover object-[center_60%]" />
            </div>
          </div>
        </div>
      </div>
    </section>
  )
}
