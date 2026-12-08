import { useState, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { Button, Card, Field, Input, Note } from '@/components/ui'
import { ApiError, NetworkError, get, post, type FieldView, type MyField } from '@/lib/api'

/**
 * Your fields (#1087, path B). The way in to the field page K00, and where a field owner adds their
 * field once. K00 has no list board of its own, so this follows the DS2 controls.
 */
export function FieldsPage() {
  const navigate = useNavigate()
  const q = useQuery({ queryKey: ['fields'], queryFn: () => get<MyField[]>('/fields') })
  const [name, setName] = useState('')
  const [location, setLocation] = useState('')
  const [error, setError] = useState<string | null>(null)

  async function create(e: FormEvent) {
    e.preventDefault()
    setError(null)
    try {
      const made = await post<FieldView>('/fields', { name: name.trim(), location: location.trim() || null })
      navigate(`/fields/${made.id}`)
    } catch (err) {
      setError(err instanceof ApiError || err instanceof NetworkError ? err.message : 'The field was not added. Try again.')
    }
  }

  return (
    <main data-testid="fields-page" className="mx-auto w-full max-w-[720px] px-4 pb-16 pt-8 md:px-6 md:pt-10">
      <h1 className="m-0 text-[30px] font-bold">Your fields</h1>
      <p className="mb-0 mt-2 text-[15px] text-muted">
        A field keeps its map, rules, waiver link and staff from one event to the next.
      </p>

      {q.isError && <Note tone="error" className="mt-6">Your fields did not load. Try again.</Note>}
      {q.data && q.data.length > 0 && (
        <ul className="mt-6 list-none space-y-3 p-0">
          {q.data.map((f) => (
            <li key={f.id}>
              <Link to={`/fields/${f.id}`} className="block rounded-[12px] border border-line bg-panel px-5 py-4 text-fg no-underline hover:bg-raised">
                <div className="text-[17px] font-semibold">{f.name}</div>
                <div className="text-[14px] text-muted">{[f.location, f.role === 'owner' ? 'Owner' : 'Staff'].filter(Boolean).join(' · ')}</div>
              </Link>
            </li>
          ))}
        </ul>
      )}

      <Card className="mt-6 p-5">
        <h2 className="m-0 mb-4 text-[18px] font-bold">Add a field</h2>
        <form onSubmit={create} className="space-y-4">
          <Field label="Field name" htmlFor="field-name" required>
            <Input id="field-name" value={name} maxLength={200} onChange={(e) => setName(e.target.value)} placeholder="Cedar Hill Airsoft" />
          </Field>
          <Field label="Where it is" htmlFor="field-location">
            <Input id="field-location" value={location} maxLength={200} onChange={(e) => setLocation(e.target.value)} placeholder="Bastrop, TX" />
          </Field>
          {error && <Note tone="error">{error}</Note>}
          <Button type="submit" disabled={!name.trim()}>Add the field</Button>
        </form>
      </Card>
    </main>
  )
}
