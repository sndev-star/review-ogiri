import { getCsrfToken } from './authApi'

export type ReviewFields = 'Rating' | 'Title' | 'Body' | 'Review'
export type ReviewInput = { rating: number; title: string; body: string }
export type ReviewDetail = ReviewInput & {
  id: number; topicId: number; topicName: string; imageUrl: string; tags: string[]
  authorName: string; createdAt: string; updatedAt: string | null
}

export type ReviewSummary = ReviewInput & { id: number; authorName: string; createdAt: string }
export type ReviewPage = { items: ReviewSummary[]; page: number; pageSize: number; totalCount: number }

/** 公開中のお題のレビューを新着順・6件ずつ取得する。 */
export async function getTopicReviews(topicId: string, page: number, signal: AbortSignal): Promise<ReviewPage | null> {
  const response = await fetch(`/api/topics/${encodeURIComponent(topicId)}/reviews?page=${page}`, { signal })
  if (response.status === 404) return null
  if (!response.ok) throw new ReviewApiError(response.status)
  return response.json() as Promise<ReviewPage>
}

export class ReviewApiError extends Error {
  status: number
  fieldErrors: Partial<Record<ReviewFields, string>>
  constructor(status: number, fieldErrors: Partial<Record<ReviewFields, string>> = {}) {
    super(`レビューの通信に失敗しました: HTTP ${status}`)
    this.status = status
    this.fieldErrors = fieldErrors
  }
}

/** 本人のCookieとCSRFトークンを付けて投稿し、保存されたIDを返す。 */
export async function createReview(topicId: number, input: ReviewInput): Promise<number> {
  const token = await getCsrfToken()
  const response = await fetch(`/api/topics/${topicId}/reviews`, {
    method: 'POST', credentials: 'same-origin',
    headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': token }, body: JSON.stringify(input),
  })
  if (!response.ok) {
    const problem = await response.json().catch(() => null) as { errors?: Record<string, string[]> } | null
    const errors: Partial<Record<ReviewFields, string>> = {}
    for (const field of ['Rating', 'Title', 'Body', 'Review'] as const) {
      const entry = Object.entries(problem?.errors ?? {}).find(([key]) => key.toLowerCase() === field.toLowerCase())
      if (entry?.[1]?.[0]) errors[field] = entry[1][0]
    }
    throw new ReviewApiError(response.status, errors)
  }
  return ((await response.json()) as { id: number }).id
}

export async function getMyReviewId(topicId: number, signal?: AbortSignal): Promise<number | null> {
  const response = await fetch(`/api/topics/${topicId}/reviews/mine`, { credentials: 'same-origin', cache: 'no-store', signal })
  if (response.status === 404) return null
  if (!response.ok) throw new ReviewApiError(response.status)
  return ((await response.json()) as { id: number }).id
}

export async function getReview(id: string, signal: AbortSignal): Promise<ReviewDetail | null> {
  const response = await fetch(`/api/reviews/${encodeURIComponent(id)}`, { signal })
  if (response.status === 404) return null
  if (!response.ok) throw new ReviewApiError(response.status)
  return response.json() as Promise<ReviewDetail>
}
