import { getCsrfToken } from './authApi'

export type RegistrationInput = {
  displayName: string
  email: string
  password: string
  passwordConfirmation: string
  acceptedPolicies: boolean
}
export type ConfirmationResponse = { localConfirmationUrl: string | null; message: string }
export type RegistrationErrors = Partial<Record<keyof RegistrationInput | 'form', string[]>>

export class RegistrationError extends Error {
  errors: RegistrationErrors
  constructor(message: string, errors: RegistrationErrors = {}) { super(message); this.errors = errors }
}

/** 確認用トークンはPOST本文にのみ送る。URLやブラウザーの永続保存へ残さない。 */
async function post<T>(path: string, input: unknown): Promise<T> {
  const token = await getCsrfToken()
  const response = await fetch('/api/auth/' + path, {
    method: 'POST', credentials: 'same-origin', cache: 'no-store',
    headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': token },
    body: JSON.stringify(input),
  })
  if (!response.ok) {
    const body = await response.json().catch(() => null) as {
      errors?: Record<string, string[]>; message?: string
    } | null
    const errors: RegistrationErrors = {}
    // ASP.NETの入力検証はPascalCaseの項目名も返すため、画面用のキーに揃える。
    for (const [key, messages] of Object.entries(body?.errors ?? {})) {
      const field = key.charAt(0).toLowerCase() + key.slice(1)
      if (['displayName', 'email', 'password', 'passwordConfirmation', 'acceptedPolicies', 'form'].includes(field))
        errors[field as keyof RegistrationErrors] = messages
    }
    throw new RegistrationError(body?.message ?? (response.status === 429
      ? '60秒以上おいてから、もう一度お試しください。'
      : '処理できませんでした。入力内容を確認して再度お試しください。'), errors)
  }
  return await response.json() as T
}

export const register = (input: RegistrationInput) => post<ConfirmationResponse>('register', input)
export const resendConfirmation = (email: string) => post<ConfirmationResponse>('resend-confirmation', { email: email.trim() })
export const confirmEmail = (userId: string, token: string) => post<{ message: string }>('confirm-email', { userId, token })
export const requestPasswordReset = (email: string) => post<{ message: string }>('forgot-password', { email: email.trim() })
export const resetPassword = (userId: string, token: string, password: string, passwordConfirmation: string) =>
  post<{ message: string }>('reset-password', { userId, token, password, passwordConfirmation })
