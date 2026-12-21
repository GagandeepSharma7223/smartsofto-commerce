import type { MetadataRoute } from 'next'

export default function robots(): MetadataRoute.Robots {
  if (process.env.NEXT_PUBLIC_API_BASE?.replace(/\/+$/, '') === 'https://qa-api.smartsofto.com') {
    return { rules: { userAgent: '*', disallow: '/' } }
  }
  return {
    rules: {
      userAgent: '*',
      allow: '/',
    },
    sitemap: 'https://freshmooz.com/sitemap.xml',
  }
}

