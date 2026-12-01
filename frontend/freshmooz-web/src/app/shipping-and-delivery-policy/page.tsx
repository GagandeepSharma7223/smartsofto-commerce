import StorefrontInfoPage from '@/components/StorefrontInfoPage'

export const metadata = {
  title: 'Shipping and Delivery Policy',
  alternates: { canonical: '/shipping-and-delivery-policy' }
}

export default function Page() {
  return (
    <StorefrontInfoPage title={metadata.title}>
      <section aria-labelledby="delivery-area" className="space-y-2">
        <h2 id="delivery-area" className="font-semibold text-slate-900">Delivery area</h2>
        <p>FreshMooz checkout currently supports delivery within Gurugram, Haryana, India. Check your shipping address and six-digit PIN code before placing an order.</p>
      </section>
      <p>Delivery timelines, charges, and delivery arrangements are awaiting confirmation.</p>
    </StorefrontInfoPage>
  )
}
