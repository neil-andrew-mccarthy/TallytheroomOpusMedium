export type Role = 'admin' | 'staff'
export type Me = {
  id: string
  name: string
  email: string
  role: Role
  org: { id: string; name: string; slug: string; brandColour: string; logoUrl: string | null }
}
export type Org = {
  name: string
  slug: string
  brandColour: string
  logoUrl: string | null
  senderName: string
  timezone: string
}
export type Team = {
  members: { id: string; name: string; email: string; role: Role }[]
  invites: { id: string; email: string; role: Role; expiresAt: string }[]
}

export type Warmth = 'hot' | 'warm' | 'cold'
export type ContactRow = {
  id: string
  email: string
  firstName: string | null
  lastName: string | null
  company: string | null
  warmthStatus: Warmth
  warmthScore: number
  tags: string[]
  lastActivityAt: string
}
export type ContactPage = { total: number; page: number; pageSize: number; items: ContactRow[] }
export type Contact = Omit<ContactRow, 'lastActivityAt'> & {
  phone: string | null
  jobTitle: string | null
  gdprConsentAt: string | null
  marketingConsentAt: string | null
  marketingConsentSource: string | null
  unsubscribedAt: string | null
  createdAt: string
  updatedAt: string
}
export type TimelineItem = { id: string; type: string; description: string; createdAt: string; userName: string | null }
export type ImportField = 'email' | 'first_name' | 'last_name' | 'full_name' | 'phone' | 'company' | 'job_title' | 'tags'
export type ImportPreview = {
  filename: string
  rowCount: number
  headers: string[]
  mapping: (ImportField | null)[]
  samples: string[][]
}
export type ImportSummary = { id: string; created: number; merged: number; skipped: number; skippedRows: { row: number; reason: string }[] }

export class ApiError extends Error {
  readonly status: number
  readonly fields: Record<string, string>
  constructor(status: number, message: string, fields: Record<string, string> = {}) {
    super(message)
    this.status = status
    this.fields = fields
  }
}

export async function api<T = void>(method: string, path: string, body?: unknown): Promise<T> {
  let response: Response
  try {
    response = await fetch(`/api${path}`, {
      method,
      // The API refuses changes without this header. See CsrfHeaderMiddleware.
      headers: {
        'X-Requested-With': 'TallyTheRoom',
        // The browser sets the content type for uploads itself, including the multipart boundary.
        ...(body === undefined || body instanceof FormData ? {} : { 'Content-Type': 'application/json' }),
      },
      body: body === undefined ? undefined : body instanceof FormData ? body : JSON.stringify(body),
    })
  } catch {
    throw new ApiError(0, 'Could not reach TallyTheRoom. Check your connection and try again.')
  }
  if (response.status === 204) return undefined as T

  const data = await response.json().catch(() => null)
  if (response.ok) return data as T

  const fields = Object.fromEntries(
    Object.entries((data?.errors ?? {}) as Record<string, string[]>).map(([key, value]) => [key, value[0] ?? '']),
  )
  const message =
    response.status === 429 ? 'Too many attempts. Wait a minute and try again.'
    : Object.keys(fields).length > 0 ? 'Check the highlighted fields.'
    : response.status < 500 && data?.title ? String(data.title)
    : 'Something went wrong. Please try again.'
  throw new ApiError(response.status, message, fields)
}

/** "Leeds Training Co." becomes "leeds-training-co", matching the rules the API enforces. */
export function slugify(name: string): string {
  return name
    .normalize('NFKD')
    .replace(/[\u0300-\u036f'’]/g, '')
    .toLowerCase()
    .replace(/&/g, ' and ')
    .replace(/[^a-z0-9]+/g, '-')
    .slice(0, 50)
    .replace(/^-+|-+$/g, '')
}

const londonDate = new Intl.DateTimeFormat('en-GB', { timeZone: 'Europe/London', day: '2-digit', month: '2-digit', year: 'numeric' })
const londonDateTime = new Intl.DateTimeFormat('en-GB', {
  timeZone: 'Europe/London', day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit',
})

/** Times are stored in UTC and always shown in UK time, as DD/MM/YYYY. */
export const formatDate = (iso: string) => londonDate.format(new Date(iso))
export const formatDateTime = (iso: string) => londonDateTime.format(new Date(iso))

export function displayName(c: { firstName: string | null; lastName: string | null; email: string }): string {
  return [c.firstName, c.lastName].filter(Boolean).join(' ') || c.email
}

/** Builds a query string, leaving out empty values. */
export function query(params: Record<string, string | number | undefined | null>): string {
  const search = new URLSearchParams()
  for (const [key, value] of Object.entries(params)) if (value !== undefined && value !== null && value !== '') search.set(key, String(value))
  const text = search.toString()
  return text ? `?${text}` : ''
}
