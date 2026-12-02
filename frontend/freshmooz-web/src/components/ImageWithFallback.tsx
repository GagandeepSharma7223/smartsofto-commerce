"use client"
import Image, { ImageProps } from 'next/image'
import { useState } from 'react'

type Props = ImageProps & { fallbackSrc?: string }
const placeholder = '/media/placeholder.svg'

export default function ImageWithFallback({ src, alt, fallbackSrc = placeholder, ...rest }: Props) {
  const [failure, setFailure] = useState<{ src: ImageProps['src']; stage: number }>()
  const stage = failure?.src === src ? failure.stage : 0
  const resolved = stage >= 2 ? placeholder : !src || stage === 1 ? fallbackSrc : src
  return (
    <Image
      {...rest}
      alt={alt}
      src={resolved}
      onError={() => setFailure({ src, stage: stage > 0 || resolved === fallbackSrc ? 2 : 1 })}
    />
  )
}

