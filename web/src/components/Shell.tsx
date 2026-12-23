import { useMutation } from '@tanstack/react-query'
import { CalendarDays, ChartColumn, LayoutDashboard, LogOut, Mail, Menu, Settings, SquareKanban, Users } from 'lucide-react'
import { useState } from 'react'
import { Navigate, NavLink, Outlet, useLocation } from 'react-router'
import { api } from '../api'
import { useMe } from '../session'
import { Alert } from './ui'

const nav = [
  { to: '/', label: 'Dashboard', icon: LayoutDashboard },
  { to: '/events', label: 'Events', icon: CalendarDays },
  { to: '/contacts', label: 'Contacts', icon: Users },
  { to: '/pipeline', label: 'Pipeline', icon: SquareKanban },
  { to: '/campaigns', label: 'Campaigns', icon: Mail },
  { to: '/reports', label: 'Reports', icon: ChartColumn },
  { to: '/settings', label: 'Settings', icon: Settings },
]
const activeItem =
  "bg-white font-semibold before:absolute before:inset-y-1.5 before:left-0 before:w-1 before:rounded-full before:bg-brand before:content-['']"

export function Shell() {
  const { data: me, isPending, error } = useMe()
  const [open, setOpen] = useState(false)
  const location = useLocation()
  const logout = useMutation({
    mutationFn: () => api('POST', '/auth/logout'),
    // A full page load guarantees that none of this organisation's data stays in memory.
    onSuccess: () => window.location.assign('/login'),
  })

  if (isPending) return <p className="p-8 text-sm text-text-secondary">Loading…</p>
  if (error) return <div className="mx-auto max-w-md p-8"><Alert>{error.message}</Alert></div>
  if (!me) return <Navigate to="/login" replace state={{ from: location.pathname }} />

  return (
    <div className="min-h-screen md:flex">
      <header className="flex items-center justify-between border-b border-border p-4 md:hidden">
        <img src="/logo-200.svg" alt="TallyTheRoom" className="h-8" />
        <button type="button" aria-label="Menu" aria-expanded={open} aria-controls="sidebar" onClick={() => setOpen(!open)}><Menu /></button>
      </header>
      <aside id="sidebar" className={`${open ? 'flex' : 'hidden'} flex-col border-border bg-bg-subtle md:sticky md:top-0 md:flex md:h-screen md:w-60 md:shrink-0 md:border-r`}>
        <img src="/logo-200.svg" alt="TallyTheRoom" className="m-4 hidden h-8 self-start md:block" />
        <nav aria-label="Main" className="flex-1 space-y-1 p-3">
          {nav.map(({ to, label, icon: Icon }) => (
            <NavLink key={to} to={to} end={to === '/'} onClick={() => setOpen(false)}
              className={({ isActive }) => `relative flex items-center gap-3 rounded-card px-3 py-2 text-sm ${isActive ? activeItem : 'text-cold hover:bg-white'}`}>
              <Icon size={18} aria-hidden /> {label}
            </NavLink>
          ))}
        </nav>
        <div className="flex items-center justify-between gap-2 border-t border-border p-4 text-sm">
          <div className="min-w-0">
            <p className="truncate font-medium">{me.name}</p>
            <p className="truncate text-cold">{me.org.name}</p>
          </div>
          <button type="button" aria-label="Log out" title="Log out" disabled={logout.isPending} onClick={() => logout.mutate()}><LogOut size={18} /></button>
        </div>
      </aside>
      <main className="mx-auto w-full max-w-5xl min-w-0 p-6 md:p-10"><Outlet /></main>
    </div>
  )
}
