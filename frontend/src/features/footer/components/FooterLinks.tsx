import { Link } from 'react-router-dom'
import type { PublicFooterLink } from '../types'

// At least 44 x 44 px, so that a link can be tapped on a phone.
const linkClassName = 'inline-flex min-h-11 min-w-11 items-center justify-center rounded-xl bg-white px-2 font-medium text-[#0053a0] transition hover:text-[#003d73] hover:underline'

const newTab = { target: '_blank', rel: 'noopener noreferrer' }

type FooterLinksProps = {
  links: PublicFooterLink[]
  className: string
  alwaysInNewTab?: boolean
}

function FooterLinks({ links, className, alwaysInNewTab = false }: FooterLinksProps) {
  if (links.length === 0) {
    return null
  }

  return (
    <footer className={`${className} flex flex-wrap items-center justify-center gap-x-2 text-sm text-slate-500`}>
      {links
        .slice()
        .sort((left, right) => left.sortOrder - right.sortOrder)
        .map((link) => (
          link.isExternal ? (
            <a
              key={`${link.label}-${link.url}`}
              href={link.url}
              {...(alwaysInNewTab || link.openInNewTab ? newTab : {})}
              className={linkClassName}
            >
              {link.label}
            </a>
          ) : (
            <Link
              key={`${link.label}-${link.url}`}
              to={link.url}
              {...(alwaysInNewTab ? newTab : {})}
              className={linkClassName}
            >
              {link.label}
            </Link>
          )
        ))}
    </footer>
  )
}

export default FooterLinks
