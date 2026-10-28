import { getCsrfToken } from './authApi'

export type Profile = { displayName: string; biography: string | null }
export type ProfileErrors = Partial<Record<'displayName' | 'biography', string>>

export class ProfileApiError extends Error {
  status: number
  fieldErrors: ProfileErrors
  constructor(status: number, fieldErrors: ProfileErrors = {}) {
    super(`プロフィールの通信に失敗しました: HTTP ${status}`)
    this.status = status
    this.fieldErrors = fieldErrors
  }
}

async function readProfile(response: Response): Promise<Profile> {
  if (!response.ok) {
    const body = await response.json().catch(() => null) as { errors?: Record<string, string[]> } | null
    const errors: ProfileErrors = {}
    for (const field of ['displayName', 'biography'] as const) {
      const entry = Object.entries(body?.errors ?? {}).find(([key]) => key.toLowerCase() === field.toLowerCase())
      if (entry?.[1]?.[0]) errors[field] = entry[1][0]
    }
    throw new ProfileApiError(response.status, errors)
  }
  return response.json() as Promise<Profile>
}

export async function getProfile(signal: AbortSignal): Promise<Profile> {
  return readProfile(await fetch('/api/mypage/profile', { signal, credentials: 'same-origin', cache: 'no-store' }))
}

/** 本人のCookieとCSRFトークンを使い、公開プロフィールの2項目だけを保存する。 */
export async function saveProfile(profile: Profile): Promise<Profile> {
  const token = await getCsrfToken()
  return readProfile(await fetch('/api/mypage/profile', {
    method: 'PUT', credentials: 'same-origin', cache: 'no-store',
    headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': token }, body: JSON.stringify(profile),
  }))
}
