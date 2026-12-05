import { useQuery } from '@tanstack/react-query'
import { get, type Account } from '@/lib/api'
import { useSession } from './useSession'

export function useAccount() {
  const session = useSession()
  return useQuery({
    queryKey: ['account', session?.token ? 'signed-in' : 'signed-out'],
    queryFn: () => get<Account>('account'),
    enabled: !!session,
    staleTime: 30_000,
  })
}
