import { useCallback, useEffect, useState } from 'react'
import { useBlocker } from 'react-router'

const DRAFT_PREFIX = 'blufor_draft:'

function draftStore(): Storage | null {
  try {
    return window.localStorage
  } catch {
    return null
  }
}

/**
 * A draft kept on this device (X01: "Your text is kept on this device, even if the tab closes").
 * Returns the saved draft (if any) once, and a setter that writes or clears it.
 */
export function useDraft(key: string): [string | null, (value: string | null) => void] {
  const [initial] = useState(() => draftStore()?.getItem(DRAFT_PREFIX + key) ?? null)
  const save = useCallback(
    (value: string | null) => {
      const s = draftStore()
      if (!s) return
      if (value === null) s.removeItem(DRAFT_PREFIX + key)
      else s.setItem(DRAFT_PREFIX + key, value)
    },
    [key],
  )
  return [initial, save]
}

/**
 * The unsaved-changes guard (X01). While `dirty`, leaving inside the app asks first ("Leave without
 * saving?"), and closing or reloading the tab gets the browser's own prompt.
 */
export function useUnsavedChanges(dirty: boolean) {
  const blocker = useBlocker(({ currentLocation, nextLocation }) => dirty && currentLocation.pathname !== nextLocation.pathname)

  useEffect(() => {
    if (!dirty) return
    const onBeforeUnload = (e: BeforeUnloadEvent) => {
      e.preventDefault()
      e.returnValue = ''
    }
    window.addEventListener('beforeunload', onBeforeUnload)
    return () => window.removeEventListener('beforeunload', onBeforeUnload)
  }, [dirty])

  return blocker
}

