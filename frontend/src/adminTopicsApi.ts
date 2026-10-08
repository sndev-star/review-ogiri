import { getCsrfToken } from './authApi'

export type TopicFields = 'Name' | 'Image' | 'Tags' | 'ExpectedVersion'
export type EditableTopic = { id: number; name: string; imageUrl: string; tags: string[]; version: string; isPublished: boolean }
export type AdminTopicPage = { items: (EditableTopic & { createdAt: string; reviewCount: number })[]; page: number; pageSize: number; totalCount: number }

/** 確認時の版とCSRFトークンを送り、画像やレビューを保持したまま論理削除する。 */
export async function deleteTopic(topic: Pick<EditableTopic, 'id' | 'version'>): Promise<void> {
  const token = await getCsrfToken()
  const result = await fetch(`/api/admin/topics/${topic.id}`, {
    method: 'DELETE', credentials: 'same-origin',
    headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': token },
    body: JSON.stringify({ expectedVersion: topic.version }),
  })
  if (!result.ok) throw new TopicCreateError(result.status, {})
}

/** 非公開を含む管理専用一覧。公開用APIへは非公開情報を返さない。 */
export async function getAdminTopics(page: number, signal: AbortSignal): Promise<AdminTopicPage> {
  const response = await fetch(`/api/admin/topics?page=${page}`, { credentials: 'same-origin', signal })
  if (!response.ok) throw new TopicCreateError(response.status, {})
  return response.json() as Promise<AdminTopicPage>
}

/** 管理者の編集フォーム用に現在の内容と上書き防止用の版を取得する。 */
export async function getEditableTopic(id: string, signal: AbortSignal): Promise<EditableTopic | null> {
  const response = await fetch(`/api/admin/topics/${id}`, { credentials: 'same-origin', signal })
  if (response.status === 404) return null
  if (!response.ok) throw new TopicCreateError(response.status, {})
  return response.json() as Promise<EditableTopic>
}

export async function updateTopic(topic: EditableTopic, name: string, image: File | null, tags: string[], isPublished: boolean): Promise<void> {
  await saveTopic(name, image, tags, isPublished, topic)
}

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
export async function createTopic(name: string, image: File, tags: string[], isPublished: boolean): Promise<number> {
  const response = await saveTopic(name, image, tags, isPublished)
  const result = (await response.json()) as { id: number }
  return result.id
}

async function saveTopic(name: string, image: File | null, tags: string[], isPublished: boolean, topic?: EditableTopic): Promise<Response> {
  const token = await getCsrfToken()
  const form = new FormData()
  form.append('Name', name)
  form.append('IsPublished', String(isPublished))
  if (image) form.append('Image', image)
  if (topic) form.append('ExpectedVersion', topic.version)
  tags.forEach(tag => form.append('Tags', tag))

  const response = await fetch(topic ? `/api/admin/topics/${topic.id}` : '/api/admin/topics', {
    method: topic ? 'PUT' : 'POST', credentials: 'same-origin',
    headers: { 'X-CSRF-TOKEN': token }, body: form,
  })
  if (!response.ok) {
    const problem = await response.json().catch(() => null) as { errors?: Record<string, string[]> } | null
    const fieldErrors: Partial<Record<TopicFields, string>> = {}
    for (const field of ['Name', 'Image', 'Tags', 'ExpectedVersion'] as const) {
      const entry = Object.entries(problem?.errors ?? {}).find(([key]) => key.toLowerCase() === field.toLowerCase())
      if (entry?.[1]?.[0]) fieldErrors[field] = entry[1][0]
    }
    throw new TopicCreateError(response.status, fieldErrors)
  }
  return response
}
