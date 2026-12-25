import { getPublicFooter } from '../api/footerApi'
import { useFooterLinks } from '../hooks/useFooterLinks'
import FooterLinks from './FooterLinks'

type LoginFooterProps = {
  // For a page with a one-time link in its address: it stays open, and no other page learns the address.
  alwaysInNewTab?: boolean
}

function LoginFooter({ alwaysInNewTab }: LoginFooterProps) {
  return <FooterLinks links={useFooterLinks(getPublicFooter)} className="mt-6" alwaysInNewTab={alwaysInNewTab} />
}

export default LoginFooter
