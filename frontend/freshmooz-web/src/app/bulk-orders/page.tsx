import Link from 'next/link'
import StorefrontInfoPage from '@/components/StorefrontInfoPage'
import SupportEnquiry from '@/components/SupportEnquiry'

export const metadata = { title: 'Bulk orders & B2B enquiries', alternates: { canonical: '/bulk-orders' } }

export default function Page() {
  return <StorefrontInfoPage title={metadata.title}>
    <p>Planning a larger purchase for an event, shop or business? Share your requirements with our team.
      We’ll use your contact details to discuss availability and delivery separately.</p>
    <p>This enquiry does not place an order or take payment. For retail orders, <Link href="/products" className="underline">shop online</Link>.</p>
    <SupportEnquiry bulk />
  </StorefrontInfoPage>
}

