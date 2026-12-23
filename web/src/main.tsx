import { MutationCache, QueryCache, QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { createBrowserRouter, RouterProvider } from 'react-router'
import { ApiError } from './api'
import { Shell } from './components/Shell'
import { AcceptInvite, ForgotPassword, Login, ResetPassword, Signup } from './pages/Auth'
import { ComingSoon, Dashboard, NotFound } from './pages/Basic'
import { ContactDetailPage, ContactsPage } from './pages/Contacts'
import { ImportPage } from './pages/Import'
import { SettingsPage } from './pages/Settings'
import './theme.css'

// If the session ends while the app is open, show the login page.
const onError = (error: unknown) => {
  if (error instanceof ApiError && error.status === 401 && client.getQueryData(['me'])) client.setQueryData(['me'], null)
}
const isClientError = (e: unknown) => e instanceof ApiError && e.status >= 400 && e.status < 500
const client: QueryClient = new QueryClient({
  queryCache: new QueryCache({ onError }),
  mutationCache: new MutationCache({ onError }),
  defaultOptions: { queries: { staleTime: 10_000, retry: (count, e) => count < 2 && !isClientError(e) } },
})

const router = createBrowserRouter([
  { path: '/login', element: <Login /> },
  { path: '/signup', element: <Signup /> },
  { path: '/forgot-password', element: <ForgotPassword /> },
  { path: '/reset-password', element: <ResetPassword /> },
  { path: '/accept-invite', element: <AcceptInvite /> },
  {
    element: <Shell />,
    children: [
      { path: '/', element: <Dashboard /> },
      { path: '/events', element: <ComingSoon title="Events" text="Create event pages, take registrations and manage attendees." /> },
      { path: '/contacts', element: <ContactsPage /> },
      { path: '/contacts/:id', element: <ContactDetailPage /> },
      { path: '/import', element: <ImportPage /> },
      { path: '/pipeline', element: <ComingSoon title="Pipeline" text="Follow deals from new to won." /> },
      { path: '/campaigns', element: <ComingSoon title="Campaigns" text="Send invitations and follow-ups to the right people." /> },
      { path: '/reports', element: <ComingSoon title="Reports" text="Compare revenue, costs and pipeline across events." /> },
      { path: '/settings', element: <SettingsPage /> },
      { path: '*', element: <NotFound /> },
    ],
  },
])

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>
  </StrictMode>,
)
