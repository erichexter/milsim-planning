import { Link } from 'react-router'
import { Card } from '@/components/ui'

export function NotFoundPage() {
  return (
    <main className="flex justify-center px-4 pt-16">
      <Card className="w-full max-w-[460px] p-8">
        <h1 className="m-0 text-[24px] font-bold">This page does not exist</h1>
        <p className="mb-0 mt-2 text-[15px] text-muted">
          The link may be old, or the plan may not be shared with you. <Link to="/plans">Go to My plans</Link>
        </p>
      </Card>
    </main>
  )
}
