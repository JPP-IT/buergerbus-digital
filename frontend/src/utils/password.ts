// The same minimum as in PasswordRules.cs. The server also rejects passwords that are easy to guess.
export const MIN_PASSWORD_LENGTH = 8

export const passwordTooShort = `Das Passwort muss mindestens ${MIN_PASSWORD_LENGTH} Zeichen lang sein.`

export function isPasswordLongEnough(password: string): boolean {
  return password.length >= MIN_PASSWORD_LENGTH
}
