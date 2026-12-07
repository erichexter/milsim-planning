import { useQuery } from '@tanstack/react-query'
import { get, type Account } from '@/lib/api'
import { useSession } from './useSession'

/** `fresh`: ask again on mount even inside staleTime, for a page that acts on a fact that changes (hasAnyPlan). */
export function useAccount({ fresh = false }: { fresh?: boolean } = {}) {
  const session = useSession()
  return useQuery({
    queryKey: ['account', session?.token ? 'signed-in' : 'signed-out'],
    queryFn: () => get<Account>('account'),
    enabled: !!session,
    staleTime: 30_000,
    refetchOnMount: fresh ? 'always' : true,
  })
}
