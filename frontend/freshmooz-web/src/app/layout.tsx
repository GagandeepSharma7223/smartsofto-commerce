import './globals.css'
import './landing.css'
import type { Metadata } from 'next'
import { Manrope } from 'next/font/google'
import { DeliveryProvider } from '@/components/DeliveryLocation'
import AuthGate from '@/components/AuthGate'
import SiteFooter from '@/components/SiteFooter'
import SiteHeader from '@/components/SiteHeader'
import { StorefrontChrome } from '@/components/CustomerAuthLayout'

const manrope = Manrope({
  subsets: ['latin'],
  weight: ['400', '500', '600', '700'],
  display: 'swap',
  variable: '--font-manrope',
})

export const metadata: Metadata = {
  metadataBase: new URL('https://freshmooz.com'),
  title: {
    default: 'FreshMooz | Quality food and household favourites',
    template: '%s | FreshMooz'
  },
  description: 'Shop FreshMooz for trusted dairy, pantry essentials, traditional favourites, and selected products for everyday living.',
  icons: {
    icon: [
      { url: '/favicon.ico', type: 'image/x-icon', sizes: '16x16 32x32 48x48' },
      { url: '/icon-192.png', type: 'image/png', sizes: '192x192' }
    ],
    apple: { url: '/apple-touch-icon.png', type: 'image/png', sizes: '180x180' }
  },
  openGraph: {
    title: 'FreshMooz',
    description: 'A premium food storefront for dairy, pantry essentials, and traditional favourites.',
    url: 'https://freshmooz.com',
    siteName: 'FreshMooz',
    type: 'website'
  },
  alternates: {
    canonical: '/'
  }
}

export default function RootLayout({ children }: { children: React.ReactNode }) {
  return (
    <html lang="en" className={manrope.variable}>
      <body>
        <AuthGate />
        <a href="#main-content" className="skip-link">Skip to content</a>
        <DeliveryProvider>
        <StorefrontChrome header={<SiteHeader />} footer={<SiteFooter />}>
          {children}
        </StorefrontChrome>
        </DeliveryProvider>
      </body>
    </html>
  )
}
