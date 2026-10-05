export type CurrentUser = {
  id: string
  displayName: string
  email: string
  isAdmin: boolean
}

export async function getCsrfToken(): Promise<string> {
  const response = await fetch('/api/auth/csrf', { credentials: 'same-origin', cache: 'no-store' })
  if (!response.ok) throw new Error('CSRF token request failed')
  const body = (await response.json()) as { token: string }
  return body.token
}

/** Cookieはブラウザーに管理させ、再読み込み後も現在のログイン状態を取得する。 */
export async function getCurrentUser(signal: AbortSignal): Promise<CurrentUser | null> {
  const response = await fetch('/api/auth/me', { credentials: 'same-origin', cache: 'no-store', signal })
  if (response.status === 401) return null
  if (!response.ok) throw new Error('Current user request failed')
  return (await response.json()) as CurrentUser
}

/** 偽装送信対策トークンを取得してからCookieログインする。 */
export async function login(email: string, password: string): Promise<CurrentUser> {
  const token = await getCsrfToken()
  const response = await fetch('/api/auth/login', {
    method: 'POST',
    credentials: 'same-origin',
    headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': token },
    body: JSON.stringify({ email, password }),
  })
  if (response.status === 401) {
    const body = await response.json() as { code?: string } | null
    throw new Error(body?.code === 'EMAIL_UNCONFIRMED' ? 'EMAIL_UNCONFIRMED' : 'INVALID_CREDENTIALS')
  }
  if (!response.ok) throw new Error('Login request failed')
  return (await response.json()) as CurrentUser
}

/** ログアウト時はログイン後のユーザーに紐づくトークンを取り直す。 */
export async function logout(): Promise<void> {
  const token = await getCsrfToken()
  const response = await fetch('/api/auth/logout', {
    method: 'POST', credentials: 'same-origin', headers: { 'X-CSRF-TOKEN': token },
  })
  if (!response.ok) throw new Error('Logout request failed')
}
