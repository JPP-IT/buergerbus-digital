// Messages a user can act on without knowing anything about the technology behind them (F20).
export const NETWORK_ERROR_MESSAGE = 'Keine Verbindung zum Server. Bitte prüfe die Internetverbindung und versuche es noch einmal.'
export const SERVER_ERROR_HINT = 'Bitte versuche es in ein paar Minuten noch einmal.'

// The API answers with plain text, a JSON string or problem details. Everything else, such as the
// HTML error page of a proxy or a raw problem details object, must not reach the user. An error on
// the side of the server may go away by itself, so its message says to try again later; plain text
// then comes from a proxy rather than from the API and is left out.
export async function readErrorMessage(response: Response, fallback: string): Promise<string> {
  const isServerError = response.status >= 500
  const text = await response.text()
  let message: string | null = null

  try {
    const body: unknown = JSON.parse(text)
    if (typeof body === 'string') {
      message = body || null
    } else if (body && typeof body === 'object' && 'detail' in body && typeof body.detail === 'string') {
      message = body.detail || null
    }
  } catch {
    const isPlainText = response.headers.get('Content-Type')?.startsWith('text/plain')
    if (isPlainText && text && !isServerError) {
      message = text
    }
  }

  return isServerError ? `${message ?? fallback} ${SERVER_ERROR_HINT}` : message ?? fallback
}

// fetch rejects with a TypeError when a request does not reach the server at all, with a text such as
// "Failed to fetch" (Chrome), "NetworkError when attempting to fetch resource." (Firefox) or
// "Load failed" (Safari). A request that was cancelled on purpose is an AbortError and no TypeError.
export function isNetworkError(error: unknown): boolean {
  return error instanceof TypeError
}

// A request whose failure the user sees as a sentence in plain words instead of the text of the browser.
export async function withNetworkErrorMessage<T>(request: Promise<T>): Promise<T> {
  try {
    return await request
  } catch (error) {
    throw isNetworkError(error) ? new Error(NETWORK_ERROR_MESSAGE, { cause: error }) : error
  }
}
