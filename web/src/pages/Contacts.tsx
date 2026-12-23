import { keepPreviousData, useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Download, Upload } from 'lucide-react'
import { useEffect, useState, type FormEvent } from 'react'
import { Link, useParams, useSearchParams } from 'react-router'
import {
  api, ApiError, displayName, formatDate, formatDateTime, query,
  type Contact, type ContactPage, type TimelineItem,
} from '../api'
import { Alert, Button, Card, Field, linkClass, Select, Tag, Textarea, WarmthBadge } from '../components/ui'
import { PageTitle } from './Basic'

const secondaryLink = 'inline-flex items-center gap-2 rounded-card border border-border bg-white px-4 py-2 text-sm font-medium hover:bg-bg-subtle'

export function ContactsPage() {
  const [params, setParams] = useSearchParams()
  const filters = {
    q: params.get('q') ?? '',
    warmth: params.get('warmth') ?? '',
    tag: params.get('tag') ?? '',
    sort: params.get('sort') ?? '',
  }
  const page = Number(params.get('page') ?? '1') || 1
  const [search, setSearch] = useState(filters.q)
  const [selected, setSelected] = useState<Set<string>>(new Set())

  const update = (changes: Record<string, string>) => {
    const next = new URLSearchParams(params)
    for (const [key, value] of Object.entries(changes)) if (value) next.set(key, value); else next.delete(key)
    if (!('page' in changes)) next.delete('page')
    setParams(next, { replace: true })
    setSelected(new Set())
  }

  // Search as the user types, once they pause.
  useEffect(() => {
    if (search.trim() === filters.q) return
    const timer = setTimeout(() => update({ q: search.trim() }), 300)
    return () => clearTimeout(timer)
  })

  const contacts = useQuery({
    queryKey: ['contacts', filters, page],
    queryFn: () => api<ContactPage>('GET', `/contacts${query({ ...filters, page })}`),
    placeholderData: keepPreviousData,
  })
  const tags = useQuery({ queryKey: ['contact-tags'], queryFn: () => api<string[]>('GET', '/contacts/tags') })

  const data = contacts.data
  const pages = data ? Math.max(1, Math.ceil(data.total / data.pageSize)) : 1
  const filtered = !!(filters.q || filters.warmth || filters.tag)
  const allOnPage = !!data?.items.length && data.items.every((c) => selected.has(c.id))
  const toggle = (id: string) => setSelected((s) => { const n = new Set(s); if (n.has(id)) n.delete(id); else n.add(id); return n })

  return (
    <>
      <div className="mb-6 flex flex-wrap items-center justify-between gap-3">
        <h1 className="text-2xl font-semibold tracking-tight">Contacts</h1>
        <div className="flex flex-wrap gap-2">
          <ExportLinks path="/export/contacts" params={filters} />
          <Link to="/import" className="inline-flex items-center gap-2 rounded-card bg-brand-strong px-4 py-2 text-base font-bold text-white hover:opacity-90">
            <Upload size={18} aria-hidden /> Import
          </Link>
        </div>
      </div>

      <div className="mb-4 grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <Field label="Search" type="search" placeholder="Name, email or company" value={search} onChange={(e) => setSearch(e.target.value)} />
        <Select label="Warmth" value={filters.warmth} onChange={(e) => update({ warmth: e.target.value })}>
          <option value="">All</option>
          <option value="hot">Hot</option>
          <option value="warm">Warm</option>
          <option value="cold">Cold</option>
        </Select>
        <Select label="Tag" value={filters.tag} onChange={(e) => update({ tag: e.target.value })}>
          <option value="">All</option>
          {tags.data?.map((t) => <option key={t} value={t}>{t}</option>)}
        </Select>
        <Select label="Sort by" value={filters.sort} onChange={(e) => update({ sort: e.target.value })}>
          <option value="">Latest activity</option>
          <option value="score">Warmth score</option>
          <option value="name">Name</option>
          <option value="company">Company</option>
        </Select>
      </div>

      <Alert>{contacts.error?.message}</Alert>
      {selected.size > 0 && <BulkTag ids={[...selected]} onDone={() => setSelected(new Set())} />}

      {data && data.total === 0 && !filtered ? (
        <Card title="No contacts yet">
          <p className="mb-4 text-sm text-text-secondary">
            Import your existing spreadsheet of attendees. Columns are matched for you, and anyone listed twice becomes one contact.
          </p>
          <Link to="/import" className={linkClass}>Import a spreadsheet</Link>
        </Card>
      ) : (
        <div className="overflow-x-auto rounded-card border border-border">
          <table className="w-full text-left text-sm">
            <caption className="sr-only">Contacts</caption>
            <thead className="bg-bg-subtle text-text-secondary">
              <tr className="border-b border-border">
                <th className="w-10 px-3 py-2">
                  <input type="checkbox" aria-label="Select all on this page" checked={allOnPage}
                    onChange={() => setSelected(allOnPage ? new Set() : new Set(data?.items.map((c) => c.id)))} />
                </th>
                {['Name', 'Company', 'Warmth', 'Tags', 'Last activity'].map((h) => (
                  <th key={h} scope="col" className="px-3 py-2 font-medium">{h}</th>
                ))}
              </tr>
            </thead>
            <tbody>
              {data?.items.map((c) => (
                <tr key={c.id} className="border-b border-border last:border-0 hover:bg-bg-subtle">
                  <td className="px-3 py-2">
                    <input type="checkbox" aria-label={`Select ${displayName(c)}`} checked={selected.has(c.id)} onChange={() => toggle(c.id)} />
                  </td>
                  <td className="px-3 py-2">
                    <Link to={`/contacts/${c.id}`} className="font-medium hover:underline">{displayName(c)}</Link>
                    {(c.firstName || c.lastName) && <div className="text-xs text-text-secondary">{c.email}</div>}
                  </td>
                  <td className="px-3 py-2">{c.company ?? '–'}</td>
                  <td className="px-3 py-2"><WarmthBadge status={c.warmthStatus} score={c.warmthScore} /></td>
                  <td className="px-3 py-2">
                    <div className="flex flex-wrap gap-1">{c.tags.slice(0, 3).map((t) => <Tag key={t}>{t}</Tag>)}
                      {c.tags.length > 3 && <span className="text-xs text-text-secondary">+{c.tags.length - 3}</span>}</div>
                  </td>
                  <td className="px-3 py-2 whitespace-nowrap">{formatDate(c.lastActivityAt)}</td>
                </tr>
              ))}
              {data?.items.length === 0 && (
                <tr><td colSpan={6} className="px-3 py-6 text-center text-text-secondary">No contacts match these filters.</td></tr>
              )}
            </tbody>
          </table>
        </div>
      )}

      {data && data.total > 0 && (
        <nav aria-label="Pages" className="mt-4 flex items-center justify-between text-sm text-text-secondary">
          <span>{data.total.toLocaleString('en-GB')} contact{data.total === 1 ? '' : 's'}</span>
          {pages > 1 && (
            <span className="flex items-center gap-2">
              <Button variant="secondary" disabled={page <= 1} onClick={() => update({ page: String(page - 1) })}>Previous</Button>
              Page {page} of {pages}
              <Button variant="secondary" disabled={page >= pages} onClick={() => update({ page: String(page + 1) })}>Next</Button>
            </span>
          )}
        </nav>
      )}
    </>
  )
}

export function ExportLinks({ path, params }: { path: string; params: Record<string, string> }) {
  return (
    <>
      <a className={secondaryLink} href={`/api${path}${query({ ...params, format: 'csv' })}`} download>
        <Download size={16} aria-hidden /> CSV
      </a>
      <a className={secondaryLink} href={`/api${path}${query({ ...params, format: 'xlsx' })}`} download>
        <Download size={16} aria-hidden /> Excel
      </a>
    </>
  )
}

function BulkTag({ ids, onDone }: { ids: string[]; onDone: () => void }) {
  const client = useQueryClient()
  const [tag, setTag] = useState('')
  const save = useMutation({
    mutationFn: (body: { add?: string[]; remove?: string[] }) => api<{ updated: number }>('POST', '/contacts/tags', { ids, ...body }),
    onSuccess: async () => {
      setTag('')
      onDone()
      await client.invalidateQueries({ queryKey: ['contacts'] })
      await client.invalidateQueries({ queryKey: ['contact-tags'] })
    },
  })
  const submit = (e: FormEvent) => { e.preventDefault(); if (tag.trim()) save.mutate({ add: [tag.trim()] }) }
  return (
    <form onSubmit={submit} className="mb-4 flex flex-wrap items-end gap-3 rounded-card border border-border bg-bg-subtle p-3">
      <p className="w-full text-sm font-medium sm:w-auto sm:self-center">{ids.length} selected</p>
      <div className="min-w-48 flex-1"><Field label="Tag" value={tag} maxLength={50} onChange={(e) => setTag(e.target.value)} /></div>
      <Button disabled={save.isPending || !tag.trim()}>Add tag</Button>
      <Button type="button" variant="secondary" disabled={save.isPending || !tag.trim()} onClick={() => save.mutate({ remove: [tag.trim()] })}>
        Remove tag
      </Button>
      <div className="w-full"><Alert>{save.error?.message}</Alert></div>
    </form>
  )
}

export function ContactDetailPage() {
  const { id } = useParams()
  const contact = useQuery({ queryKey: ['contact', id], queryFn: () => api<Contact>('GET', `/contacts/${id}`) })

  if (contact.error instanceof ApiError && contact.error.status === 404) {
    return <><PageTitle>Contact not found</PageTitle><Link to="/contacts" className={linkClass}>Back to contacts</Link></>
  }
  if (!contact.data) return <Alert>{contact.error?.message}</Alert>
  const c = contact.data

  return (
    <>
      <Link to="/contacts" className={`${linkClass} text-sm`}>← Contacts</Link>
      <div className="mt-2 mb-6 flex flex-wrap items-center gap-3">
        <h1 className="text-2xl font-semibold tracking-tight">{displayName(c)}</h1>
        <WarmthBadge status={c.warmthStatus} score={c.warmthScore} />
        <span className="text-sm text-text-secondary">Score {c.warmthScore}</span>
      </div>
      <div className="grid gap-6 lg:grid-cols-5">
        <div className="space-y-6 lg:col-span-2">
          <Profile contact={c} />
          <Card title="Email permission">
            <p className="text-sm">{permission(c)}</p>
            {c.gdprConsentAt && <p className="mt-2 text-sm text-text-secondary">Accepted booking terms {formatDate(c.gdprConsentAt)}.</p>}
          </Card>
        </div>
        <div className="lg:col-span-3"><Timeline id={c.id} /></div>
      </div>
    </>
  )
}

function permission(c: Contact): string {
  if (c.unsubscribedAt) return `Unsubscribed on ${formatDate(c.unsubscribedAt)}. They will not receive campaigns.`
  if (!c.marketingConsentAt) return 'No marketing permission. They receive booking emails only.'
  const how = c.marketingConsentSource === 'import' ? 'confirmed by your team on import' : 'opted in'
  return `Can receive campaigns: ${how} on ${formatDate(c.marketingConsentAt)}.`
}

function Profile({ contact }: { contact: Contact }) {
  const client = useQueryClient()
  const save = useMutation({
    mutationFn: (values: object) => api<Contact>('PATCH', `/contacts/${contact.id}`, values),
    onSuccess: async (data) => {
      client.setQueryData(['contact', contact.id], data)
      await client.invalidateQueries({ queryKey: ['timeline', contact.id] })
      await client.invalidateQueries({ queryKey: ['contacts'] })
      await client.invalidateQueries({ queryKey: ['contact-tags'] })
    },
  })
  const fields = save.error instanceof ApiError ? save.error.fields : {}
  const submit = (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault()
    const values = Object.fromEntries(new FormData(e.currentTarget)) as Record<string, string>
    save.mutate({ ...values, tags: (values.tags ?? '').split(',').map((t) => t.trim()).filter(Boolean) })
  }
  return (
    <Card title="Details">
      {/* Re-created after each save, so the form shows what was stored. */}
      <form key={contact.updatedAt} onSubmit={submit}>
        <fieldset disabled={save.isPending} className="min-w-0 space-y-4">
          {!Object.keys(fields).length && <Alert>{save.error?.message}</Alert>}
          {save.isSuccess && <Alert tone="info">Saved.</Alert>}
          <Field label="Email" name="email" type="email" required defaultValue={contact.email} error={fields.email} />
          <div className="grid gap-4 sm:grid-cols-2">
            <Field label="First name" name="firstName" maxLength={100} defaultValue={contact.firstName ?? ''} error={fields.firstName} />
            <Field label="Last name" name="lastName" maxLength={100} defaultValue={contact.lastName ?? ''} error={fields.lastName} />
          </div>
          <Field label="Phone" name="phone" type="tel" maxLength={40} defaultValue={contact.phone ?? ''} error={fields.phone} />
          <Field label="Company" name="company" maxLength={200} defaultValue={contact.company ?? ''} error={fields.company} />
          <Field label="Job title" name="jobTitle" maxLength={200} defaultValue={contact.jobTitle ?? ''} error={fields.jobTitle} />
          <Field label="Tags" name="tags" defaultValue={contact.tags.join(', ')} error={fields.tags} hint="Separate tags with commas." />
          <p className="text-xs text-text-secondary">Added {formatDate(contact.createdAt)}</p>
          <Button>Save</Button>
        </fieldset>
      </form>
    </Card>
  )
}

const timelineDot: Record<string, string> = {
  note: 'bg-brand-indigo',
  imported: 'bg-brand-cyan',
  import_merged: 'bg-brand-cyan',
}

function Timeline({ id }: { id: string }) {
  const client = useQueryClient()
  const timeline = useInfiniteQuery({
    queryKey: ['timeline', id],
    queryFn: ({ pageParam }) =>
      api<{ items: TimelineItem[]; more: boolean }>('GET', `/contacts/${id}/timeline${query({ before: pageParam })}`),
    initialPageParam: undefined as string | undefined,
    getNextPageParam: (last) => (last.more ? last.items.at(-1)?.createdAt : undefined),
  })
  const [note, setNote] = useState('')
  const add = useMutation({
    mutationFn: () => api<TimelineItem>('POST', `/contacts/${id}/notes`, { body: note }),
    onSuccess: async () => {
      setNote('')
      await client.invalidateQueries({ queryKey: ['timeline', id] })
      await client.invalidateQueries({ queryKey: ['contacts'] })
    },
  })
  const fields = add.error instanceof ApiError ? add.error.fields : {}
  const items = timeline.data?.pages.flatMap((p) => p.items) ?? []

  return (
    <Card title="Timeline">
      <form onSubmit={(e) => { e.preventDefault(); add.mutate() }} className="mb-6 space-y-2">
        <Textarea label="Add a note" rows={3} maxLength={5000} value={note} onChange={(e) => setNote(e.target.value)} error={fields.body} />
        {!fields.body && <Alert>{add.error?.message}</Alert>}
        <Button disabled={add.isPending || !note.trim()}>Add note</Button>
      </form>
      <Alert>{timeline.error?.message}</Alert>
      <ol className="space-y-4">
        {items.map((item) => (
          <li key={item.id} className="flex gap-3">
            <span aria-hidden className={`mt-1.5 size-2 shrink-0 rounded-full ${timelineDot[item.type] ?? 'bg-cold'}`} />
            <div className="min-w-0">
              <p className={`text-sm ${item.type === 'note' ? 'whitespace-pre-wrap' : ''}`}>{item.description}</p>
              <p className="text-xs text-text-secondary">
                {item.type === 'note' ? 'Note' : 'Activity'} · {formatDateTime(item.createdAt)}{item.userName && ` · ${item.userName}`}
              </p>
            </div>
          </li>
        ))}
      </ol>
      {timeline.hasNextPage && (
        <Button variant="secondary" className="mt-4" disabled={timeline.isFetchingNextPage} onClick={() => timeline.fetchNextPage()}>
          Show older
        </Button>
      )}
    </Card>
  )
}
