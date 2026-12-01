import Link from 'next/link'
import StorefrontInfoPage from '@/components/StorefrontInfoPage'

export const metadata = {
  title: 'About Us',
  alternates: { canonical: '/about' }
}

export default function Page() {
  return (
    <StorefrontInfoPage title={metadata.title}>
      <p>FreshMooz is an online storefront for dairy essentials, traditional foods, and pantry staples.</p>
      <p>Browse paneer, ghee, butter, and other products in the <Link href="/products" className="underline">FreshMooz catalogue</Link>.</p>
    </StorefrontInfoPage>
  )
}
