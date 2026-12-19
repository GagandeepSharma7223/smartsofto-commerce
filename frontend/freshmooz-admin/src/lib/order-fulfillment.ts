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
    case 'Pending': return { label: 'Accept Order', target: 'Preparing' }
    case 'Preparing': return { label: 'Mark Dispatched', target: 'OutForDelivery' }
    case 'OutForDelivery': return { label: 'Mark Delivered', target: 'Delivered' }
    default: return null
  }
}
