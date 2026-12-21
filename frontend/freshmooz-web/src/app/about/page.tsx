import Link from 'next/link'
import StorefrontInfoPage from '@/components/StorefrontInfoPage'

export const metadata = {
  title: 'About Us',
  description: 'Learn how Standard Paneer Gurugram operates FreshMooz in India.',
  alternates: { canonical: '/about' }
}

export default function Page() {
  return (
    <StorefrontInfoPage title={metadata.title} showOperator={false}>
      <p>FreshMooz is an online shopping platform operated in India by Standard Paneer Gurugram, a proprietorship of Bhupinder Singh Bali. It offers dairy products, traditional foods and everyday essentials.</p>
      <p>Customers can browse available products, place orders and get delivery and customer support through FreshMooz.</p>
      <p>Standard Paneer Gurugram manages Indian retail operations, including order fulfilment, delivery and customer support.</p>
      <p><Link href="/contact" className="underline">Contact us</Link> for business information or customer support.</p>
    </StorefrontInfoPage>
  )
}
