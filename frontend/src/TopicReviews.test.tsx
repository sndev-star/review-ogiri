import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import App from './App'

const topic = { id: 1, name: '二度寝', imageUrl: '/api/topics/1/image', tags: [], createdAt: '2026-10-06T00:00:00Z', averageRating: 3.5, reviewCount: 7 }
const review = { id: 42, authorName: 'ねぼすけ', rating: 4, title: 'あと5分', body: '長い本文です。'.repeat(30), createdAt: '2026-10-06T00:00:00Z', helpfulCount: 0, hasVoted: false, canVote: false }
const response = (body: unknown, status = 200) => ({ ok: status === 200, status, json: async () => body }) as Response

beforeEach(() => window.history.replaceState({}, '', '/topics/1'))
afterEach(() => vi.unstubAllGlobals())

function mockApi(read: (url: string) => Response | Promise<Response>) {
  const api = vi.fn(async (url: string) => {
    if (url === '/api/auth/me') return response(null, 401)
    if (url === '/api/topics/1') return response(topic)
    return read(url)
  })
  vi.stubGlobal('fetch', api)
  return api
}

it('投稿済みレビューと集計を表示し、長い本文を展開してページを切り替える', async () => {
  const api = mockApi(url => response({ items: [{ ...review, id: url.endsWith('=2') ? 43 : 42, title: url.endsWith('=2') ? '次のレビュー' : review.title }], page: url.endsWith('=2') ? 2 : 1, pageSize: 6, totalCount: 7 }))
  render(<App />)
  expect(await screen.findByRole('heading', { name: 'あと5分' })).toBeInTheDocument()
  expect(screen.getByLabelText('平均評価 3.5 / 5、7件のレビュー')).toBeInTheDocument()
  expect(screen.getByText('ねぼすけ')).toBeInTheDocument()
  expect(screen.getByLabelText('評価 4点 / 5点')).toBeInTheDocument()
  expect(screen.getByRole('link', { name: 'あと5分' })).toHaveAttribute('href', '/reviews/42')
  const expand = screen.getByRole('button', { name: /もっと見る/ })
  expect(expand).toHaveAttribute('aria-expanded', 'false')
  await userEvent.click(expand)
  expect(screen.getByRole('button', { name: /閉じる/ })).toHaveAttribute('aria-expanded', 'true')
  expect(screen.getByText(review.body)).not.toHaveClass('is-collapsed')
  await userEvent.click(screen.getByRole('link', { name: '次へ →' }))
  expect(await screen.findByRole('heading', { name: '次のレビュー' })).toBeInTheDocument()
  expect(screen.queryByRole('heading', { name: 'あと5分' })).not.toBeInTheDocument()
  expect(window.location.search).toBe('?page=2')
  expect(api).toHaveBeenCalledWith('/api/topics/1/reviews?page=2', expect.anything())
})

it('一覧の通信失敗から再取得でき、お題と投稿導線を表示し続ける', async () => {
  let attempts = 0
  mockApi(() => ++attempts === 1 ? response(null, 500) : response({ items: [], page: 1, pageSize: 6, totalCount: 0 }))
  render(<App />)
  expect(await screen.findByRole('alert')).toHaveTextContent('レビューを読み込めませんでした。')
  expect(screen.getByRole('link', { name: /二度寝.*レビューする/ })).toHaveAttribute('href', '/login')
  await userEvent.click(screen.getByRole('button', { name: '再読み込み' }))
  expect(await screen.findByText('まだレビューがありません。')).toBeInTheDocument()
})

it('範囲外のページは最初のページへ戻れる', async () => {
  window.history.replaceState({}, '', '/topics/1?page=9')
  const api = mockApi(url => response({ items: [], page: Number(url.split('=').at(-1)), pageSize: 6, totalCount: 7 }))
  render(<App />)
  await userEvent.click(await screen.findByRole('link', { name: '最初のページへ戻る' }))
  await waitFor(() => expect(api).toHaveBeenCalledWith('/api/topics/1/reviews?page=1', expect.anything()))
})

it('不正なURL値は1ページ目を取得する', async () => {
  window.history.replaceState({}, '', '/topics/1?page=invalid')
  const api = mockApi(() => response({ items: [], page: 1, pageSize: 6, totalCount: 0 }))
  render(<App />)
  await screen.findByText('まだレビューがありません。')
  expect(api).toHaveBeenCalledWith('/api/topics/1/reviews?page=1', expect.anything())
})
