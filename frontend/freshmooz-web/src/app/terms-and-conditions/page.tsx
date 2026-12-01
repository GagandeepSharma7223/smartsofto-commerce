import Link from 'next/link'
import StorefrontInfoPage from '@/components/StorefrontInfoPage'

export const metadata = {
  title: 'Terms and Conditions',
  alternates: { canonical: '/terms-and-conditions' }
}

export default function Page() {
  return (
    <StorefrontInfoPage title={metadata.title}>
      <section aria-labelledby="ordering" className="space-y-2">
        <h2 id="ordering" className="font-semibold text-slate-900">Ordering online</h2>
        <p>Sign in to check out. Review the items, quantities, total, and shipping address before paying. The storefront displays order confirmation after the order has been placed.</p>
      </section>
      <p>See <Link href="/shipping-and-delivery-policy" className="underline">Shipping and Delivery</Link> and <Link href="/cancellation-and-refund-policy" className="underline">Cancellation and Refunds</Link> for the information currently available.</p>
      <p>Additional terms of sale are awaiting confirmation.</p>
    </StorefrontInfoPage>
  )
}
