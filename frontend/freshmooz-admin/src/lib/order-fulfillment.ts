export const fulfillmentStatusLabels: Record<number, string> = {
  1: 'Pending', 2: 'Delivered', 3: 'Cancelled', 4: 'Preparing', 5: 'OutForDelivery',
}

export const fulfillmentFilters = [
  ['All', 'All orders'], ['Pending', 'New orders'], ['Preparing', 'Preparing'],
  ['OutForDelivery', 'Out for Delivery'], ['Delivered', 'Delivered'], ['Cancelled', 'Cancelled'],
] as const

export function fulfillmentLabel(status: string, invoiceStatus?: string) {
  if (status === 'Pending' && invoiceStatus === 'Paid') return 'Confirmed'
  return status === 'OutForDelivery' ? 'Out for Delivery' : status
}

export function orderPresentation(status: string, payment?: string, cancellation?: number | null, intent?: number | null, provider?: number | null) {
  const refund = intent == null
    ? provider === 0 ? 'Refund Processing' : provider === 1 ? 'Refund Failed' : provider === 2 ? 'Refund Completed' : null
    : ['Refund Queued', 'Refund Submitting', 'Refund Processing', 'Refund Needs Review', 'Refund Needs Review',
      'Refund Completed', 'Refund Failed', 'Refund Reconciled'][intent] ?? null
  return {
    status: cancellation === 0 ? 'Cancellation Requested' : cancellation === 1 ? 'Cancellation Approved' : fulfillmentLabel(status, payment),
    refund,
    action: cancellation === 0 ? 'Review Request' : cancellation === 1 || refund ? 'View Refund' : null
  }
}

export const cancellationReasons = ['', 'Ordered by mistake', 'Changed mind', 'Incorrect delivery address',
  'Duplicate order', 'Delivery delay', 'Other']

const wholeRupees = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR', minimumFractionDigits: 0 })
const rupeesAndPaise = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR' })
export const orderMoney = { format: (amount: number) => (Number.isInteger(amount) ? wholeRupees : rupeesAndPaise).format(amount) }

export function orderItemCount(quantity: number) {
  return quantity.toLocaleString('en-IN') + (quantity === 1 ? ' item' : ' items')
}
const istDate = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'Asia/Kolkata' })
const istTime = new Intl.DateTimeFormat('en-US', { hour: 'numeric', minute: '2-digit', hour12: true, timeZone: 'Asia/Kolkata' })

export function orderDateTime(value?: string | null) {
  if (!value) return 'Not recorded'
  const time = Date.parse(value)
  return Number.isFinite(time) ? `${istDate.format(time)}, ${istTime.format(time)} IST` : 'Not recorded'
}

export function packingTotals<T extends { productId: number; quantity: number; unit?: string; pack?: string }>(lines: T[]) {
  const totals = new Map<string, T>()
  for (const line of lines) {
    const key = JSON.stringify([line.productId, line.unit, line.pack])
    const qty = (totals.get(key)?.quantity ?? 0) + line.quantity
    totals.set(key, { ...line, quantity: Math.round(qty * 1000) / 1000 })
  }
  return [...totals.values()]
}

export function nextFulfillmentAction(status: string) {
  switch (status) {
    case 'Pending': return { label: 'Accept', target: 'Preparing' }
    case 'Preparing': return { label: 'Mark Dispatched', target: 'OutForDelivery' }
    case 'OutForDelivery': return { label: 'Mark Delivered', target: 'Delivered' }
    default: return null
  }
}
