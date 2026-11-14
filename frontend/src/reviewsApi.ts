import { getCsrfToken } from './authApi'

export type ReviewFields = 'Rating' | 'Title' | 'Body' | 'Review'
export type ReviewInput = { rating: number; title: string; body: string }
export type HelpfulVote = { helpfulCount: number; hasVoted: boolean }
export type HelpfulReview = HelpfulVote & { canVote: boolean }
export type ReviewDetail = ReviewInput & HelpfulReview & {
  id: number; topicId: number; topicName: string; imageUrl: string; tags: string[]
  authorId: string | null; authorName: string; createdAt: string; updatedAt: string | null
}

export type ReviewSummary = ReviewInput & HelpfulReview & { id: number; authorId: string | null; authorName: string; createdAt: string }
export type ReviewPage = { items: ReviewSummary[]; page: number; pageSize: number; totalCount: number }
export type ReviewSort = 'newest' | 'popular'

/** 公開中のお題のレビューを指定順・6件ずつ取得する。既定は新着順。 */
export async function getTopicReviews(topicId: string, page: number, signal: AbortSignal, sort: ReviewSort = 'newest'): Promise<ReviewPage | null> {
  const response = await fetch(`/api/topics/${encodeURIComponent(topicId)}/reviews?page=${page}${sort === 'popular' ? '&sort=popular' : ''}`, { signal, credentials: 'same-origin', cache: 'no-store' })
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

async function readReviewError(response: Response): Promise<ReviewApiError> {
  const problem = await response.json().catch(() => null) as { errors?: Record<string, string[]> } | null
  const errors: Partial<Record<ReviewFields, string>> = {}
  for (const field of ['Rating', 'Title', 'Body', 'Review'] as const) {
    const entry = Object.entries(problem?.errors ?? {}).find(([key]) => key.toLowerCase() === field.toLowerCase())
    if (entry?.[1]?.[0]) errors[field] = entry[1][0]
  }
  return new ReviewApiError(response.status, errors)
}

/** 投稿区分とCSRFトークンを付けて投稿する。アカウント投稿をログイン切れでゲストへ切り替えない。 */
export async function createReview(topicId: number, input: ReviewInput, isGuest = false): Promise<number> {
  const token = await getCsrfToken()
  const response = await fetch(`/api/topics/${topicId}/reviews`, {
    method: 'POST', credentials: 'same-origin',
    headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': token }, body: JSON.stringify(isGuest ? { ...input, isGuest: true } : input),
  })
  if (!response.ok) throw await readReviewError(response)
  return ((await response.json()) as { id: number }).id
}

export type MyReview = { id: number; isHidden: boolean }

export async function getMyReview(topicId: number, signal?: AbortSignal): Promise<MyReview | null> {
  const response = await fetch(`/api/topics/${topicId}/reviews/mine`, { credentials: 'same-origin', cache: 'no-store', signal })
  if (response.status === 404) return null
  if (!response.ok) throw new ReviewApiError(response.status)
  return (await response.json()) as MyReview
}

export async function getMyReviewId(topicId: number, signal?: AbortSignal): Promise<number | null> {
  const review = await getMyReview(topicId, signal)
  return review && !review.isHidden ? review.id : null
}

/** 本人のレビューを更新する。編集開始時の更新日時も送り、古い内容の上書きを防ぐ。 */
export async function updateReview(id: number, input: ReviewInput, expectedUpdatedAt: string | null): Promise<void> {
  const token = await getCsrfToken()
  const response = await fetch(`/api/reviews/${id}`, {
    method: 'PUT', credentials: 'same-origin',
    headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': token },
    body: JSON.stringify({ ...input, expectedUpdatedAt }),
  })
  if (!response.ok) throw await readReviewError(response)
}

/** 本人のレビューを削除する。確認時の更新日時を照合し、古い画面からの削除を防ぐ。 */
export async function deleteReview(id: number, expectedUpdatedAt: string | null): Promise<void> {
  const token = await getCsrfToken()
  const response = await fetch(`/api/reviews/${id}`, {
    method: 'DELETE', credentials: 'same-origin',
    headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': token },
    body: JSON.stringify({ expectedUpdatedAt }),
  })
  if (!response.ok) throw await readReviewError(response)
}

export async function getReview(id: string, signal: AbortSignal): Promise<ReviewDetail | null> {
  const response = await fetch(`/api/reviews/${encodeURIComponent(id)}`, { signal, credentials: 'same-origin', cache: 'no-store' })
  if (response.status === 404) return null
  if (!response.ok) throw new ReviewApiError(response.status)
  return response.json() as Promise<ReviewDetail>
}

/** 再送でも状態が反転しないよう、希望する投票状態をPUT/DELETEで明示して保存する。 */
export async function setHelpfulVote(id: number, hasVoted: boolean): Promise<HelpfulVote> {
  const token = await getCsrfToken()
  const response = await fetch(`/api/reviews/${id}/helpful`, {
    method: hasVoted ? 'PUT' : 'DELETE', credentials: 'same-origin', cache: 'no-store',
    headers: { 'X-CSRF-TOKEN': token },
  })
  if (!response.ok) throw new ReviewApiError(response.status)
  return response.json() as Promise<HelpfulVote>
}
