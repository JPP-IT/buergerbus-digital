// The API answers with a JSON string or with problem details; neither should reach the user as raw JSON.
export async function readErrorMessage(response: Response, fallback: string): Promise<string> {
  const text = await response.text()

  try {
    const body: unknown = JSON.parse(text)
    if (typeof body === 'string') {
      return body || fallback
    }
    if (body && typeof body === 'object' && 'detail' in body && typeof body.detail === 'string') {
      return body.detail
    }
    return fallback
  } catch {
    return text || fallback
  }
}
