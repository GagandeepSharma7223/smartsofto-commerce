import Link from 'next/link'

const accountLinks = [
  { href: '/profile', label: 'My Profile' },
  { href: '/orders', label: 'My Orders' },
  { href: '/account-support', label: 'My Support Requests' },
] as const

export default function AccountNavigation({ current }: { current: '/profile' | '/orders' | '/account-support' }) {
  return (
    <nav aria-label="My account" className="flex flex-wrap gap-2">
      {accountLinks.map(({ href, label }) => (
        <Link key={href} href={href} aria-current={current === href ? 'page' : undefined}
          className="rounded-full border border-[var(--color-border)] bg-white px-4 py-2 text-sm font-semibold text-[var(--color-primary-strong)] hover:border-[var(--color-primary)] aria-[current=page]:border-[var(--color-primary)] aria-[current=page]:bg-[var(--color-primary)] aria-[current=page]:text-white">
          {label}
        </Link>
      ))}
    </nav>
  )
}
