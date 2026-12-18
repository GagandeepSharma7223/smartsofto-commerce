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
        <p>Delivery is available for serviceable PIN codes. Enter or select your delivery address at checkout to check whether its six-digit PIN code is supported.</p>
      </section>
      <p>Checkout shows the delivery charge or free delivery for your order before you pay. Delivery timelines and arrangements are awaiting confirmation.</p>
    </StorefrontInfoPage>
  )
}
