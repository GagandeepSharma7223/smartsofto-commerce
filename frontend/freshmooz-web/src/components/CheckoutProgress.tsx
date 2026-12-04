import Link from 'next/link'

export default function CheckoutProgress({ current }: { current: 'checkout' | 'confirmation' }) {
  return (
    <nav aria-label="Checkout progress">
      <ol className="flex flex-wrap items-center gap-2 text-sm text-[var(--color-text-muted)] sm:gap-3">
        <li><Link href="/cart" className="font-semibold text-[var(--color-primary)] hover:underline">Cart</Link></li>
        <li aria-current={current === 'checkout' ? 'step' : undefined} className="aria-[current=step]:font-bold aria-[current=step]:text-[var(--color-primary-strong)]">
          <span aria-hidden="true" className="mr-2">→</span>Checkout
        </li>
        <li aria-current={current === 'confirmation' ? 'step' : undefined} className="aria-[current=step]:font-bold aria-[current=step]:text-[var(--color-primary-strong)]">
          <span aria-hidden="true" className="mr-2">→</span>Confirmation
        </li>
      </ol>
    </nav>
  )
}
