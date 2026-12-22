import { BadgeCheck, Headphones, Info, PackageCheck, Search, ShoppingBag } from 'lucide-react'

const principles = [
  { title: 'Thoughtful selection', text: 'Find familiar ingredients for everyday meals and the recipes you save for special occasions.', icon: BadgeCheck },
  { title: 'Clear information', text: 'See the pack size, price, and availability before deciding what suits your kitchen.', icon: Info },
  { title: 'Careful packaging', text: 'We take care when packing your favourites for delivery.', icon: PackageCheck },
  { title: 'Customer-first support', text: 'Have a question about a product or your order? You can reach out to us for help.', icon: Headphones },
]

const steps = [
  { title: 'Check your PIN code', text: 'Confirm delivery availability in your area.', icon: Search },
  { title: 'Place your order', text: 'Choose your favourites and review your delivery charges.', icon: ShoppingBag },
  { title: 'Receive your delivery', text: 'Follow your order from confirmation to delivery.', icon: PackageCheck },
]

export function WhyFreshMooz() {
  return (
    <section id="quality" className="quality-editorial-section storefront-section bg-[var(--color-primary-strong)] text-white">
      <div className="quality-editorial-shell storefront-shell">
        <div className="quality-editorial-intro">
          <div className="text-xs font-bold uppercase tracking-[0.12em] text-[#e8c786]">Why FreshMooz</div>
          <h2 className="mt-4 storefront-heading text-white">The people behind FreshMooz</h2>
          <p className="mt-4 text-base leading-7 text-white/70">FreshMooz is operated by Standard Paneer Gurugram, bringing dairy products, traditional foods and everyday essentials together in one convenient shopping experience.</p>
          <p className="mt-3 leading-7 text-white/80">From browsing your favourite products to receiving your order, we aim to make everyday shopping simple and dependable.</p>
          <a href="/about" className="mt-4 inline-block font-semibold text-white underline underline-offset-4">Learn more about us</a>
        </div>

        <div className="quality-editorial-list" aria-label="FreshMooz quality principles">
          {principles.map(({ title, text, icon: Icon }) => (
            <article key={title} className="quality-editorial-item">
              <span className="quality-editorial-icon" aria-hidden="true">
                <Icon className="h-4 w-4" strokeWidth={1.9} />
              </span>
              <div>
                <h3>{title}</h3>
                <p>{text}</p>
              </div>
            </article>
          ))}
        </div>
      </div>
    </section>
  )
}

export function ShoppingSteps() {
  return (
    <section id="shopping-steps" className="shopping-steps-section storefront-section bg-white">
      <div className="storefront-shell">
        <div className="shopping-steps-intro max-w-2xl">
          <h2 className="storefront-heading">How delivery works</h2>
        </div>
        <ol className="shopping-steps-list">
          {steps.map(({ title, text, icon: Icon }, index) => (
            <li key={title} className="shopping-step-card">
              <span className="shopping-step-marker">
                <span className="shopping-step-number">{String(index + 1).padStart(2, '0')}</span>
                <Icon className="h-4 w-4" aria-hidden="true" />
              </span>
              <span className="shopping-step-copy">
                <span className="shopping-step-label">Step {index + 1}</span>
                <span className="shopping-step-title">{title}</span>
                <span className="shopping-step-text">{text}</span>
              </span>
            </li>
          ))}
        </ol>
      </div>
    </section>
  )
}
