import { getCsrfToken } from './authApi'

export type PasswordInput = { currentPassword: string; newPassword: string; passwordConfirmation: string }
export type PasswordErrors = Partial<Record<keyof PasswordInput, string>>

export class AccountApiError extends Error {
  status: number
  fieldErrors: PasswordErrors
  constructor(status: number, fieldErrors: PasswordErrors = {}) {
    super(`アカウントの通信に失敗しました: HTTP ${status}`)
    this.status = status
    this.fieldErrors = fieldErrors
  }
}

/** 対象のユーザーIDは送信せず、本人のCookieとCSRFトークンで操作する。 */
async function updateAccount(path: string, method: 'PUT' | 'DELETE', input?: PasswordInput): Promise<void> {
  const token = await getCsrfToken()
  const response = await fetch('/api/mypage/account' + path, {
    method, credentials: 'same-origin', cache: 'no-store',
    headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': token },
    body: input ? JSON.stringify(input) : undefined,
  })
  if (response.ok) return
  const body = await response.json().catch(() => null) as { errors?: Record<string, string[]> } | null
  const errors: PasswordErrors = {}
  for (const field of ['currentPassword', 'newPassword', 'passwordConfirmation'] as const) {
    const entry = Object.entries(body?.errors ?? {}).find(([key]) => key.toLowerCase() === field.toLowerCase())
    if (entry?.[1]?.[0]) errors[field] = entry[1][0]
  }
  throw new AccountApiError(response.status, errors)
}

export const changePassword = (input: PasswordInput) => updateAccount('/password', 'PUT', input)
export const deleteAccount = () => updateAccount('', 'DELETE')
