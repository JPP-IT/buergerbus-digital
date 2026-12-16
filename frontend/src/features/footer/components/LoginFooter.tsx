import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { getPublicFooter } from '../api/footerApi'
import type { PublicFooterLink } from '../types'

// At least 44 x 44 px, so that a link can be tapped on a phone.
const linkClassName = 'inline-flex min-h-11 min-w-11 items-center justify-center rounded-xl bg-white px-2 font-medium text-[#0053a0] transition hover:text-[#003d73] hover:underline'

function LoginFooter() {
  const [links, setLinks] = useState<PublicFooterLink[]>([])

  useEffect(() => {
    let isMounted = true

    void (async () => {
      try {
        const response = await getPublicFooter()
        if (isMounted) {
          setLinks(response.links ?? [])
        }
      } catch {
        if (isMounted) {
          setLinks([])
        }
      }
    })()

    return () => {
      isMounted = false
    }
  }, [])

  if (links.length === 0) {
    return null
  }

  return (
    <footer className="mt-6 flex flex-wrap items-center justify-center gap-x-2 text-sm text-slate-500">
      {links
        .slice()
        .sort((left, right) => left.sortOrder - right.sortOrder)
        .map((link) => (
          link.isExternal ? (
            <a
              key={`${link.label}-${link.url}`}
              href={link.url}
              target={link.openInNewTab ? '_blank' : undefined}
              rel={link.openInNewTab ? 'noopener noreferrer' : undefined}
              className={linkClassName}
            >
              {link.label}
            </a>
          ) : (
            <Link
              key={`${link.label}-${link.url}`}
              to={link.url}
              className={linkClassName}
            >
              {link.label}
            </Link>
          )
        ))}
    </footer>
  )
}

export default LoginFooter