"use client"
import Image, { ImageProps } from 'next/image'
import { useState } from 'react'

type Props = ImageProps & { fallbackSrc?: string }
const placeholder = '/media/placeholder.svg'

// Only the QA optimizer needs an internal source. The original URL still serves
// full-size images directly to an authorized browser.
function optimizerSource(src: ImageProps['src'], direct?: boolean) {
  const base = process.env.NEXT_PUBLIC_PRODUCT_MEDIA_BASE
  if (!direct && typeof src === 'string' && base === 'https://qa-api.smartsofto.com/product-media' &&
      src.startsWith(base + '/') && /^\/[1-9]\d{0,9}\/[a-f0-9]{32}\.webp$/.test(src.slice(base.length))) {
    return '/qa-product-media' + src.slice(base.length)
  }
  return src
}

export default function ImageWithFallback({ src, alt, fallbackSrc = placeholder, ...rest }: Props) {
  const [failure, setFailure] = useState<{ src: ImageProps['src']; stage: number }>()
  const stage = failure?.src === src ? failure.stage : 0
  const resolved = stage >= 2 ? placeholder : !src || stage === 1 ? fallbackSrc : src
  return (
    <Image
      {...rest}
      alt={alt}
      src={optimizerSource(resolved, rest.unoptimized)}
      onError={() => setFailure({ src, stage: stage > 0 || resolved === fallbackSrc ? 2 : 1 })}
    />
  )
}

