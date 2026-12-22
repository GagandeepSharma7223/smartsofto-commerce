'use client'

import { useState, type ComponentProps, type ReactNode } from 'react'
import { usePathname, useSearchParams } from 'next/navigation'
import Image from 'next/image'
import Link from 'next/link'
import { FieldError } from '@/components/FieldValidation'

const authPaths = new Set(['/login', '/register', '/forgot-password', '/reset-password', '/verify-account'])

export function StorefrontChrome({ header, footer, children }: { header: ReactNode; footer: ReactNode; children: ReactNode }) {
  const pathname = usePathname()
  if (!authPaths.has(pathname)) return <>{header}{children}{footer}</>

  return <>
    <header className="border-b border-[var(--color-border)] bg-[var(--color-surface)]">
      <div className="storefront-shell flex items-center justify-between gap-4 py-3">
        <Link href="/" aria-label="FreshMooz home">
          <Image src="/media/logo.png" alt="FreshMooz" width={136} height={48} unoptimized className="h-10 w-auto object-contain sm:h-12" />
        </Link>
        <Link href="/products" className="text-sm font-semibold text-[var(--color-primary-strong)] underline underline-offset-4">Back to Shop</Link>
      </div>
    </header>
    {children}
    <footer className="mt-auto border-t border-[var(--color-border)] text-sm text-[var(--color-text-muted)]">
      <div className="storefront-shell flex flex-col items-center justify-between gap-3 py-4 sm:flex-row">
        <p>© {new Date().getFullYear()} FreshMooz</p>
        <nav aria-label="Footer" className="flex flex-wrap justify-center gap-x-4 gap-y-2">
          <Link href="/privacy-policy" className="hover:underline">Privacy</Link>
          <Link href="/terms-and-conditions" className="hover:underline">Terms</Link>
          <Link href="/contact" className="hover:underline">Contact</Link>
        </nav>
      </div>
    </footer>
  </>
}

export const passwordRequired = (value: string) => value ? undefined : 'Enter your password.'
export const newPasswordError = (value: string) => {
  if (!value) return 'Enter a new password.'
  if (value.length < 6) return 'Use at least 6 characters.'
  if (!/[A-Z]/.test(value) || !/[a-z]/.test(value) || !/[0-9]/.test(value) || !/[^a-zA-Z0-9]/.test(value)) {
    return 'Include an uppercase letter, a lowercase letter, a number and a symbol.'
  }
}

export const passwordHelp = 'Use at least 6 characters, with uppercase and lowercase letters, a number and a symbol.'

export function useCheckoutReturn() {
  const route = useSearchParams().get('returnTo')
  return route === 'checkout' || route === 'orders'
    ? { destination: '/' + route, suffix: '?returnTo=' + route }
    : { destination: '/products', suffix: '' }
}

export default function CustomerAuthLayout({ title, description, children }: { title: string; description?: string; children: ReactNode }) {
  return (
    <main id="main-content" className="storefront-shell storefront-auth flex flex-1 items-start justify-center py-7 sm:py-12">
      <section aria-labelledby="auth-heading" className="storefront-surface w-full max-w-[29rem] space-y-5 p-5 sm:p-8">
        <div className="space-y-2">
          <h1 id="auth-heading" className="text-[1.625rem] font-bold leading-tight text-[var(--color-primary-strong)] sm:text-[1.875rem]">{title}</h1>
          {description && <p className="storefront-copy">{description}</p>}
        </div>
        {children}
      </section>
    </main>
  )
}

export function AuthError({ message }: { message: string }) {
  return <p role="alert" className="rounded-lg bg-red-50 p-3 text-sm text-red-800">{message}</p>
}

type AuthFieldProps = ComponentProps<'input'> & { label: string; id: string; error?: string }

export function AuthInput({ label, id, error, ...props }: AuthFieldProps) {
  return <div className="space-y-1">
    <label htmlFor={id} className="block text-sm font-semibold">{label}</label>
    <input {...props} id={id} className="storefront-input w-full !px-3 !py-2.5" />
    <FieldError id={id} message={error} />
  </div>
}

export function AuthPassword({ label, id, error, ...props }: AuthFieldProps) {
  const [visible, setVisible] = useState(false)
  return <div className="space-y-1">
    <div className="flex items-center justify-between gap-2">
      <label htmlFor={id} className="text-sm font-semibold">{label}</label>
      <button type="button" aria-controls={id} aria-label={`${visible ? 'Hide' : 'Show'} ${label.toLowerCase()}`}
        onClick={() => setVisible(!visible)} className="min-h-8 rounded px-2 text-sm font-semibold text-[var(--color-primary)] underline underline-offset-2">
        {visible ? 'Hide' : 'Show'}
      </button>
    </div>
    <input {...props} id={id} type={visible ? 'text' : 'password'} className="storefront-input w-full !px-3 !py-2.5" />
    <FieldError id={id} message={error} />
  </div>
}
