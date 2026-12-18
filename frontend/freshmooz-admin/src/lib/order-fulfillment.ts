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

export function nextFulfillmentAction(status: string) {
  switch (status) {
    case 'Pending': return { label: 'Accept Order', target: 'Preparing' }
    case 'Preparing': return { label: 'Mark Dispatched', target: 'OutForDelivery' }
    case 'OutForDelivery': return { label: 'Mark Delivered', target: 'Delivered' }
    default: return null
  }
}
