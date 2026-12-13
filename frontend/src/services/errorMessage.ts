// The API answers with plain text, a JSON string or problem details. Everything else, such as the
// HTML error page of a proxy, must not reach the user.
export async function readErrorMessage(response: Response, fallback: string): Promise<string> {
  const text = await response.text()

  try {
    const body: unknown = JSON.parse(text)
    if (typeof body === 'string') {
      return body || fallback
    }
    if (body && typeof body === 'object' && 'detail' in body && typeof body.detail === 'string') {
      return body.detail || fallback
    }
    return fallback
  } catch {
    const isPlainText = response.headers.get('Content-Type')?.startsWith('text/plain')
    return (isPlainText && text) || fallback
  }
}
