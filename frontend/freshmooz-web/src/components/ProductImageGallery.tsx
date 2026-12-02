"use client"

import { useState } from 'react'
import ImageWithFallback from '@/components/ImageWithFallback'
import type { ProductGalleryImage as GalleryImage } from '@/lib/api'

export default function ProductImageGallery({ name, image, legacyImage, images = [] }: {
  name: string
  image?: string
  legacyImage?: string
  images?: GalleryImage[]
}) {
  const [selectedId, setSelectedId] = useState<string>()
  const [loadedImage, setLoadedImage] = useState<{ source: string; url: string }>()
  const ordered = [...images].sort((a, b) => a.sortOrder - b.sortOrder)
  const active = ordered.find(x => x.id === selectedId) ?? ordered.find(x => x.isPrimary) ?? ordered[0]
  const placeholder = '/media/placeholder.svg'
  const source = active?.url || image || legacyImage || placeholder
  const fullSize = loadedImage?.source === source ? loadedImage.url : source

  return (
    <section id="product-gallery" aria-label="Product images" className="min-w-0 scroll-mt-24 space-y-3">
      <div className="relative aspect-[4/3] max-h-[28rem] overflow-hidden rounded-[var(--radius-lg)] border border-[var(--color-border)] bg-white">
        <ImageWithFallback key={source} src={source} fallbackSrc={legacyImage}
          alt={name} fill sizes="(min-width: 768px) 50vw, 100vw" unoptimized
          onLoad={event => setLoadedImage({ source, url: event.currentTarget.getAttribute('src') || source })}
          className="object-contain p-3 sm:p-5" />
      </div>
      {ordered.length > 1 && (
        <ul className="flex flex-wrap gap-2" aria-label="Product photos">
          {ordered.map((item, index) => (
            <li key={item.id}>
              <button type="button" aria-label={`Show photo ${index + 1}`} aria-pressed={item.id === active?.id}
                onClick={() => setSelectedId(item.id)}
                className="relative block h-14 w-14 overflow-hidden rounded-lg border border-[var(--color-border)] bg-white aria-pressed:border-[var(--color-primary)] aria-pressed:ring-1 aria-pressed:ring-[var(--color-primary)]">
                <ImageWithFallback src={item.url} alt="" fill sizes="56px" unoptimized={item.url.startsWith('http://')} className="object-contain p-1" />
              </button>
            </li>
          ))}
        </ul>
      )}
      {fullSize !== placeholder && <a href={fullSize} target="_blank" rel="noreferrer" className="inline-block text-sm font-semibold text-[var(--color-primary)] underline">Open full-size image (new tab)</a>}
    </section>
  )
}
