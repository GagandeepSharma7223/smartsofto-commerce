"use client"

import { useEffect } from 'react'
import { usePathname } from 'next/navigation'
import { clearAuth, getJwtExpiryMs, getToken, logout } from '@/lib/auth'

const PUBLIC_PATHS = new Set(['/login', '/register', '/reset-password', '/forgot-password'])
const PROTECTED_PREFIXES = ['/orders', '/order', '/checkout', '/profile', '/account-support']

function isProtectedPath(pathname: string) {
  return PROTECTED_PREFIXES.some((prefix) => pathname === prefix || pathname.startsWith(prefix + '/'))
}

export default function AuthGate() {
  const pathname = usePathname()

  useEffect(() => {
    const token = getToken()
    const protectedPath = isProtectedPath(pathname)
    const publicPath = PUBLIC_PATHS.has(pathname)
    let signIn = pathname === '/checkout' ? '/login?returnTo=checkout' : pathname === '/orders' ? '/login?returnTo=orders' : '/login'
    if (pathname === '/account-support') {
      const search = new URLSearchParams(window.location.search)
      const target = new URLSearchParams({ returnTo: 'support' })
      for (const key of ['id', 'orderId', 'new', 'category']) {
        const value = search.get(key)
        if (value && /^\d{1,16}$/.test(value)) target.set(key, value)
      }
      signIn = '/login?' + target
    }

    if (!token) {
      if (protectedPath) logout(signIn)
      return
    }

    const expiryMs = getJwtExpiryMs(token)
    if (!expiryMs) {
      if (protectedPath) {
        logout(signIn)
        return
      }
      clearAuth()
      return
    }

    const delay = Math.max(expiryMs - Date.now(), 0)
    const timeoutId = window.setTimeout(() => {
      if (PUBLIC_PATHS.has(window.location.pathname) || !isProtectedPath(window.location.pathname)) {
        clearAuth()
        return
      }
      logout(signIn)
    }, delay)

    if (publicPath || !protectedPath) {
      return () => window.clearTimeout(timeoutId)
    }

    return () => window.clearTimeout(timeoutId)
  }, [pathname])

  return null
}
