import { isNetworkError, NETWORK_ERROR_MESSAGE, readErrorMessage, SERVER_ERROR_HINT, withNetworkErrorMessage } from './errorMessage.ts'

function assertEqual(actual: unknown, expected: unknown, label: string) {
  if (actual !== expected) {
    throw new Error(`${label}: expected ${String(expected)}, received ${String(actual)}`)
  }
}

function response(status: number, body: string, contentType: string) {
  return new Response(body, { status, headers: { 'Content-Type': contentType } })
}

const fallback = 'Die Fahrt konnte nicht gespeichert werden.'

// F20: what the API says about a wrong input reaches the user as it is.
assertEqual(
  await readErrorMessage(response(400, 'Bitte gib eine Abfahrtszeit an.', 'text/plain; charset=utf-8'), fallback),
  'Bitte gib eine Abfahrtszeit an.',
  'plain text',
)
assertEqual(
  await readErrorMessage(response(400, '"Das Fahrzeug ist stillgelegt."', 'application/json'), fallback),
  'Das Fahrzeug ist stillgelegt.',
  'a JSON string loses its quotes',
)
assertEqual(
  await readErrorMessage(response(409, JSON.stringify({ title: 'Conflict', detail: 'Mögliche Überschneidung' }), 'application/problem+json'), fallback),
  'Mögliche Überschneidung',
  'problem details give their detail',
)

// F20: what only a developer understands does not.
assertEqual(
  await readErrorMessage(response(400, JSON.stringify({ type: 'https://tools.ietf.org/html/rfc9110#section-15.5.1', title: 'Bad Request', status: 400 }), 'application/problem+json'), fallback),
  fallback,
  'problem details without a detail',
)
assertEqual(
  await readErrorMessage(response(404, '<html><body><h1>404 Not Found</h1></body></html>', 'text/html'), fallback),
  fallback,
  'the HTML page of a proxy',
)
assertEqual(await readErrorMessage(response(400, '', 'text/plain'), fallback), fallback, 'an empty answer')
assertEqual(await readErrorMessage(response(400, '""', 'application/json'), fallback), fallback, 'an empty JSON string')

// F20: an error of the server may go away by itself: the message says to try again later.
assertEqual(
  await readErrorMessage(response(500, '', 'text/plain'), fallback),
  `${fallback} ${SERVER_ERROR_HINT}`,
  'an error of the server without text',
)
assertEqual(
  await readErrorMessage(response(502, 'upstream connect error or disconnect/reset before headers', 'text/plain'), fallback),
  `${fallback} ${SERVER_ERROR_HINT}`,
  'the plain text of a proxy is left out',
)
assertEqual(
  await readErrorMessage(response(503, '<html><body>Service Unavailable</body></html>', 'text/html'), fallback),
  `${fallback} ${SERVER_ERROR_HINT}`,
  'the HTML page of a proxy in front of a stopped server',
)
assertEqual(
  await readErrorMessage(response(500, JSON.stringify({ title: 'Error', detail: 'Die Einladung konnte nicht erzeugt werden. Das Konto wurde nicht angelegt.' }), 'application/problem+json'), fallback),
  `Die Einladung konnte nicht erzeugt werden. Das Konto wurde nicht angelegt. ${SERVER_ERROR_HINT}`,
  'the detail the API gives for an error of its own stays',
)
assertEqual(
  await readErrorMessage(response(500, JSON.stringify({ title: 'An error occurred while processing your request.', status: 500, traceId: '00-1-2-00' }), 'application/problem+json'), fallback),
  `${fallback} ${SERVER_ERROR_HINT}`,
  'the answer of the API to an unexpected error, which names no reason',
)

// F20: without a connection the user reads a sentence instead of the text of the browser.
for (const text of ['Failed to fetch', 'NetworkError when attempting to fetch resource.', 'Load failed']) {
  assertEqual(isNetworkError(new TypeError(text)), true, `network error: ${text}`)
  const error = await withNetworkErrorMessage(Promise.reject(new TypeError(text))).catch((caught: unknown) => caught)
  assertEqual(error instanceof Error && error.message, NETWORK_ERROR_MESSAGE, `message for: ${text}`)
  assertEqual(error instanceof Error && error.cause instanceof TypeError, true, `cause kept for: ${text}`)
}

// A request cancelled on purpose and any other error stay as they are.
const abort = new DOMException('The operation was aborted.', 'AbortError')
assertEqual(isNetworkError(abort), false, 'an abort is no network error')
assertEqual(await withNetworkErrorMessage(Promise.reject(abort)).catch((caught: unknown) => caught), abort, 'an abort stays')
const other = new Error('Die Fahrt konnte nicht gespeichert werden.')
assertEqual(await withNetworkErrorMessage(Promise.reject(other)).catch((caught: unknown) => caught), other, 'another error stays')
const ok = response(200, '{}', 'application/json')
assertEqual(await withNetworkErrorMessage(Promise.resolve(ok)), ok, 'an answer passes through')
