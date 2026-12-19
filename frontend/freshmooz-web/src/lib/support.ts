import { resolveUrl } from './api'
import { getToken } from './auth'

export const categories = ['General enquiries', 'Order delayed or not received', 'Missing item', 'Incorrect item received',
  'Damaged product', 'Product freshness or quality concern', 'Payment issue', 'Refund issue', 'Cancellation enquiry', 'Account and login', 'Other', 'Incomplete delivery', 'Bulk orders & B2B']
export const statuses = ['Open', 'In Progress', 'Awaiting Your Response', 'Resolved', 'Closed']
export const reference = (id: number) => 'FM-SUP-' + String(id).padStart(6, '0')
export type Ticket = { id: number; category: number; status: number; orderId?: number; orderNumber?: string; createdUtc: string; updatedUtc: string }
export type Detail = { ticket: Ticket; version: number; conversation: { id: number; staff: boolean; toStatus: number; body?: string; createdUtc: string }[] }
export type Contact = Record<'email' | 'phone' | 'whatsApp' | 'hours' | 'grievanceName' | 'grievanceDesignation' | 'grievanceEmail' | 'grievancePhone', string | null>

export async function support<T>(path: string, body?: object, anonymous = false): Promise<T> {
  const token = anonymous ? null : getToken()
  if (!anonymous && !token) throw new Error('Sign in to view or update your support requests.')
  const response = await fetch(resolveUrl('/api/support' + path), {
    method: body ? 'POST' : 'GET', cache: 'no-store',
    headers: { ...(token ? { Authorization: 'Bearer ' + token } : {}), ...(body ? { 'Content-Type': 'application/json' } : {}) },
    body: body ? JSON.stringify(body) : undefined,
  })
  if (!response.ok) {
    if (response.status === 429) throw new Error('Too many requests. Please wait a few minutes and try again.')
    if (response.status === 404) throw new Error('Support request or order was not found.')
    if (response.status === 409) throw new Error('This request changed. Refresh it and try again.')
    if (response.status === 400) throw new Error('Check the issue category and message, then try again.')
    throw new Error('Support is temporarily unavailable. Please try again.')
  }
  if (response.status === 204 || response.status === 202) return undefined as T
  return response.json()
}
