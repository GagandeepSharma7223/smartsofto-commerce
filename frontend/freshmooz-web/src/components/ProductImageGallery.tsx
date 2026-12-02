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
  const active = images.find(x => x.id === selectedId) ?? images.find(x => x.isPrimary) ?? images[0]
  const source = active?.url || image || '/media/placeholder.svg'

  return (
    <div className="min-w-0 space-y-3">
      <div className="relative aspect-square overflow-hidden rounded-2xl bg-[#f7f3ea]">
        <ImageWithFallback key={source} src={source} fallbackSrc={legacyImage}
          alt={name} fill sizes="(min-width: 768px) 50vw, 100vw"
          unoptimized={!!active || source.startsWith('http://')}
          className={active ? 'object-contain' : 'object-cover'} />
      </div>
      {images.length > 1 && (
        <ul className="flex flex-wrap gap-2" aria-label="Product photos">
          {images.map((item, index) => (
            <li key={item.id}>
              <button type="button" aria-label={`Show photo ${index + 1}`} aria-pressed={item.id === active?.id}
                onClick={() => setSelectedId(item.id)}
                className="relative block h-14 w-14 overflow-hidden rounded-lg border border-[#E7E1D6] bg-[#f7f3ea] aria-pressed:border-[var(--color-primary)] aria-pressed:ring-1 aria-pressed:ring-[var(--color-primary)]">
                <ImageWithFallback src={item.url} alt="" fill sizes="56px" className="object-contain" />
              </button>
            </li>
          ))}
        </ul>
      )}
      {active && <a href={active.url} target="_blank" rel="noreferrer" className="inline-block text-sm text-[var(--color-primary)] underline">View full-size image</a>}
    </div>
  )
}
