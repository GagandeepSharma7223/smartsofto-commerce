"use client"

import Link from 'next/link'
import { useRouter, useSearchParams } from 'next/navigation'
import { Suspense, useEffect, useRef, useState } from 'react'
import { categories, statuses, reference, support, type Detail, type Ticket } from '@/lib/support'

function Requests() {
  const query = useSearchParams()
  const router = useRouter()
  const id = Number(query.get('id'))
  const orderId = Number(query.get('orderId'))
  const allowed = orderId > 0 ? [1, 2, 3, 4, 5, 6, 7, 8, 10, 11] : [0, 5, 6, 7, 9, 10]
  const requestedCategory = Number(query.get('category'))
  const [category, setCategory] = useState(allowed.includes(requestedCategory) ? requestedCategory : allowed[0])
  const [rows, setRows] = useState<Ticket[]>([])
  const [detail, setDetail] = useState<Detail>()
  const [message, setMessage] = useState('')
  const [page, setPage] = useState(0)
  const [revision, refresh] = useState(0)
  const [notice, setNotice] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [loaded, setLoaded] = useState('')
  const draft = useRef({ signature: '', requestId: '' })
  const locked = useRef(false)
  const view = id + ':' + page

  useEffect(() => {
    let current = true
    const request = id > 0
      ? support<Detail>('/tickets/' + id).then(result => { if (current) setDetail(result) })
      : support<{ rows: Ticket[] }>('/tickets?page=' + page).then(result => { if (current) setRows(result.rows) })
    request.catch((e: Error) => { if (current) setError(e.message) })
      .finally(() => { if (current) setLoaded(view) })
    return () => { current = false }
  }, [id, page, revision, view])

  const ticket = detail?.ticket.id === id ? detail : undefined
  async function submit() {
    if (locked.current) return
    const action = ticket?.ticket.status === 3 ? 4 : 0
    const changes = ticket ? { action, version: ticket.version, message }
      : { category, description: message, orderId: orderId > 0 ? orderId : null }
    const path = ticket ? '/tickets/' + id + '/actions' : '/tickets'
    const signature = path + JSON.stringify(changes)
    if (draft.current.signature !== signature) draft.current = { signature, requestId: crypto.randomUUID() }
    locked.current = true
    setBusy(true)
    setError('')
    try {
      const result = await support<{ id: number; reference: string }>(path, { ...changes, requestId: draft.current.requestId })
      setMessage('')
      draft.current = { signature: '', requestId: '' }
      if (ticket) {
        setNotice(action === 4 ? 'Your request was reopened.' : 'Your reply was sent.')
        refresh(value => value + 1)
      } else {
        setNotice('Request received. Your reference is ' + result.reference + '.')
        router.replace('/account-support?id=' + result.id)
      }
    } catch (e) { setError((e as Error).message) }
    finally { locked.current = false; setBusy(false) }
  }

  const creating = !id && (query.has('new') || orderId > 0)
  const replying = ticket && ticket.ticket.status !== 4
  return <main className="mx-auto max-w-4xl space-y-5 px-4 py-8">
    <div className="flex flex-wrap items-center justify-between gap-3">
      <h1 className="text-2xl font-semibold">My Support Requests</h1>
      <Link className="underline" href={id || creating ? '/account-support' : '/contact'}>{id || creating ? 'All requests' : 'Help Centre'}</Link>
    </div>
    {notice && <p role="status">{notice}</p>}
    {error && <p role="alert" className="text-red-800">{error} <button className="underline" onClick={() => { setError(''); refresh(value => value + 1) }}>Refresh</button></p>}
    {loaded !== view && !creating && <p role="status">Loading support requests…</p>}
    {ticket && <section className="storefront-surface space-y-4 rounded-xl p-4 sm:p-6">
      <h2 className="text-xl font-semibold">{reference(id)} · {categories[ticket.ticket.category]}</h2>
      <p>{statuses[ticket.ticket.status]}{ticket.ticket.orderId && <> · <Link className="underline" href={'/order/' + ticket.ticket.orderId}>{ticket.ticket.orderNumber || 'Order details'}</Link></>}</p>
      <p className="text-sm">Opened {new Date(ticket.ticket.createdUtc).toLocaleString()} · Updated {new Date(ticket.ticket.updatedUtc).toLocaleString()}</p>
      <ol className="space-y-3">{ticket.conversation.map(post => <li key={post.id} className="rounded-lg border p-3">
        <p className="text-sm font-medium">{post.staff ? 'FreshMooz Support' : 'You'} · {new Date(post.createdUtc).toLocaleString()}</p>
        <p className="mt-1 whitespace-pre-wrap break-words">{post.body || statuses[post.toStatus]}</p>
      </li>)}</ol>
    </section>}
    {(creating || replying) && <form className="storefront-surface space-y-4 rounded-xl p-4 sm:p-6" onSubmit={e => { e.preventDefault(); void submit() }}>
      <h2 className="text-lg font-semibold">{creating ? orderId > 0 ? 'Get Help with This Order' : 'New support request' : 'Reply to FreshMooz Support'}</h2>
      {creating && <label className="block">Issue category
        <select className="storefront-input mt-1 w-full" value={category} onChange={e => setCategory(Number(e.target.value))}>
          {allowed.map(value => <option key={value} value={value}>{categories[value]}</option>)}
        </select>
      </label>}
      <label className="block">{ticket?.ticket.status === 3 ? 'Tell us what remains unresolved' : 'Your message'}
        <textarea className="storefront-input mt-1 w-full" rows={4} minLength={3} maxLength={4000} required value={message} onChange={e => setMessage(e.target.value)} />
      </label>
      <button className="storefront-button-primary" disabled={busy}>{busy ? 'Submitting…' : ticket?.ticket.status === 3 ? 'Reopen request' : replying ? 'Send reply' : 'Submit request'}</button>
    </form>}
    {!id && !creating && loaded === view && <section className="space-y-3">
      <Link href="/account-support?new=1" className="inline-block underline">Start a new request</Link>
      {!rows.length && <p>You have no support requests on this page.</p>}
      {rows.map(row => <Link key={row.id} href={'/account-support?id=' + row.id} className="storefront-surface block rounded-xl p-4">
        <p className="font-semibold">{reference(row.id)} · {categories[row.category]}</p>
        <p>{statuses[row.status]}{row.orderNumber && ' · ' + row.orderNumber}</p>
        <p className="text-sm">Opened {new Date(row.createdUtc).toLocaleDateString()} · Updated {new Date(row.updatedUtc).toLocaleString()}</p>
      </Link>)}
      <div className="flex gap-4">
        {page > 0 && <button className="underline" onClick={() => setPage(page - 1)}>Previous page</button>}
        {rows.length === 30 && <button className="underline" onClick={() => setPage(page + 1)}>Next page</button>}
      </div>
    </section>}
  </main>
}

export default function AccountSupportPage() {
  return <Suspense fallback={<p className="p-4">Loading support requests…</p>}><Requests /></Suspense>
}
