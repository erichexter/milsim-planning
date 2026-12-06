import { describe, expect, it, vi, beforeEach, afterEach } from 'vitest'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ShareRow } from '@/components/ShareRow'

const URL_ = 'blufor.hexception.com/plan/join/raven-kestrel-ridge'

function setup(over: Partial<Parameters<typeof ShareRow>[0]> = {}) {
  return render(
    <ShareRow url={URL_} sideName="Raven" eventName="OP: KESTREL RIDGE" startsOn="2099-04-18" {...over} />,
  )
}

describe('ShareRow, C04 (#1004)', () => {
  beforeEach(() => { vi.restoreAllMocks() })
  afterEach(() => { vi.unstubAllGlobals() })

  it('puts the Facebook group and the group text first', () => {
    /* Hex, 2026-12-05: those two are the channels a leader actually uses. The board orders
     * them first and the order is the point, so it is asserted. */
    setup()
    const buttons = screen.getAllByRole('button').map((b) => b.textContent)
    expect(buttons[0]).toContain('Facebook group')
    expect(buttons[1]).toContain('Group text')
  })

  it('writes a post that ends with the link', () => {
    /* The link goes LAST so the preview card attaches to the end of the post, which is where
     * every platform looks for it. */
    setup()
    const post = screen.getByTestId('share-post-text') as HTMLTextAreaElement
    expect(post.value.trim().endsWith(URL_)).toBe(true)
  })

  it('writes a date a person reads, not an ISO string', () => {
    /* "We play 2026-12-12" in a Facebook post looks like a machine wrote it, and the leader is
     * the one whose name is on that post. */
    setup({ startsOn: '2099-04-18' })
    const post = (screen.getByTestId('share-post-text') as HTMLTextAreaElement).value
    expect(post).not.toContain('2099-04-18')
    expect(post).toContain('April 18')
  })

  it('leaves the date out when it cannot be read', () => {
    // The control: "drop the date whenever it is awkward" must not pass the test above.
    setup({ startsOn: 'not-a-date' })
    const post = (screen.getByTestId('share-post-text') as HTMLTextAreaElement).value
    expect(post).not.toContain('We play')
    expect(post).toContain('Raven')
  })

  it('names the side and the event in the post', () => {
    // A Facebook group sees a dozen posts a day. "We are recruiting" tells nobody which game.
    setup()
    const post = (screen.getByTestId('share-post-text') as HTMLTextAreaElement).value
    expect(post).toContain('Raven')
    expect(post).toContain('OP: KESTREL RIDGE')
  })

  it('still writes a post when the event has no name or date', () => {
    // A leader can share the link before they have filled the event in.
    setup({ eventName: null, startsOn: null })
    const post = (screen.getByTestId('share-post-text') as HTMLTextAreaElement).value
    expect(post).toContain('Raven')
    expect(post.trim().endsWith(URL_)).toBe(true)
    expect(post).not.toContain('null')
    expect(post).not.toContain('undefined')
  })

  it('copies the post to the clipboard and says so', async () => {
    const writeText = vi.fn((text: string) => Promise.resolve(text).then(() => undefined))
    vi.stubGlobal('navigator', { ...navigator, clipboard: { writeText } })

    setup()
    await userEvent.click(screen.getByTestId('share-facebook'))

    expect(writeText).toHaveBeenCalledOnce()
    expect(writeText.mock.calls[0]?.[0]).toContain(URL_)
    expect(await screen.findByText(/Paste it in your group/)).toBeInTheDocument()
  })

  it('does not claim success when the clipboard is refused', async () => {
    /* In-app browsers refuse clipboard access, and that is exactly where a leader shares from.
     * Saying "Copied" when nothing was copied is how somebody pastes an empty post. */
    const writeText = vi.fn(async () => { throw new Error('refused') })
    vi.stubGlobal('navigator', { ...navigator, clipboard: { writeText } })

    setup()
    await userEvent.click(screen.getByTestId('share-facebook'))

    expect(screen.queryByText(/Paste it in your group/)).not.toBeInTheDocument()
    expect(screen.getByTestId('share-post-text')).toBeInTheDocument()
  })

  it('uses the phone share sheet when there is one', async () => {
    const share = vi.fn((data: { text: string }) => Promise.resolve(data).then(() => undefined))
    vi.stubGlobal('navigator', { ...navigator, share })

    setup()
    await userEvent.click(screen.getByTestId('share-text'))

    expect(share).toHaveBeenCalledOnce()
    expect(share.mock.calls[0]?.[0].text).toContain(URL_)
  })

  it('does not show an error when the person closes the share sheet', async () => {
    // Closing the sheet rejects. It is not a failure and must not look like one.
    const share = vi.fn(async () => { throw new Error('AbortError') })
    vi.stubGlobal('navigator', { ...navigator, share })

    setup()
    await userEvent.click(screen.getByTestId('share-text'))

    expect(screen.queryByText(/error/i)).not.toBeInTheDocument()
  })
})
