import { getCsrfToken } from './authApi'

type HiddenReviewSummary = { id: number; topicName: string; title: string; hiddenAt: string; reason: string | null }
export type HiddenReviewPage = { items: HiddenReviewSummary[]; page: number; totalPages: number }
export type HiddenReviewDetail = HiddenReviewSummary & { body: string; rating: number; canRestore: boolean }

async function read<T>(path: string, signal: AbortSignal): Promise<T | null> {
  const response = await fetch('/api/admin/reviews' + path, { signal, cache: 'no-store' })
  if (response.status === 404) return null
  if (!response.ok) throw new Error('非公開レビューを読み込めませんでした。')
  return await response.json() as T
}

export const getHiddenReviews = (page: number, signal: AbortSignal) =>
  read<HiddenReviewPage>(`?page=${page}`, signal)
export const getHiddenReview = (id: string, signal: AbortSignal) =>
  read<HiddenReviewDetail>(`/${encodeURIComponent(id)}`, signal)

async function change(id: number, action: 'hide' | 'restore', input: object): Promise<void> {
  const token = await getCsrfToken()
  const response = await fetch(`/api/admin/reviews/${id}/${action}`, {
    method: 'POST', cache: 'no-store',
    headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': token },
    body: JSON.stringify(input),
  })
  if (response.ok) return
  if (response.status === 409 || response.status === 404)
    throw new Error('レビューまたはお題の状態が変わりました。再読み込みしてください。')
  if (response.status === 401 || response.status === 403)
    throw new Error('操作するには管理者としてログインしてください。')
  throw new Error('公開状態を変更できませんでした。時間をおいて再度お試しください。')
}

export const hideReview = (id: number, reason: string, expectedUpdatedAt: string | null) =>
  change(id, 'hide', { reason, expectedUpdatedAt })
export const restoreReview = (id: number, expectedHiddenAt: string) =>
  change(id, 'restore', { expectedHiddenAt })
