"use client"

import { useState } from 'react'
import { ZoomIn } from 'lucide-react'
import ImageWithFallback from '@/components/ImageWithFallback'
import { Dialog, DialogContent, DialogDescription, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import type { ProductGalleryImage as GalleryImage } from '@/lib/api'

export default function ProductImageGallery({ name, image, legacyImage, images = [] }: {
  name: string
  image?: string
  legacyImage?: string
  images?: GalleryImage[]
}) {
  const [selectedId, setSelectedId] = useState<string>()
  const [zoomed, setZoomed] = useState(false)
  const ordered = [...images].sort((a, b) => a.sortOrder - b.sortOrder)
  const active = ordered.find(x => x.id === selectedId) ?? ordered.find(x => x.isPrimary) ?? ordered[0]
  const placeholder = '/media/placeholder.svg'
  const source = active?.url || image || legacyImage || placeholder
  const activeIndex = Math.max(0, ordered.findIndex(item => item.id === active?.id))
  const pictureClass = 'relative block aspect-[4/3] max-h-[28rem] w-full overflow-hidden rounded-[var(--radius-lg)] border border-[var(--color-border)] bg-white'
  const picture = <ImageWithFallback key={source} src={source} fallbackSrc={legacyImage}
    alt={name} fill sizes="(min-width: 768px) 50vw, 100vw" unoptimized className="object-contain p-3 sm:p-5" />

  function select(id: string) {
    setSelectedId(id)
    setZoomed(false)
  }

  const thumbnails = (label: string) => ordered.length > 1 && (
    <ul className="flex flex-wrap gap-2" aria-label={label}>
      {ordered.map((item, index) => (
        <li key={item.id}>
          <button type="button" aria-label={`Show photo ${index + 1}`} aria-pressed={item.id === active?.id}
            onClick={() => select(item.id)}
            className="relative block h-14 w-14 overflow-hidden rounded-lg border border-[var(--color-border)] bg-white aria-pressed:border-[var(--color-primary)] aria-pressed:ring-1 aria-pressed:ring-[var(--color-primary)]">
            <ImageWithFallback src={item.url} alt="" fill sizes="56px" unoptimized={item.url.startsWith('http://')} className="object-contain p-1" />
          </button>
        </li>
      ))}
    </ul>
  )

  return (
    <section id="product-gallery" aria-label="Product images" className="min-w-0 scroll-mt-24 space-y-3">
      {source === placeholder ? <div className={pictureClass}>{picture}</div> : (
        <Dialog onOpenChange={open => { if (!open) setZoomed(false) }}>
          <DialogTrigger asChild>
            <button type="button" aria-label={`Enlarge ${name} photo`} className={`${pictureClass} cursor-zoom-in`}>
              {picture}
              <span aria-hidden="true" className="absolute bottom-3 right-3 rounded-full border border-[var(--color-border)] bg-white p-2 text-[var(--color-primary)]"><ZoomIn size={18} /></span>
            </button>
          </DialogTrigger>
          <DialogContent className="max-h-[92dvh] max-w-3xl overflow-y-auto" onKeyDown={event => {
            if (zoomed || ordered.length < 2 || (event.key !== 'ArrowLeft' && event.key !== 'ArrowRight')) return
            event.preventDefault()
            const offset = event.key === 'ArrowRight' ? 1 : -1
            select(ordered[(activeIndex + offset + ordered.length) % ordered.length].id)
          }}>
            <DialogTitle className="pr-10">{name}</DialogTitle>
            <DialogDescription className="sr-only">Enlarge the photo or choose a different thumbnail.</DialogDescription>
            <div key={`${source}:${zoomed}`} tabIndex={zoomed ? 0 : undefined} aria-label={zoomed ? 'Scroll to explore the enlarged photo' : undefined}
              className="h-[min(48dvh,28rem)] overflow-auto rounded-lg bg-white">
              <div className={zoomed ? 'relative h-[200%] w-[200%]' : 'relative h-full w-full'}>
                <ImageWithFallback src={source} fallbackSrc={legacyImage} alt={name} fill sizes={zoomed ? '140vw' : '90vw'} unoptimized className="object-contain" />
              </div>
            </div>
            <div className="flex flex-wrap items-center justify-between gap-2">
              {thumbnails('Choose a zoom photo')}
              <button type="button" className="storefront-button-secondary min-h-10" onClick={() => setZoomed(value => !value)}>
                {zoomed ? 'Reset zoom' : 'Zoom in'}
              </button>
            </div>
          </DialogContent>
        </Dialog>
      )}
      {thumbnails('Product photos')}
    </section>
  )
}
