import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, expect, it, vi } from 'vitest'
import App from './App'

const hiddenAt = '2026-11-10T00:00:00Z'
const review = {
  id: 42, topicId: 1, topicName: '二度寝', title: 'あと5分', body: 'レビュー本文',
  rating: 4, imageUrl: '/image', tags: [], authorName: '投稿者', createdAt: hiddenAt,
  updatedAt: null, helpfulCount: 2, hasVoted: false, canVote: false,
}
const reason = '管理者が確認する理由'
const hiddenReview = { ...review, hiddenAt, reason, canRestore: true }
const response = (body: unknown, status = 200) => ({ ok: status < 400, status, json: async () => body }) as Response
afterEach(() => { vi.unstubAllGlobals(); vi.restoreAllMocks() })

function setup(path: string, isAdmin: boolean) {
  window.history.replaceState({}, '', path)
  const fetchMock = vi.fn<(url: string, init?: RequestInit) => Promise<Response>>(async url => {
    if (url === '/api/auth/me') return response({ id: 'member', displayName: '利用者', isAdmin })
    if (url === '/api/auth/csrf') return response({ token: 'csrf' })
    if (url === '/api/reviews/42') return response(review)
    if (url === '/api/topics/1') return response({
      id: 1, name: review.topicName, tags: [], imageUrl: '/image', averageRating: 4, reviewCount: 1,
    })
    if (url === '/api/topics/1/reviews/mine') return isAdmin ? response(null, 404) : response({ id: 42, isHidden: true })
    if (url === '/api/admin/reviews?page=1') return response({ items: [hiddenReview], page: 1, totalPages: 1 })
    if (url === '/api/admin/reviews/42') return response(hiddenReview)
    if (url.endsWith('/hide') || url.endsWith('/restore')) return response(null, 204)
    throw new Error('Unexpected request: ' + url)
  })
  vi.stubGlobal('fetch', fetchMock)
  render(<App />)
  return fetchMock
}

it('管理者は公開詳細で理由を入力し、非公開一覧から本文を確認して同じURLに戻せる', async () => {
  const api = setup('/reviews/42', true)
  vi.spyOn(window, 'confirm').mockReturnValue(true)
  await userEvent.click(await screen.findByRole('button', { name: 'レビューを非公開にする' }))
  expect(screen.getByRole('button', { name: '非公開にする' })).toBeDisabled()
  await userEvent.type(screen.getByLabelText('非公開にする理由（管理者のみ表示）'), reason)
  await userEvent.click(screen.getByRole('button', { name: '非公開にする' }))
  await screen.findByRole('heading', { name: '非公開レビューの確認' })
  await screen.findByRole('heading', { name: '非公開にした理由' })
  expect(await screen.findByText(reason)).toBeInTheDocument()
  expect(api).toHaveBeenCalledWith('/api/admin/reviews/42/hide', expect.objectContaining({
    body: JSON.stringify({ reason, expectedUpdatedAt: null }),
  }))
  await userEvent.click(screen.getByRole('link', { name: /非公開レビュー一覧へ/ }))
  await userEvent.click(await screen.findByRole('link', { name: review.title }))
  expect(await screen.findByText(review.body)).toBeInTheDocument()
  await userEvent.click(screen.getByRole('button', { name: '公開に戻す' }))
  expect(await screen.findByText('レビューを公開に戻しました。')).toBeInTheDocument()
  expect(window.location.pathname).toBe('/reviews/42')
  expect(api).toHaveBeenCalledWith('/api/admin/reviews/42/restore', expect.objectContaining({
    body: JSON.stringify({ expectedHiddenAt: hiddenAt }),
  }))
})

it('非公開レビューの投稿者は直接URLを開いても再投稿できない', async () => {
  setup('/topics/1/reviews/new', false)
  expect(await screen.findByText('このお題への投稿は非公開になっています。同じお題への再投稿はできません。')).toBeInTheDocument()
  expect(screen.queryByRole('button', { name: 'レビューを投稿する' })).not.toBeInTheDocument()
  expect(screen.queryByRole('link', { name: 'レビューを編集する' })).not.toBeInTheDocument()
})
