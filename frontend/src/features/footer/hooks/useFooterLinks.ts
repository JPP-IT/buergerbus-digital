import { useEffect, useState } from 'react'
import type { PublicFooterLink, PublicFooterResponse } from '../types'

/** Without an answer there are simply no links; the page around them works all the same. */
export function useFooterLinks(load: () => Promise<PublicFooterResponse>, isMenuOpen = true) {
  const [links, setLinks] = useState<PublicFooterLink[]>([])

  useEffect(() => {
    let isMounted = true

    load().then((response) => {
      if (isMounted) setLinks(response.links ?? [])
    }).catch(() => undefined)

    return () => {
      isMounted = false
    }
  }, [load, isMenuOpen])

  return links
}
