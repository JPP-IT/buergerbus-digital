/**
 * autoComplete of all fields about a person or an address, so that no browser or device offers its own data there
 * (F03). Only signing in keeps it.
 *
 * Chrome, Edge, Firefox and Safari ignore "off" for addresses. Chrome and Edge leave a field alone when they do
 * not know the value. They remember what was typed before by the id or name of a field, so these fields have
 * neither of them: the label encloses the field instead.
 */
export const NO_AUTOFILL = 'none'
