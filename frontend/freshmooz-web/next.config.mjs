/** @type {import('next').NextConfig} */
const nextConfig = {
  distDir: '.next-local',
  reactStrictMode: true,
  async headers() {
    return [{ source: '/reset-password', headers: [
      { key: 'Referrer-Policy', value: 'no-referrer' },
      { key: 'Cache-Control', value: 'private, no-store' },
    ] }]
  },
  images: {
    remotePatterns: [
      { protocol: 'https', hostname: '**' }
    ]
  }
}

export default nextConfig
