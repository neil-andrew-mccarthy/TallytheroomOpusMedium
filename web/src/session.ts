import { useQuery } from '@tanstack/react-query'
import { api, ApiError, type Me } from './api'

/** The signed-in user, or null when signed out. */
export function useMe() {
  return useQuery({
    queryKey: ['me'],
    queryFn: () =>
      api<Me>('GET', '/auth/me').catch((e: unknown) => {
        if (e instanceof ApiError && e.status === 401) return null
        throw e
      }),
  })
}
