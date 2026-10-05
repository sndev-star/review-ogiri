import { getCsrfToken } from './authApi'

export type TopicFields = 'Name' | 'Image' | 'Tags'

export class TopicCreateError extends Error {
  status: number
  fieldErrors: Partial<Record<TopicFields, string>>

  constructor(status: number, fieldErrors: Partial<Record<TopicFields, string>>) {
    super(`お題登録に失敗しました: HTTP ${status}`)
    this.status = status
    this.fieldErrors = fieldErrors
  }
}

/** 管理者のCookieと偽装送信対策トークンを付けて画像付きのお題を登録する。 */
export async function createTopic(name: string, image: File, tags: string[]): Promise<number> {
  const token = await getCsrfToken()
  const form = new FormData()
  form.append('Name', name)
  form.append('Image', image)
  tags.forEach(tag => form.append('Tags', tag))

  const response = await fetch('/api/admin/topics', {
    method: 'POST', credentials: 'same-origin',
    headers: { 'X-CSRF-TOKEN': token }, body: form,
  })
  if (!response.ok) {
    const problem = await response.json().catch(() => null) as { errors?: Record<string, string[]> } | null
    const fieldErrors: Partial<Record<TopicFields, string>> = {}
    for (const field of ['Name', 'Image', 'Tags'] as const) {
      const entry = Object.entries(problem?.errors ?? {}).find(([key]) => key.toLowerCase() === field.toLowerCase())
      if (entry?.[1]?.[0]) fieldErrors[field] = entry[1][0]
    }
    throw new TopicCreateError(response.status, fieldErrors)
  }
  const result = (await response.json()) as { id: number }
  return result.id
}
