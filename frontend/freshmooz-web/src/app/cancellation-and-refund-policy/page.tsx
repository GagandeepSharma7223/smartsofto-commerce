import Link from 'next/link'
import StorefrontInfoPage from '@/components/StorefrontInfoPage'

export const metadata = {
  title: 'Cancellation and Refund Policy',
  alternates: { canonical: '/cancellation-and-refund-policy' }
}

export default function Page() {
  return (
    <StorefrontInfoPage title={metadata.title}>
      <p>Cancellation, return, and refund terms are awaiting confirmation. Eligibility, request windows, and refund processing times have not been published.</p>
      <p>If you already placed an order, sign in to <Link href="/orders" className="underline">My Orders</Link> to find your order reference.</p>
    </StorefrontInfoPage>
  )
}
