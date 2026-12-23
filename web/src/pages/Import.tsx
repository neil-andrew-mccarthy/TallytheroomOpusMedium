import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useId, useState, type ChangeEvent } from 'react'
import { Link } from 'react-router'
import { api, ApiError, formatDateTime, type ImportField, type ImportPreview, type ImportSummary } from '../api'
import { Alert, Button, Card, linkClass } from '../components/ui'
import { PageTitle } from './Basic'

export const fieldLabels: Record<ImportField, string> = {
  email: 'Email',
  first_name: 'First name',
  last_name: 'Last name',
  full_name: 'Full name (split into first and last)',
  phone: 'Phone',
  company: 'Company',
  job_title: 'Job title',
  tags: 'Tags (commas or semicolons separate several)',
}

/** The message to show before importing, or null when the mapping is ready. */
export function mappingProblem(mapping: (ImportField | null)[]): string | null {
  const count = (f: ImportField) => mapping.filter((m) => m === f).length
  if (count('email') === 0) return 'Choose the column that contains email addresses.'
  const twice = (Object.keys(fieldLabels) as ImportField[]).find((f) => f !== 'tags' && count(f) > 1)
  return twice ? `Only one column can be ${(fieldLabels[twice].split(' (')[0] ?? twice).toLowerCase()}.` : null
}

type History = { id: string; filename: string; createdCount: number; mergedCount: number; skippedCount: number; createdAt: string; userName: string | null }[]

export function ImportPage() {
  const client = useQueryClient()
  const inputId = useId()
  const [file, setFile] = useState<File | null>(null)
  const [mapping, setMapping] = useState<(ImportField | null)[]>([])
  const [confirm, setConfirm] = useState(false)
  // Changing the key empties the file input when the user starts again.
  const [attempt, setAttempt] = useState(0)

  const preview = useMutation({
    mutationFn: (f: File) => {
      const form = new FormData()
      form.append('file', f)
      return api<ImportPreview>('POST', '/import/preview', form)
    },
    onSuccess: (data) => setMapping(data.mapping),
  })
  const commit = useMutation({
    mutationFn: () => {
      const form = new FormData()
      form.append('file', file!)
      form.append('mapping', JSON.stringify(mapping))
      if (confirm) form.append('confirmPermission', 'true')
      return api<ImportSummary>('POST', '/import/commit', form)
    },
    onSuccess: async () => {
      await client.invalidateQueries({ queryKey: ['contacts'] })
      await client.invalidateQueries({ queryKey: ['contact-tags'] })
      await client.invalidateQueries({ queryKey: ['imports'] })
    },
  })
  const history = useQuery({ queryKey: ['imports'], queryFn: () => api<History>('GET', '/import/history') })

  const choose = (e: ChangeEvent<HTMLInputElement>) => {
    const f = e.target.files?.[0] ?? null
    setFile(f)
    commit.reset()
    preview.reset()
    if (f) preview.mutate(f)
  }
  const startAgain = () => { setFile(null); setConfirm(false); setAttempt((n) => n + 1); preview.reset(); commit.reset() }
  const problem = preview.data ? mappingProblem(mapping) : null
  const fileError = (preview.error instanceof ApiError && preview.error.fields.file) || preview.error?.message

  if (commit.data) return <Summary summary={commit.data} onAgain={startAgain} />

  return (
    <>
      <PageTitle>Import contacts</PageTitle>
      <div className="space-y-6">
        <Card title="1. Choose a file">
          <p className="mb-4 text-sm text-text-secondary">
            Upload a .csv or .xlsx file with one row per person and column names in the first row. Anyone listed more than once,
            or already in your contacts, is merged by email address. Existing details are kept, and blanks are filled in.
          </p>
          <label htmlFor={inputId} className="text-sm font-medium">Spreadsheet</label>
          <input key={attempt} id={inputId} type="file" accept=".csv,.xlsx,text/csv,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
            onChange={choose} disabled={preview.isPending || commit.isPending}
            className="mt-1 block w-full text-sm file:mr-3 file:rounded-card file:border file:border-border file:bg-white file:px-4 file:py-2 file:text-sm file:font-medium hover:file:bg-bg-subtle" />
          {preview.isPending && <p role="status" className="mt-2 text-sm text-text-secondary">Reading {file?.name}…</p>}
          <div className="mt-2"><Alert>{fileError}</Alert></div>
        </Card>

        {preview.data && (
          <Card title="2. Check the columns">
            <p className="mb-4 text-sm text-text-secondary">
              {preview.data.filename}: {preview.data.rowCount.toLocaleString('en-GB')} row{preview.data.rowCount === 1 ? '' : 's'}.
              We have matched the columns we recognise. Change any that are wrong, and choose "Don't import" for the rest.
            </p>
            <div className="overflow-x-auto">
              <table className="w-full text-left text-sm">
                <thead className="text-text-secondary">
                  <tr className="border-b border-border">
                    <th scope="col" className="py-2 pr-4 font-medium">Column in your file</th>
                    <th scope="col" className="py-2 pr-4 font-medium">Example values</th>
                    <th scope="col" className="py-2 font-medium">Import as</th>
                  </tr>
                </thead>
                <tbody>
                  {preview.data.headers.map((header, i) => (
                    <tr key={i} className="border-b border-border">
                      <td className="py-2 pr-4 font-medium">{header || `Column ${i + 1}`}</td>
                      <td className="max-w-64 py-2 pr-4 text-text-secondary">
                        <span className="line-clamp-2">{preview.data.samples.map((r) => r[i]).filter(Boolean).slice(0, 3).join(', ') || '–'}</span>
                      </td>
                      <td className="py-2">
                        <select aria-label={`Import ${header || `column ${i + 1}`} as`} value={mapping[i] ?? ''}
                          onChange={(e) => setMapping(mapping.map((m, j) => (j === i ? (e.target.value || null) as ImportField | null : m)))}
                          className="w-full min-w-48 rounded-card border border-border bg-white px-3 py-2 text-sm">
                          <option value="">Don't import</option>
                          {(Object.keys(fieldLabels) as ImportField[]).map((f) => <option key={f} value={f}>{fieldLabels[f]}</option>)}
                        </select>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>

            <label className="mt-6 flex gap-3 text-sm">
              <input type="checkbox" className="mt-0.5" checked={confirm} onChange={(e) => setConfirm(e.target.checked)} />
              <span>
                These people have agreed to receive marketing emails from us.
                <span className="block text-text-secondary">
                  Leave this unticked if you are not sure. They will still receive booking emails, but not campaigns.
                </span>
              </span>
            </label>

            <div className="mt-6 space-y-3">
              <Alert>{problem || (commit.error instanceof ApiError && commit.error.fields.mapping) || commit.error?.message}</Alert>
              <div className="flex gap-3">
                <Button disabled={!!problem || commit.isPending} onClick={() => commit.mutate()}>
                  {commit.isPending ? 'Importing…' : `Import ${preview.data.rowCount.toLocaleString('en-GB')} rows`}
                </Button>
                <Button variant="secondary" disabled={commit.isPending} onClick={startAgain}>Cancel</Button>
              </div>
            </div>
          </Card>
        )}

        {!!history.data?.length && (
          <Card title="Recent imports">
            <ul className="divide-y divide-border text-sm">
              {history.data.map((h) => (
                <li key={h.id} className="flex flex-wrap justify-between gap-2 py-2">
                  <span className="font-medium">{h.filename}</span>
                  <span className="text-text-secondary">
                    {h.createdCount} new, {h.mergedCount} merged, {h.skippedCount} skipped · {formatDateTime(h.createdAt)}
                    {h.userName && ` · ${h.userName}`}
                  </span>
                </li>
              ))}
            </ul>
          </Card>
        )}
      </div>
    </>
  )
}

function Summary({ summary, onAgain }: { summary: ImportSummary; onAgain: () => void }) {
  const figures = [
    { label: 'New contacts', value: summary.created },
    { label: 'Merged into existing contacts', value: summary.merged },
    { label: 'Skipped', value: summary.skipped },
  ]
  return (
    <>
      <PageTitle>Import complete</PageTitle>
      <div className="space-y-6">
        <Card>
          <dl className="grid gap-6 sm:grid-cols-3">
            {figures.map((f) => (
              <div key={f.label} className="flex flex-col-reverse">
                <dt className="text-sm text-text-secondary">{f.label}</dt>
                <dd className="text-3xl font-semibold">{f.value.toLocaleString('en-GB')}</dd>
              </div>
            ))}
          </dl>
          <div className="mt-6 flex flex-wrap gap-4">
            <Link to="/contacts" className={linkClass}>View contacts</Link>
            <button type="button" className={linkClass} onClick={onAgain}>Import another file</button>
          </div>
        </Card>
        {summary.skippedRows.length > 0 && (
          <Card title="Skipped rows">
            <p className="mb-3 text-sm text-text-secondary">Fix these in your file and import it again. Nothing is duplicated if you do.</p>
            <ul className="space-y-1 text-sm">
              {summary.skippedRows.map((s) => <li key={s.row}>Row {s.row}: {s.reason}</li>)}
            </ul>
            {summary.skipped > summary.skippedRows.length && (
              <p className="mt-2 text-sm text-text-secondary">and {summary.skipped - summary.skippedRows.length} more.</p>
            )}
          </Card>
        )}
      </div>
    </>
  )
}
