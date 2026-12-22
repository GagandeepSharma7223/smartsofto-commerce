"use client"

import Link from 'next/link'
import { useRouter, useSearchParams } from 'next/navigation'
import { Suspense, useEffect, useRef, useState } from 'react'
import { resolveUrl } from '@/lib/api'
import { getToken, useClientUser } from '@/lib/auth'

const statuses = ['Open', 'In Progress', 'Awaiting Customer', 'Resolved', 'Closed']
const categories = ['General', 'Delivery', 'Missing item', 'Incorrect item', 'Damaged product', 'Product quality', 'Payment', 'Refund', 'Cancellation', 'Account', 'Other', 'Incomplete delivery', 'Bulk orders & B2B']
const actions = ['Reply', 'Request information', 'Resolve', 'Close', 'Reopen', 'Add private note', 'Assign', 'Record affected item', 'Authorize replacement', 'Issue replacement stock', 'Refer for refund review', 'Record clarification', 'Record manual resolution']
const field = 'w-full rounded-md border border-slate-300 bg-white px-3 py-2'
const panel = 'rounded-xl border border-slate-200 bg-white p-4'
const reference = (id: number) => 'FM-SUP-' + String(id).padStart(6, '0')
const date = (value: string) => new Date(value).toLocaleString()
const customerLabel = (row: Row) => row.customer === null || row.customer === undefined ? 'Guest enquiry' : row.customer || 'Customer account'

type Row = { id: number; status: number; category: number; customer?: string; orderId?: number; orderNumber?: string; createdUtc: string; updatedUtc: string; acknowledgementOverdue: boolean; resolutionOverdue: boolean }
type Queue = { rows: Row[]; open: number; inProgress: number; awaitingCustomer: number; overdue: number; recentlyResolved: number }
type Staff = { id: string; name: string }
type Detail = { contactPhone?: string; items: { id: number; product: string; quantity: number }[]; ticket: Row; version: number; guestEmail?: string; clientId?: number; assignedToId?: string; acknowledgeByUtc: string; resolveByUtc: string; staffRespondedUtc?: string;
  conversation: { actorId?: string; orderItemId?: number; quantity?: number; id: number; staff: boolean; action: number; fromStatus: number; toStatus: number; createdUtc: string; body?: string; assignedToId?: string }[] }

async function request<T>(path: string, body?: object): Promise<T> {
  const token = getToken()
  if (!token) throw new Error('Sign in as an administrator to manage support requests.')
  const response = await fetch(resolveUrl('/api/support/admin/' + path), {
    method: body ? 'POST' : 'GET', cache: 'no-store',
    headers: { Authorization: 'Bearer ' + token, ...(body ? { 'Content-Type': 'application/json' } : {}) },
    body: body ? JSON.stringify(body) : undefined,
  })
  if (response.status === 204) return undefined as T
  if (response.status === 409) throw new Error('Another action updated this request. Refresh it and try again.')
  if (response.status === 404) throw new Error('The support request could not be found.')
  if (response.status === 400) throw new Error(response.headers.get('content-type')?.includes('text/plain') ? await response.text() : 'Check the selected action, filters or message.')
  if (!response.ok) throw new Error('Support is temporarily unavailable.')
  return response.json()
}

function TicketConversation({ detail, staff, onSaved }: { detail: Detail; staff: Staff[]; onSaved: () => void }) {
  const { ticket } = detail
  const available = ticket.status < 3 ? [0, 1, 2, 5, 6, ...(detail.items?.length ? [7, 8, 9, 10] : []), 11, 12] : ticket.status === 3 ? [3, 4, 5, 6] : [4, 5, 6]
  const [choice, setChoice] = useState(available[0])
  const [assignee, setAssignee] = useState(detail.assignedToId || '')
  const [message, setMessage] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const draft = useRef({ signature: '', requestId: '' })
  const locked = useRef(false)
  const action = available.includes(choice) ? choice : available[0]

  const needsItem = action >= 7 && action <= 10
  async function submit(form: FormData) {
    if (locked.current) return
    const input = { action, ...(needsItem ? { orderItemId: Number(form.get('item')), quantity: Number(form.get('quantity')) } : {}), version: detail.version, message: action === 6 ? null : message,
      assignedToId: action === 6 ? assignee || null : null }
    const signature = JSON.stringify(input)
    if (signature !== draft.current.signature) draft.current = { signature, requestId: crypto.randomUUID() }
    locked.current = true
    setBusy(true)
    setError('')
    try {
      await request('tickets/' + ticket.id + '/actions', { ...input, requestId: draft.current.requestId })
      setMessage('')
      draft.current = { signature: '', requestId: '' }
      onSaved()
    } catch (e) { setError((e as Error).message) }
    finally { locked.current = false; setBusy(false) }
  }

  return <section className={panel + ' space-y-4'} aria-labelledby="ticket-title">
    <div>
      <h2 id="ticket-title" className="text-lg font-semibold">{reference(ticket.id)} · {categories[ticket.category]}</h2>
      <p>{customerLabel(ticket)} · {statuses[ticket.status]}</p>
      {detail.contactPhone && <p>Contact mobile {detail.contactPhone}</p>}
      {ticket.category === 5 && <p className="font-semibold text-amber-800">Quality concern · Review the batch and escalate before resolving.</p>}
      {detail.guestEmail && <p className="mt-1 text-sm break-words">{detail.guestEmail} · Guest contact. Follow up directly and record the response here.</p>}
      <div className="flex flex-wrap gap-x-4 text-sm">
        {detail.clientId && <Link className="underline" href={'/clients?clientId=' + detail.clientId}>Customer details</Link>}
        {ticket.orderId && <Link className="underline" href={'/orders/' + ticket.orderId}>{ticket.orderNumber || 'Order details'}</Link>}
        {ticket.orderId && <Link className="underline" href={'/orders/' + ticket.orderId + '#cancellation-and-refund'}>Cancellation and refund</Link>}
      </div>
    </div>
    <dl className="grid gap-2 text-sm sm:grid-cols-2">
      <div><dt className="font-medium">Staff response due</dt><dd>{date(detail.acknowledgeByUtc)}</dd></div>
      <div><dt className="font-medium">Resolution due</dt><dd>{date(detail.resolveByUtc)}</dd></div>
      <div><dt className="font-medium">First staff response</dt><dd>{detail.staffRespondedUtc ? date(detail.staffRespondedUtc) : 'Pending'}</dd></div>
      <div><dt className="font-medium">Assigned to</dt><dd>{staff.find(member => member.id === detail.assignedToId)?.name || (detail.assignedToId ? 'Staff member unavailable' : 'Unassigned')}</dd></div>
    </dl>
    <ol className="space-y-2">{detail.conversation.map((post, index) => {
      const privateEntry = post.action >= 5
      return <li key={post.id} className={'rounded-lg border p-3 ' + (privateEntry ? 'bg-amber-50' : 'bg-slate-50')}>
        <p className="text-sm font-medium">{index === 0 ? 'Request opened' : post.staff ? actions[post.action] : post.action === 4 ? 'Customer reopened' : 'Customer replied'} · {date(post.createdUtc)}</p>
        {post.fromStatus !== post.toStatus && <p className="text-sm">{statuses[post.fromStatus]} → {statuses[post.toStatus]}</p>}
        {post.action === 6 && <p>{post.assignedToId ? staff.find(member => member.id === post.assignedToId)?.name || 'Staff member unavailable' : 'Assignment removed'}</p>}
        {post.orderItemId && <p>{detail.items.find(i => i.id === post.orderItemId)?.product || 'Item #' + post.orderItemId} × {post.quantity}</p>}
        {privateEntry && post.actorId && <p className="break-all text-xs">Recorded by {post.actorId}</p>}
        {post.body && <p className="mt-1 whitespace-pre-wrap break-words">{post.body}</p>}
      </li>
    })}</ol>
    <form className="space-y-3 border-t pt-4" onSubmit={e => { e.preventDefault(); void submit(new FormData(e.currentTarget)) }}>
      <label className="block">Action<select className={field} value={action} onChange={e => setChoice(Number(e.target.value))}>
        {available.map(value => <option key={value} value={value}>{value === 2 ? 'Resolve or reply and resolve' : actions[value]}</option>)}
      </select></label>
      {needsItem && <div className="grid gap-2 sm:grid-cols-2">
        <label>Order item<select className={field} name="item" required defaultValue="">
          <option value="">Choose item</option>
          {detail.items.map(item => <option value={item.id} key={item.id}>{item.product} · ordered {item.quantity}</option>)}
        </select></label>
        <label>Quantity<input className={field} required name="quantity" type="number" min="0.001" step="0.001" /></label>
        <p className="text-sm sm:col-span-2">Record affected items and the reason first. Authorization reserves no stock. Issue only the quantity actually handed over. Record the manual resolution in the complaint. Never return damaged stock to sale.</p>
        {action === 9 && <label className="sm:col-span-2"><input type="checkbox" required /> Confirm removal from saleable stock</label>}
        {action === 10 && <p className="sm:col-span-2">Use the order’s cancellation and refund panel to request or verify a refund. This note does not transfer money.</p>}
      </div>}
      {action === 6 ? <label className="block">Staff member<select className={field} value={assignee} onChange={e => setAssignee(e.target.value)}>
        <option value="">Unassigned</option>
        {staff.map(member => <option key={member.id} value={member.id}>{member.name || 'Administrator'}</option>)}
      </select></label> : <label className="block">{action >= 5 ? 'Private note' : [0, 1].includes(action) ? 'Customer message' : 'Optional customer message'}
        <textarea className={field} rows={3} maxLength={4000} minLength={3} required={action >= 5 || [0, 1].includes(action)} value={message} onChange={e => setMessage(e.target.value)} />
      </label>}
      {error && <p role="alert" className="text-red-800">{error}</p>}
      <button className="rounded-md bg-slate-900 px-4 py-2 text-white disabled:opacity-50" disabled={busy}>{busy ? 'Saving…' : action === 2 && message.trim() ? 'Reply and resolve' : actions[action]}</button>
    </form>
  </section>
}

function SupportQueue() {
  const user = useClientUser()
  const authorized = user?.role?.toLowerCase() === 'admin'
  const router = useRouter()
  const id = Number(useSearchParams().get('id'))
  const [queue, setQueue] = useState<Queue>()
  const [detail, setDetail] = useState<Detail>()
  const [staff, setStaff] = useState<Staff[]>([])
  const [filters, setFilters] = useState('')
  const [page, setPage] = useState(0)
  const [revision, refresh] = useState(0)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')

  useEffect(() => {
    if (!authorized) return
    let current = true
    request<Queue>('tickets?page=' + page + '&' + filters).then(result => { if (current) setQueue(result) })
      .catch((e: Error) => { if (current) setError(e.message) })
    if (id > 0) request<Detail>('tickets/' + id).then(result => { if (current) setDetail(result) })
      .catch((e: Error) => { if (current) setError(e.message) })
    return () => { current = false }
  }, [authorized, id, page, filters, revision])

  useEffect(() => {
    if (!authorized) return
    let current = true
    request<Staff[]>('staff').then(result => { if (current) setStaff(result) })
      .catch((e: Error) => { if (current) setError(e.message) })
    return () => { current = false }
  }, [authorized])

  if (user === undefined) return <p className="p-4" role="status">Loading support…</p>
  if (!authorized) return <main className="p-4"><Link className="underline" href={id > 0 ? '/login?support=' + id : '/login'}>Sign in as an administrator</Link></main>
  return <main className="mx-auto max-w-7xl space-y-4 px-4 py-6">
    <div className="flex items-center justify-between"><h1 className="text-2xl font-semibold">Support</h1>
      <button className="underline" onClick={() => { setError(''); refresh(value => value + 1) }}>Refresh</button>
    </div>
    {error && <p role="alert" className="text-red-800">{error}</p>}
    {notice && <p role="status">{notice}</p>}
    {queue && <dl className="grid grid-cols-2 gap-2 sm:grid-cols-5">
      {([['Open', queue.open], ['In Progress', queue.inProgress], ['Awaiting Customer', queue.awaitingCustomer], ['Overdue', queue.overdue], ['Resolved in last 7 days', queue.recentlyResolved]] as const).map(([name, count]) =>
        <div key={name} className={panel}><dt className="text-sm">{name}</dt><dd className={'text-xl font-semibold ' + (name === 'Overdue' && count ? 'text-red-800' : '')}>{count}</dd></div>)}
    </dl>}
    {id > 0 && <div className="space-y-2">
      <Link href="/support" className="text-sm underline">Back to queue</Link>
      {detail?.ticket.id === id ? <TicketConversation key={id} detail={detail} staff={staff} onSaved={() => { setNotice('Support request updated.'); refresh(value => value + 1) }} /> : !error && <p role="status">Loading ticket…</p>}
    </div>}
    <form className={panel + ' grid gap-3 sm:grid-cols-3 lg:grid-cols-6 lg:items-end'} onSubmit={e => {
      e.preventDefault()
      const applied = new URLSearchParams()
      new FormData(e.currentTarget).forEach((value, key) => { if (value) applied.set(key, String(value)) })
      setFilters(applied.toString()); setPage(0); setError('')
    }}>
      <label>Reference, customer or order<input className={field} name="search" maxLength={96} /></label>
      <label>Status<select className={field} name="status"><option value="">All</option>{statuses.map((status, index) => <option value={index} key={status}>{status}</option>)}</select></label>
      <label>Category<select className={field} name="category"><option value="">All</option>{categories.map((name, index) => <option value={index} key={name}>{name}</option>)}</select></label>
      <label>Created from<input className={field} name="from" type="date" /></label>
      <label>Created through<input className={field} name="to" type="date" /></label>
      <button className="rounded-md border px-3 py-2">Apply filters</button>
    </form>
    {!queue && !error && <p role="status">Loading support queue…</p>}
    {queue && !queue.rows.length && <p>No matching requests.</p>}
    {queue && <ul className="space-y-2">{queue.rows.map(row => <li key={row.id} className={panel}>
      <div className="flex flex-wrap items-start justify-between gap-2">
        <button className="text-left font-semibold underline" onClick={() => { setNotice(''); setError(''); router.push('/support?id=' + row.id) }}>{reference(row.id)} · {categories[row.category]}</button>
        <span>{statuses[row.status]}</span>
      </div>
      <p className="text-sm">{customerLabel(row)}{row.orderId && <> · <Link className="underline" href={'/orders/' + row.orderId}>{row.orderNumber || 'Order details'}</Link></>}</p>
      <p className="text-sm text-slate-600">Updated {date(row.updatedUtc)} · Opened {Math.max(0, Math.floor((Date.now() - Date.parse(row.createdUtc)) / 86400000))} day(s) ago</p>
      {(row.acknowledgementOverdue || row.resolutionOverdue) && <p className="text-sm font-medium text-red-800">{row.resolutionOverdue ? 'Resolution overdue' : 'Staff response overdue'}</p>}
    </li>)}</ul>}
    <div className="flex gap-4">
      {page > 0 && <button className="underline" onClick={() => setPage(page - 1)}>Previous page</button>}
      {queue?.rows.length === 30 && <button className="underline" onClick={() => setPage(page + 1)}>Next page</button>}
    </div>
  </main>
}

export default function SupportPage() {
  return <Suspense fallback={<p className="p-4">Loading support…</p>}><SupportQueue /></Suspense>
}
