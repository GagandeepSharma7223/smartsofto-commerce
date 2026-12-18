import Link from 'next/link'
import StorefrontInfoPage from '@/components/StorefrontInfoPage'

export const metadata = {
  title: 'Cancellation and Refund Policy',
  alternates: { canonical: '/cancellation-and-refund-policy' }
}

export default function Page() {
  return (
    <StorefrontInfoPage title={metadata.title}>
      <p>Sign in and open the order to see the available cancellation or support options. A delivery booking or fulfillment progress may require staff review. Check your order for the cancellation and refund status.</p>
      <p>Cancellation, return, and refund terms, including request windows and processing times, are awaiting confirmation.</p>
      <p>If you already placed an order, sign in to <Link href="/orders" className="underline">My Orders</Link> to find your order reference.</p>
    </StorefrontInfoPage>
  )
}
