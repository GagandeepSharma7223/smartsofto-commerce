import Link from 'next/link'
import StorefrontInfoPage from '@/components/StorefrontInfoPage'

export const metadata = {
  title: 'Contact Us',
  alternates: { canonical: '/contact' }
}

export default function Page() {
  return (
    <StorefrontInfoPage title={metadata.title}>
      <p>FreshMooz customer support contact details are awaiting confirmation.</p>
      <p>If you already placed an order, sign in to <Link href="/orders" className="underline">My Orders</Link> to find your order details and reference number.</p>
    </StorefrontInfoPage>
  )
}
