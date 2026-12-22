import { get } from 'node:https'

// The public QA hostname rejects the droplet's public IP. Use the existing
// loopback-only allowance with Nginx's exact QA vhost and normal TLS verification.
export async function GET(request: Request, { params }: { params: Promise<{ product: string; photo: string }> }) {
  const { product, photo } = await params
  if (process.env.NEXT_PUBLIC_PRODUCT_MEDIA_BASE !== 'https://qa-api.smartsofto.com/product-media' ||
      new URL(request.url).search || !/^[1-9]\d{0,9}$/.test(product) || !/^[a-f0-9]{32}\.webp$/.test(photo)) {
    return new Response(null, { status: 404 })
  }
  return new Promise<Response>(resolve => {
    const fail = () => resolve(new Response(null, { status: 502 }))
    const host = 'qa-api.smartsofto.com'
    const upstream = get({
      hostname: '127.0.0.1', servername: host, headers: { Host: host },
      path: '/product-media/' + product + '/' + photo, timeout: 8000
    }, res => {
      if (res.statusCode !== 200 || res.headers['content-type'] !== 'image/webp') {
        res.destroy()
        resolve(new Response(null, { status: res.statusCode === 404 ? 404 : 502 }))
        return
      }
      const chunks: Uint8Array[] = []
      let bytes = 0
      res.on('data', chunk => {
        bytes += chunk.length
        if (bytes > 16 * 1024 * 1024) { res.destroy(); fail() }
        else chunks.push(chunk)
      })
      res.on('error', fail)
      res.on('end', () => resolve(new Response(new Uint8Array(Buffer.concat(chunks)), {
        headers: { 'Content-Type': 'image/webp', 'X-Content-Type-Options': 'nosniff', 'Cache-Control': 'private, no-store' }
      })))
    })
    upstream.on('timeout', () => upstream.destroy(new Error('QA media timeout')))
    upstream.on('error', fail)
  })
}
