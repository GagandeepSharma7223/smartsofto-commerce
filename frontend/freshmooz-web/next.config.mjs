const configuredMediaBase = process.env.NEXT_PUBLIC_PRODUCT_MEDIA_BASE
const mediaOrigin = configuredMediaBase ? new URL(configuredMediaBase) : null
if (mediaOrigin && (mediaOrigin.protocol !== 'https:' || mediaOrigin.port || mediaOrigin.username ||
  mediaOrigin.password || mediaOrigin.search || mediaOrigin.hash || mediaOrigin.pathname === '/')) {
  throw new Error('Configure an HTTPS product-media base with a dedicated path.')
}

/** @type {import('next').NextConfig} */
const nextConfig = {
  distDir: '.next-local',
  reactStrictMode: true,
  poweredByHeader: false,
  async headers() {
    return [{ source: '/:path*', headers: [
      { key: 'Content-Security-Policy', value: "frame-ancestors 'none'; object-src 'none'; base-uri 'self'" },
      { key: 'X-Content-Type-Options', value: 'nosniff' },
      { key: 'Referrer-Policy', value: 'strict-origin-when-cross-origin' }
    ] }, { source: '/reset-password', headers: [
      { key: 'Referrer-Policy', value: 'no-referrer' },
      { key: 'Cache-Control', value: 'private, no-store' },
    ] }]
  },
  images: {
    maximumRedirects: 0,
    remotePatterns: [
      { protocol: 'https', hostname: 'api.smartsofto.com', port: '', pathname: '/media/**', search: '' },
      { protocol: 'https', hostname: 'api.smartsofto.com', port: '', pathname: '/product-media/**', search: '' },
      { protocol: 'https', hostname: 'freshmooz.com', port: '', pathname: '/media/**', search: '' },
      { protocol: 'https', hostname: 'freshmooz.com', port: '', pathname: '/product-media/**', search: '' },
      ...(mediaOrigin ? [new URL(mediaOrigin.href.replace(/\/$/, '') + '/**')] : [])
    ]
  }
}

export default nextConfig
