"use client"
import LoadingState from '@/components/LoadingState'
import OrderFulfillmentAction, { OrderActionDialog, operationalOrderAction, orderActionButton } from '@/components/OrderFulfillmentAction'
import OrderCancellationPanel from '@/components/OrderCancellationPanel'
import { packingTotals, fulfillmentFilters, orderPresentation } from '@/lib/order-fulfillment'
import OrderRefundPanel from '@/components/OrderRefundPanel'

import { Suspense, useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import Link from 'next/link'
import { useSearchParams } from 'next/navigation'
import {
  packingSheet, type PackingLine,
  apiAdminCreateOrderAdjustment,
  apiAdminOrderAdjustments,
  apiAdminInvoices,
  apiAdminOrders,
  type AdminOrder,
  type OrderAdjustment,
} from '@/lib/api'
import { useClientUser, getToken } from '@/lib/auth'
import { showError, showSuccess } from '@/lib/alert'
import { FieldError, fieldClass } from '@/lib/form-ui'

const informationalOrderAction = orderActionButton + ' border border-slate-300 bg-white text-slate-700 hover:bg-slate-50'
const orderDate = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' })
const orderMoney = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR', minimumFractionDigits: 0 })

function PackingSheet() {
  const [sheet, setSheet] = useState<{ day: string; lines: PackingLine[] }>()
  const [day, setDay] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  async function load() {
    setBusy(true); setSheet(undefined); setError('')
    try {
      const result = await packingSheet(day)
      setSheet(result); setDay(result.day)
    } catch (e) { setError(e instanceof Error ? e.message : 'Check the selected day.') }
    finally { setBusy(false) }
  }
  const product = (line: PackingLine) => [line.name || '#' + line.productId, line.pack || line.unit, '× ' + line.quantity].filter(Boolean).join(' ')
  const content = sheet && <div className="space-y-2 break-words text-sm">
    <h2 className="font-bold">Preparation · {formatOrderDate(sheet.day)}</h2>
    {!sheet.lines.length ? <p>No eligible orders.</p> : <>
      <p>Current pack labels · Check for changes before packing.</p>
      <ul>{packingTotals(sheet.lines).map((line, i) => <li key={i} className="font-semibold">{product(line)}</li>)}</ul>
      <ul>{sheet.lines.map((line, i) => <li key={i} className="border-t py-2">{line.orderNumber} · {line.status === 4 ? 'Preparing' : 'New'} · {product(line)}</li>)}</ul>
    </>}
  </div>
  return <details className="mb-2 space-y-2 rounded-md border bg-white px-3 py-2 text-sm" onToggle={e => { if (!e.currentTarget.open) setSheet(undefined) }}>
    <summary className="cursor-pointer font-semibold">Daily preparation &amp; packing</summary>
    <div className="flex flex-wrap items-center gap-2 text-sm">
      <label>Order day <input disabled={busy} type="date" className="h-9 max-w-full rounded border px-2" value={day} onChange={e => { setDay(e.target.value); setSheet(undefined) }} /></label>
      <button type="button" disabled={busy} className={informationalOrderAction} onClick={load}>{busy ? 'Loading…' : day ? 'Refresh sheet' : 'Show today'}</button>
      {!!sheet?.lines.length && <button type="button" className={informationalOrderAction} onClick={() => window.print()}>Print sheet</button>}
    </div>
    {error && <p role="alert">{error}</p>}
    {content}
    {sheet && createPortal(<div id="packing-print" className="hidden print:block">
      <style>{'@media print { body > :not(#packing-print) { display:none !important } }'}</style>{content}
    </div>, document.body)}
  </details>
}

const adjustmentTypes = [
  { value: '1', label: 'Discount' },
  { value: '2', label: 'Commercial credit (non-statutory)' },
  { value: '3', label: 'Adjustment' },
] as const

type AdjustmentForm = {
  amount: string
  type: string
  reason: string
  note: string
}
type AdjustmentErrors = {
  amount?: string
  reason?: string
}

const emptyAdjustmentForm: AdjustmentForm = {
  amount: '',
  type: '1',
  reason: '',
  note: '',
}

export default function AdminOrdersPage() {
  return (
    <Suspense fallback={<Shell title="Orders"><LoadingState /></Shell>}>
      <AdminOrdersPageContent />
    </Suspense>
  )
}

function AdminOrdersPageContent() {
  const user = useClientUser()
  const [rows, setRows] = useState<AdminOrder[] | null>(null)
  const [err, setErr] = useState<string | null>(null)
  const sp = useSearchParams()
  const filter = sp.get('filter')
  const status = filter === 'Cancellations' || filter === 'Refunds' ? filter
    : fulfillmentFilters.find(([value]) => value === filter)?.[0] ?? 'All'
  const [toast, setToast] = useState<string | null>(null)
  const [toastLink, setToastLink] = useState<string | null>(null)
  const [invoiceLookup, setInvoiceLookup] = useState<{ orders: AdminOrder[]; ids: Set<number> }>()
  const [orderPanel, setOrderPanel] = useState<{ id: number; kind: 'delivery' | 'cancellation' | 'refund' } | null>(null)
  const [adjustmentModalOrderId, setAdjustmentModalOrderId] = useState<number | null>(null)
  const [adjustments, setAdjustments] = useState<OrderAdjustment[]>([])
  const [adjustmentLoading, setAdjustmentLoading] = useState(false)
  const [adjustmentSaving, setAdjustmentSaving] = useState(false)
  const [adjustmentForm, setAdjustmentForm] = useState<AdjustmentForm>(emptyAdjustmentForm)
  const [adjustmentErrors, setAdjustmentErrors] = useState<AdjustmentErrors>({})
  const [openMenuId, setOpenMenuId] = useState<number | null>(null)
  const [menuAnchor, setMenuAnchor] = useState<HTMLButtonElement | null>(null)
  const [menuPosition, setMenuPosition] = useState({ top: 0, left: 0 })
  const menuRef = useRef<HTMLDivElement | null>(null)
  const token = getToken()

  const positionMenu = useCallback(() => {
    if (!menuAnchor) return

    const anchorRect = menuAnchor.getBoundingClientRect()
    const menuWidth = menuRef.current?.offsetWidth || 144
    const menuHeight = menuRef.current?.offsetHeight || 80
    const gap = 6
    const viewportPadding = 8
    const roomBelow = window.innerHeight - anchorRect.bottom
    const openUpward = roomBelow < menuHeight + gap && anchorRect.top >= menuHeight + gap

    setMenuPosition({
      top: openUpward ? anchorRect.top - menuHeight - gap : anchorRect.bottom + gap,
      left: Math.max(viewportPadding, Math.min(anchorRect.right - menuWidth, window.innerWidth - menuWidth - viewportPadding))
    })
  }, [menuAnchor])

  useLayoutEffect(() => {
    if (openMenuId !== null) positionMenu()
  }, [openMenuId, positionMenu])

  useEffect(() => {
    if (openMenuId === null) return

    const closeOnOutsideClick = (event: MouseEvent) => {
      const target = event.target as Element | null
      if (!target?.closest(`[data-order-menu="${openMenuId}"]`)) {
        setOpenMenuId(null)
        setMenuAnchor(null)
      }
    }
    const closeOnEscape = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        setOpenMenuId(null)
        setMenuAnchor(null)
      }
    }

    document.addEventListener('mousedown', closeOnOutsideClick)
    document.addEventListener('keydown', closeOnEscape)
    window.addEventListener('resize', positionMenu)
    window.addEventListener('scroll', positionMenu, true)
    return () => {
      document.removeEventListener('mousedown', closeOnOutsideClick)
      document.removeEventListener('keydown', closeOnEscape)
      window.removeEventListener('resize', positionMenu)
      window.removeEventListener('scroll', positionMenu, true)
    }
  }, [openMenuId, positionMenu])

  const loadOrders = useCallback(async () => {
    setErr(null)
    try {
      const data = await apiAdminOrders(status === 'All' || status === 'Cancellations' || status === 'Refunds' ? undefined : status, status === 'Cancellations')
      setRows(status === 'Refunds' ? data.filter(order => presentation(order).refund != null) : data)
    } catch (e: any) {
      setErr(e?.message || 'Failed to load orders')
      setRows([])
    }
  }, [status])

  useEffect(() => {
    const created = sp.get('created')
    if (created) {
      try {
        const raw = sessionStorage.getItem('admin_order_created')
        if (raw) {
          const data = JSON.parse(raw)
          const orderId = data.orderId || data.id
          const invoiceId = data.invoiceId || data.InvoiceId
          setToast(`Order #${orderId} created`)
          setToastLink(invoiceId ? `/invoices?orderId=${orderId}` : '/invoices')
          sessionStorage.removeItem('admin_order_created')
        }
      } catch {}
    }

    loadOrders()
  }, [loadOrders, sp])

  useEffect(() => {
    if (!toast) return
    const timer = setTimeout(() => {
      setToast(null)
      setToastLink(null)
    }, 5000)
    return () => clearTimeout(timer)
  }, [toast])

  const filtered = useMemo(() => rows || [], [rows])
  useEffect(() => {
    if (!rows) return
    const bookmark = sessionStorage.getItem('admin-orders-scroll')
    if (!bookmark?.startsWith(status + ':')) return
    sessionStorage.removeItem('admin-orders-scroll')
    const y = Number(bookmark.split(':')[1])
    if (Number.isFinite(y)) requestAnimationFrame(() => window.scrollTo(0, y))
  }, [rows, status])
  useEffect(() => {
    const eligible = new Set(filtered.filter(order => order.status === 'Delivered' && getInvoiceUi(order).label === 'Paid').map(order => order.id))
    if (user?.role?.toLowerCase() !== 'admin' || !eligible.size) return
    const controller = new AbortController()
    apiAdminInvoices(undefined, controller.signal).then(invoices => {
      if (controller.signal.aborted) return
      const ids = new Set(invoices.flatMap(invoice =>
        invoice.orderId != null && eligible.has(invoice.orderId) ? [invoice.orderId] : []))
      setInvoiceLookup({ orders: filtered, ids })
    }).catch(() => { /* View Order remains available when invoices cannot be loaded. */ })
    return () => controller.abort()
  }, [filtered, user?.id, user?.role])
  const adjustmentModalOrder = useMemo(
    () => (rows || []).find((o) => o.id === adjustmentModalOrderId) || null,
    [rows, adjustmentModalOrderId]
  )

  const openAdjustmentModal = async (order: AdminOrder) => {
    setAdjustmentModalOrderId(order.id)
    setAdjustmentForm(emptyAdjustmentForm)
    setAdjustmentErrors({})
    setAdjustments([])
    setAdjustmentLoading(true)
    try {
      const data = await apiAdminOrderAdjustments(order.id, token || undefined)
      setAdjustments(data)
    } catch (e: any) {
      setErr(e?.message || 'Failed to load adjustment history')
    } finally {
      setAdjustmentLoading(false)
    }
  }

  const closeAdjustmentModal = () => {
    if (adjustmentSaving) return
    setAdjustmentModalOrderId(null)
    setAdjustmentErrors({})
  }

  const saveAdjustment = async () => {
    if (!adjustmentModalOrder) return
    const amount = Number(adjustmentForm.amount)
    const nextErrors: AdjustmentErrors = {}
    if (!Number.isFinite(amount) || amount <= 0) {
      nextErrors.amount = 'Amount must be greater than 0.'
    }
    if (!adjustmentForm.reason.trim()) {
      nextErrors.reason = 'Reason is required.'
    }
    setAdjustmentErrors(nextErrors)
    if (Object.keys(nextErrors).length > 0) return

    try {
      setAdjustmentSaving(true)
      const created = await apiAdminCreateOrderAdjustment(
        adjustmentModalOrder.id,
        {
          amount,
          type: Number(adjustmentForm.type),
          reason: adjustmentForm.reason.trim(),
          note: adjustmentForm.note.trim() || undefined,
        },
        token || undefined
      )
      setAdjustments((prev) => [created, ...prev])
      await loadOrders()
      setAdjustmentForm(emptyAdjustmentForm)
      setAdjustmentErrors({})
      await showSuccess('Discount adjustment recorded successfully')
    } catch (e: any) {
      const message = e?.message || 'Something went wrong'
      setErr(message)
      await showError(message, 'Adjustment failed')
    } finally {
      setAdjustmentSaving(false)
    }
  }

  const detail = filtered.find(order => order.id === orderPanel?.id)
  const detailPath = (id: number) => '/orders/' + id + (status === 'All' ? '' : '?filter=' + status)
  const saveScroll = () => sessionStorage.setItem('admin-orders-scroll', status + ':' + window.scrollY)
  const renderOrderLink = (order: AdminOrder) => (
    <Link href={detailPath(order.id)} onClick={saveScroll} className="font-semibold text-[#2B7CBF] hover:underline">
      {order.orderNumber || '#' + order.id}
    </Link>
  )
  const renderStatus = (order: AdminOrder) => {
    const view = presentation(order)
    return <div className="flex flex-wrap gap-1"><Badge tone={order.hasActiveCancellation ? 'amber' : getOrderStatusTone(order.status)}>{view.status}</Badge>
      {view.refund && <Badge tone={view.refund === 'Refund Completed' ? 'green' : 'amber'}>{view.refund}</Badge>}
    </div>
  }
  const renderPayment = (order: AdminOrder) => {
    const payment = getInvoiceUi(order)
    return <div className="min-w-0 space-y-0.5 break-words"><Badge tone={payment.tone}>{payment.label}</Badge>
      {payment.due > 0 && <div className={getDueAmountClass(payment.due)}>Due {formatInr(payment.due)}</div>}
    </div>
  }
  const renderActions = (order: AdminOrder, layout: 'desktop' | 'mobile') => {
    const menuId = 'order-actions-' + layout + '-' + order.id
    const isOpen = openMenuId === order.id && menuAnchor?.getAttribute('aria-controls') === menuId
    const eligible = !order.hasActiveCancellation && !order.hasDeliveryIssue
    const secondary = 'block w-full rounded px-2 py-2 text-left hover:bg-slate-100'
    const invoice = invoiceLookup?.orders === filtered && invoiceLookup.ids.has(order.id)
    const view = presentation(order)
    return <div className="flex w-fit flex-nowrap items-start gap-1.5">
      {view.action ? <button type="button" className={operationalOrderAction} onClick={() => setOrderPanel({
        id: order.id, kind: view.action === 'Review Request' || order.paymentMethod?.toLowerCase() !== 'razorpay' ? 'cancellation' : 'refund'
      })}>{view.action}</button>
        : order.hasDeliveryIssue ? <Link href={detailPath(order.id)} onClick={saveScroll} className={informationalOrderAction}>Review Delivery</Link>
        : eligible && order.status === 'Pending' && (order.paymentMethod !== 'Razorpay' || getInvoiceUi(order).label === 'Paid')
          ? <OrderFulfillmentAction id={order.id} status={order.status} onUpdated={loadOrders} />
        : eligible && (order.status === 'Preparing' || order.status === 'OutForDelivery')
          ? <button type="button" className={operationalOrderAction}
              onClick={() => setOrderPanel({ id: order.id, kind: 'delivery' })}>
              {order.status === 'Preparing' ? 'Dispatch' : 'Mark Delivered'}
            </button> : <Link href={invoice ? '/invoices?orderId=' + order.id : detailPath(order.id)} onClick={saveScroll} className={informationalOrderAction}>
              {invoice ? 'View Invoice' : 'View Order'}
            </Link>}
      <div className="shrink-0" data-order-menu={order.id}>
        <button type="button" aria-label={'More actions for ' + (order.orderNumber || '#' + order.id)}
          aria-haspopup="menu" aria-expanded={isOpen} aria-controls={menuId}
          className={informationalOrderAction + " min-w-9 text-base"}
          onClick={event => {
            setMenuAnchor(isOpen ? null : event.currentTarget)
            setOpenMenuId(isOpen ? null : order.id)
          }}>⋯</button>
        {isOpen && createPortal(
          <div ref={menuRef} id={menuId} role="menu" data-order-menu={order.id}
            className="fixed z-50 w-44 rounded-md border border-slate-200 bg-white p-1 text-xs shadow-lg"
            style={{ top: menuPosition.top, left: menuPosition.left }}>
            {view.action && <Link role="menuitem" className={secondary} href={detailPath(order.id)} onClick={saveScroll}>View Order</Link>}
            {!invoice && hasInvoice(order) && <Link role="menuitem" className={secondary} href={'/invoices?orderId=' + order.id}>View invoice</Link>}
            {(order.status === 'Delivered' || eligible && order.status === 'OutForDelivery') &&
              <button role="menuitem" type="button" className={secondary} onClick={() => {
                setOpenMenuId(null)
                setOrderPanel({ id: order.id, kind: 'delivery' })
              }}>{order.status === 'Delivered' ? 'Delivery history' : 'Reassign / history'}</button>}
            <button role="menuitem" type="button" className={secondary} onClick={() => {
              setOpenMenuId(null)
              setOrderPanel({ id: order.id, kind: 'cancellation' })
            }}>{order.hasActiveCancellation ? 'Review cancellation' : order.status === 'Cancelled' || order.status === 'Delivered' ? 'Cancellation history' : 'Cancel order'}</button>
            <button role="menuitem" type="button" className={secondary} onClick={() => { setOpenMenuId(null); openAdjustmentModal(order) }}>Adjustments</button>
          </div>, document.body)}
      </div>
    </div>
  }

  if (user === undefined) {
    return <Shell title="Admin - Orders"><LoadingState /></Shell>
  }
  if (!user || user.role?.toLowerCase() !== 'admin') {
    return <Shell title="Admin - Orders"><div className="text-red-600">Not authorized.</div></Shell>
  }

  return (
    <Shell title="Orders">
      <PackingSheet />
      {toast && (
        <div className="fixed top-4 right-4 z-50 max-w-sm rounded-xl bg-[#6FAF3D] text-white px-4 py-2 shadow-lg">
          <div className="font-medium">{toast}</div>
          {toastLink && <Link href={toastLink} className="text-white underline text-sm">View invoice</Link>}
        </div>
      )}

      <div className="mb-2 flex flex-wrap items-center justify-between gap-2">
        <div className="text-sm text-slate-600">{filtered.length} orders</div>
        <div className="flex flex-wrap items-center gap-2">
          <Link href="/payment-exceptions" className={informationalOrderAction}>Payment exceptions</Link>
          <Link href="/orders/new" className={operationalOrderAction}>New Order</Link>
          <select
            aria-label="Filter orders by status"
            className="h-9 max-w-full rounded-md border px-2 text-sm"
            value={status}
            onChange={(e) => {
              const url = new URL(window.location.href)
              if (e.target.value === 'All') url.searchParams.delete('filter')
              else url.searchParams.set('filter', e.target.value)
              window.history.replaceState(null, '', url)
            }}
          >
            {fulfillmentFilters.map(([value, label]) => <option key={value} value={value}>{label}</option>)}
            <option value="Cancellations">Cancellation requests</option>
            <option value="Refunds">Refunds</option>
          </select>
        </div>
      </div>

      {err && <div className="text-red-600 mb-3">{err}</div>}

      {rows === null ? (
        <LoadingState />
      ) : filtered.length === 0 ? (
        <div className="text-slate-600">No orders found.</div>
      ) : (
        <>
          <div className="hidden rounded-lg border border-slate-200 bg-white lg:block">
            <table className="w-full table-fixed text-left text-sm">
              <thead className="bg-slate-50 text-slate-700">
                <tr>
                  <th scope="col" className="w-[13%] px-3 py-2">Order</th>
                  <th scope="col" className="px-3 py-2">Customer</th>
                  <th scope="col" className="w-[13%] px-3 py-2 text-right">Amount</th>
                  <th scope="col" className="w-[11%] px-3 py-2">Delivery</th>
                  <th scope="col" className="w-[14%] px-3 py-2">Status</th>
                  <th scope="col" className="w-[15%] px-3 py-2">Payment</th>
                  <th scope="col" className="w-44 px-3 py-2">Actions</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map(order => <tr key={order.id} className="h-16 border-t border-slate-200 align-middle">
                  <td className="break-words px-3 py-2">{renderOrderLink(order)}
                    {order.orderDate && <div className="text-xs text-slate-500">{formatOrderDate(order.orderDate)}</div>}
                  </td>
                  <td className="break-words px-3 py-2">{order.clientName || '—'}</td>
                  <td className="break-all px-3 py-2 text-right font-medium tabular-nums">{formatInr(order.adjustedTotalAmount ?? order.totalAmount)}</td>
                  <td className="break-words px-3 py-2">{order.deliveryMethod || 'Not recorded'}</td>
                  <td className="px-3 py-2">{renderStatus(order)}</td>
                  <td className="px-3 py-2">{renderPayment(order)}</td>
                  <td className="px-2 py-2">{renderActions(order, 'desktop')}</td>
                </tr>)}
              </tbody>
            </table>
          </div>
          <ul className="space-y-2 lg:hidden" aria-label="Orders">
            {filtered.map(order => <li key={order.id} className="min-w-0 space-y-3 rounded-lg border bg-white p-3 text-sm">
              <div className="flex flex-wrap items-center justify-between gap-2">{renderOrderLink(order)}{renderStatus(order)}</div>
              {order.orderDate && <p className="text-xs text-slate-500">{formatOrderDate(order.orderDate)}</p>}
              <dl className="grid grid-cols-2 gap-x-2 gap-y-2 break-words">
                <div><dt className="text-xs text-slate-500">Customer</dt><dd>{order.clientName || '—'}</dd></div>
                <div><dt className="text-xs text-slate-500">Amount</dt><dd className="font-semibold">{formatInr(order.adjustedTotalAmount ?? order.totalAmount)}</dd></div>
                <div><dt className="text-xs text-slate-500">Delivery</dt><dd>{order.deliveryMethod || 'Not recorded'}</dd></div>
                <div><dt className="text-xs text-slate-500">Payment</dt><dd>{renderPayment(order)}</dd></div>
              </dl>
              {renderActions(order, 'mobile')}
            </li>)}
          </ul>
        </>
      )}

      {orderPanel && detail && <OrderActionDialog orderNumber={detail.orderNumber || '#' + detail.id} onClose={() => setOrderPanel(null)}
        title={orderPanel.kind === 'refund' ? 'Refund details' : orderPanel.kind === 'cancellation' ? 'Cancellation' : detail.status === 'Preparing' ? 'Dispatch order' :
          detail.status === 'OutForDelivery' ? 'Confirm delivery' : 'Delivery history'}>
        {orderPanel.kind === 'refund' ? <><OrderRefundPanel orderId={detail.id} orderNumber={detail.orderNumber} onChanged={loadOrders} refreshVersion={0} />
          {detail.hasActiveCancellation && <details><summary className="cursor-pointer text-sm font-semibold">Cancellation details</summary>
            <OrderCancellationPanel orderId={detail.id} onChanged={loadOrders} />
          </details>}</> : orderPanel.kind === 'cancellation' ? <OrderCancellationPanel orderId={detail.id} onChanged={loadOrders} />
          : <OrderFulfillmentAction id={detail.id} status={detail.status} onUpdated={loadOrders} onClose={() => setOrderPanel(null)} />}
      </OrderActionDialog>}

      {adjustmentModalOrder && (
        <div className="fixed inset-0 z-50 overflow-y-auto bg-black/40 px-4 py-6" onClick={closeAdjustmentModal}>
          <div className="mx-auto mt-10 w-full max-w-2xl rounded-xl border bg-white p-5 shadow-xl" onClick={(e) => e.stopPropagation()}>
            <div className="flex items-start justify-between gap-4">
              <div>
                <h3 className="text-lg font-semibold">Order Adjustments</h3>
                <p className="mt-1 text-sm text-slate-600">{adjustmentModalOrder.orderNumber || `Order #${adjustmentModalOrder.id}`}</p>
              </div>
              <button type="button" aria-label="Close" onClick={closeAdjustmentModal} className="text-slate-500 hover:text-slate-700 text-2xl leading-none">&times;</button>
            </div>

            <div className="mt-4 grid gap-3 rounded-lg bg-slate-50 p-3 text-sm sm:grid-cols-2">
              <div className="flex items-center justify-between gap-4 sm:block">
                <span className="text-slate-500">Original total</span>
                <div className="font-medium">{formatInr(adjustmentModalOrder.totalAmount || 0)}</div>
              </div>
              <div className="flex items-center justify-between gap-4 sm:block">
                <span className="text-slate-500">Adjustments</span>
                <div className="font-medium">{formatInr(adjustmentModalOrder.adjustmentTotal || 0)}</div>
              </div>
              <div className="flex items-center justify-between gap-4 sm:block">
                <span className="text-slate-500">Adjusted total</span>
                <div className="font-medium">{formatInr(adjustmentModalOrder.adjustedTotalAmount ?? adjustmentModalOrder.totalAmount ?? 0)}</div>
              </div>
              <div className="flex items-center justify-between gap-4 sm:block">
                <span className="text-slate-500">Settled</span>
                <div className="font-medium">{formatInr(adjustmentModalOrder.settledAmount ?? ((adjustmentModalOrder.amountPaid || 0) + (adjustmentModalOrder.appliedCreditAmount || 0)))}</div>
              </div>
            </div>

            {adjustmentModalOrder.status !== 'Delivered' && (
              <div className="mt-4 rounded-md border border-amber-200 bg-amber-50 px-3 py-2 text-sm text-amber-800">
                Discount adjustments can only be added to delivered orders. History remains visible below.
              </div>
            )}

            {adjustmentModalOrder.status === 'Delivered' && (
              <div className="mt-5 rounded-xl border p-4">
                <h4 className="font-medium">Add discount adjustment</h4>
                <div className="mt-3 grid gap-3 sm:grid-cols-2">
                  <div>
                    <label className="mb-1 block text-sm">Type</label>
                    <select
                      className="w-full rounded-md border px-3 py-2"
                      value={adjustmentForm.type}
                      onChange={(e) => setAdjustmentForm((prev) => ({ ...prev, type: e.target.value }))}
                      disabled={adjustmentSaving}
                    >
                      {adjustmentTypes.map((option) => (
                        <option key={option.value} value={option.value}>{option.label}</option>
                      ))}
                    </select>
                  </div>
                  <div>
                    <label className="mb-1 block text-sm">Amount</label>
                    <input
                      type="number"
                      step="0.01"
                      className={fieldClass(!!adjustmentErrors.amount)}
                      value={adjustmentForm.amount}
                      onChange={(e) => setAdjustmentForm((prev) => ({ ...prev, amount: e.target.value }))}
                      disabled={adjustmentSaving}
                    />
                    <FieldError error={adjustmentErrors.amount} />
                  </div>
                  <div className="sm:col-span-2">
                    <label className="mb-1 block text-sm">Reason</label>
                    <input
                      className={fieldClass(!!adjustmentErrors.reason)}
                      value={adjustmentForm.reason}
                      onChange={(e) => setAdjustmentForm((prev) => ({ ...prev, reason: e.target.value }))}
                      disabled={adjustmentSaving}
                    />
                    <FieldError error={adjustmentErrors.reason} />
                  </div>
                  <div className="sm:col-span-2">
                    <label className="mb-1 block text-sm">Note</label>
                    <textarea
                      rows={3}
                      className="w-full rounded-md border px-3 py-2"
                      value={adjustmentForm.note}
                      onChange={(e) => setAdjustmentForm((prev) => ({ ...prev, note: e.target.value }))}
                      disabled={adjustmentSaving}
                    />
                  </div>
                </div>
                <div className="mt-4 flex justify-end">
                  <button
                    type="button"
                    onClick={saveAdjustment}
                    disabled={adjustmentSaving}
                    className="rounded-md bg-[#6FAF3D] px-4 py-2 text-sm text-white hover:bg-[#5F9B34] disabled:opacity-60"
                  >
                    {adjustmentSaving ? 'Saving...' : 'Save adjustment'}
                  </button>
                </div>
              </div>
            )}

            <div className="mt-5 rounded-xl border p-4">
              <h4 className="font-medium">Adjustment history</h4>
              {adjustmentLoading ? (
                <div className="mt-3"><LoadingState /></div>
              ) : adjustments.length === 0 ? (
                <div className="mt-3 text-sm text-slate-500">No adjustments recorded yet.</div>
              ) : (
                <div className="mt-3 space-y-3">
                  {adjustments.map((adjustment) => (
                    <div key={adjustment.id} className="rounded-lg border border-slate-200 p-3 text-sm">
                      <div className="flex flex-col gap-1 sm:flex-row sm:items-center sm:justify-between">
                        <div className="font-medium">{adjustment.type} {formatInr(adjustment.amount)}</div>
                        <div className="text-xs text-slate-500">{adjustment.createdUtc ? new Date(adjustment.createdUtc).toLocaleString() : '-'}</div>
                      </div>
                      <div className="mt-1 text-slate-600">{adjustment.reason}</div>
                      {adjustment.note && <div className="mt-1 text-slate-500">{adjustment.note}</div>}
                      {adjustment.invoiceNumber && <div className="mt-1 text-xs text-slate-500">Invoice {adjustment.invoiceNumber}</div>}
                    </div>
                  ))}
                </div>
              )}
            </div>
          </div>
        </div>
      )}
    </Shell>
  )
}

function Shell({ title, children }: { title: string; children: React.ReactNode }) {
  return (
      <main className="mx-auto min-w-0 max-w-7xl px-4 py-4">
        <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
          <h1 className="text-2xl font-bold">{title}</h1>
        </div>
        {children}
      </main>
  )
}

function presentation(order: AdminOrder) {
  return orderPresentation(order.status, order.invoiceStatus, order.activeCancellationState,
    order.latestRefundIntentState, order.latestProviderRefundStatus)
}

function Badge({ children, tone = 'gray' }: { children: React.ReactNode; tone?: 'gray' | 'green' | 'amber' | 'red' }) {
  const colors =
    tone === 'green'
      ? 'bg-green-100 text-green-800'
      : tone === 'red'
      ? 'bg-red-100 text-red-800'
      : tone === 'amber'
      ? 'bg-amber-100 text-amber-800'
      : 'bg-slate-100 text-slate-700'
  return <span className={`inline-flex px-2 py-1 rounded-full text-xs font-medium ${colors}`}>{children}</span>
}

function formatOrderDate(value: string) {
  const day = new Date(value)
  return Number.isNaN(day.getTime()) ? '—' : orderDate.format(day)
}

function formatInr(value: number) {
  return orderMoney.format(Number(value || 0))
}

function normalizeInvoiceLabel(raw: string | undefined) {
  const normalized = String(raw || '').trim().toLowerCase()
  if (normalized === 'paid') return 'Paid'
  if (normalized === 'partiallypaid' || normalized === 'partially_paid' || normalized === 'partially paid') return 'Partially Paid'
  if (normalized === 'unpaid') return 'Unpaid'
  return 'Unpaid'
}

function getOrderStatusTone(raw: string | undefined): 'gray' | 'green' | 'red' {
  const status = String(raw || '').trim().toLowerCase()
  if (status === 'delivered') return 'green'
  if (status === 'cancelled' || status === 'canceled') return 'red'
  return 'gray'
}

function getInvoiceUi(order: AdminOrder): { label: string; tone: 'gray' | 'green' | 'amber'; due: number } {
  const total = Number(order.adjustedTotalAmount ?? order.totalAmount ?? 0)
  const paid = Number(order.amountPaid || 0)
  const appliedCredit = Number(order.appliedCreditAmount || 0)
  const settled = Number(order.settledAmount || (paid + appliedCredit))
  const due = Math.max(total - settled, 0)

  if (total > 0) {
    if (due <= 0) return { label: 'Paid', tone: 'green', due }
    if (settled > 0) return { label: 'Partially Paid', tone: 'amber', due }
    return { label: 'Unpaid', tone: 'gray', due }
  }

  const label = normalizeInvoiceLabel(order.invoiceStatus)
  const tone = label === 'Paid' ? 'green' : label === 'Partially Paid' ? 'amber' : 'gray'
  return { label, tone, due }
}

function getDueAmountClass(due: number) {
  if (due > 0) {
    return 'inline-flex rounded-full bg-rose-50 px-2 py-0.5 text-xs font-semibold text-rose-700 ring-1 ring-rose-100'
  }

  return 'text-xs text-slate-500'
}

function hasInvoice(order: AdminOrder) {
  return Boolean(String(order.invoiceStatus || '').trim())
}
