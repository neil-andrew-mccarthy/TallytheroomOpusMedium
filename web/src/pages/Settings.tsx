import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type { FormEvent } from 'react'
import { api, ApiError, type Org, type Team } from '../api'
import { Alert, Button, Card, Field, Select } from '../components/ui'
import { useMe } from '../session'
import { PageTitle } from './Basic'

export function SettingsPage() {
  const isAdmin = useMe().data?.role === 'admin'
  return (
    <>
      <PageTitle>Settings</PageTitle>
      <div className="space-y-6">
        <Organisation isAdmin={isAdmin} />
        <TeamSection isAdmin={isAdmin} />
      </div>
    </>
  )
}

function Organisation({ isAdmin }: { isAdmin: boolean }) {
  const client = useQueryClient()
  const org = useQuery({ queryKey: ['org'], queryFn: () => api<Org>('GET', '/org') })
  const save = useMutation({
    mutationFn: (values: object) => api<Org>('PATCH', '/org', values),
    onSuccess: (data) => {
      client.setQueryData(['org'], data)
      return client.invalidateQueries({ queryKey: ['me'] })
    },
  })
  const fields = save.error instanceof ApiError ? save.error.fields : {}
  if (!org.data) return <Card title="Organisation"><Alert>{org.error?.message}</Alert></Card>

  const submit = (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault()
    save.mutate(Object.fromEntries(new FormData(e.currentTarget)))
  }
  return (
    <Card title="Organisation">
      <form onSubmit={submit} className="max-w-md">
        <fieldset disabled={!isAdmin || save.isPending} className="min-w-0 space-y-4">
          <Alert>{save.error?.message}</Alert>
          {save.isSuccess && <Alert tone="info">Saved.</Alert>}
          <Field label="Name" name="name" required maxLength={120} defaultValue={org.data.name} error={fields.name} />
          <Field label="Web address" name="slug" required maxLength={50} defaultValue={org.data.slug} error={fields.slug}
            hint="Changing this will break event links you have already shared." />
          <Field label="Email sender name" name="senderName" required maxLength={120} defaultValue={org.data.senderName} error={fields.senderName} />
          <Field label="Brand colour" name="brandColour" type="color" className="h-10" defaultValue={org.data.brandColour.toLowerCase()}
            error={fields.brandColour} hint="Used on your public event pages." />
          {isAdmin ? <Button>Save</Button> : <p className="text-sm text-text-secondary">Only admins can change these settings.</p>}
        </fieldset>
      </form>
    </Card>
  )
}

function TeamSection({ isAdmin }: { isAdmin: boolean }) {
  const client = useQueryClient()
  const me = useMe().data
  const team = useQuery({ queryKey: ['team'], queryFn: () => api<Team>('GET', '/team') })
  const refresh = () => client.invalidateQueries({ queryKey: ['team'] })
  const invite = useMutation({ mutationFn: (values: object) => api('POST', '/team/invite', values), onSuccess: refresh })
  const remove = useMutation({ mutationFn: (path: string) => api('DELETE', path), onSuccess: refresh })
  const fields = invite.error instanceof ApiError ? invite.error.fields : {}

  const submit = (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault()
    const form = e.currentTarget
    invite.mutate(Object.fromEntries(new FormData(form)), { onSuccess: () => form.reset() })
  }
  const rows = [
    ...(team.data?.members ?? []).map((m) => ({ ...m, path: `/team/${m.id}`, status: 'Active', action: 'Remove' })),
    ...(team.data?.invites ?? []).map((i) => ({
      ...i,
      name: '–',
      path: `/team/invites/${i.id}`,
      status: new Date(i.expiresAt) > new Date() ? 'Invited' : 'Invite expired',
      action: 'Cancel invite',
    })),
  ]
  return (
    <Card title="Team">
      <Alert>{team.error?.message ?? remove.error?.message}</Alert>
      <div className="relative overflow-x-auto">
        <table className="w-full text-left text-sm">
          <thead className="text-text-secondary">
            <tr className="border-b border-border">
              {['Name', 'Email', 'Role', 'Status'].map((h) => <th key={h} className="py-2 pr-4 font-medium">{h}</th>)}
              <th><span className="sr-only">Actions</span></th>
            </tr>
          </thead>
          <tbody>
            {rows.map((r) => (
              <tr key={r.id} className="border-b border-border">
                <td className="py-2 pr-4">{r.name}</td>
                <td className="py-2 pr-4">{r.email}</td>
                <td className="py-2 pr-4">{r.role === 'admin' ? 'Admin' : 'Staff'}</td>
                <td className="py-2 pr-4">{r.status}</td>
                <td className="py-2 text-right whitespace-nowrap">
                  {isAdmin && r.id !== me?.id && (
                    <button type="button" className="text-hot hover:underline" disabled={remove.isPending} aria-label={`${r.action}: ${r.email}`}
                      onClick={() => { if (window.confirm(`${r.action}: ${r.email}?`)) remove.mutate(r.path) }}>
                      {r.action}
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {isAdmin && (
        <form onSubmit={submit} className="mt-6 max-w-md space-y-4">
          <h3 className="text-sm font-semibold">Invite someone</h3>
          {!fields.email && <Alert>{invite.error?.message}</Alert>}
          {invite.isSuccess && <Alert tone="info">Invitation sent.</Alert>}
          <Field label="Email" name="email" type="email" required error={fields.email} />
          <Select label="Role" name="role" defaultValue="staff">
            <option value="staff">Staff</option>
            <option value="admin">Admin (can change settings and manage the team)</option>
          </Select>
          <Button disabled={invite.isPending}>Send invitation</Button>
        </form>
      )}
    </Card>
  )
}
