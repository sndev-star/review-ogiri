import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import App from './App'

const user = { id: 'self', displayName: '自分', email: 'self@example.test', isAdmin: false }
const review = { id: 42, topicId: 1, topicName: '二度寝', imageUrl: '/api/topics/1/image', rating: 4, title: 'あと5分', body: '長い本文\n'.repeat(40), createdAt: '2026-10-06T00:00:00Z', helpfulCount: 12 }
const profile = { isDeleted: false, displayName: '公開の名前', biography: 'こんにちは\nよろしくお願いします', reviews: { items: [review], page: 1, pageSize: 10, totalCount: 11 } }
const response = (body: unknown, status = 200) => ({ ok: status < 400, status, json: async () => body }) as Response

beforeEach(() => window.history.replaceState({}, '', '/users/self'))
afterEach(() => vi.unstubAllGlobals())

function mockApi(read: (url: string) => Response | Promise<Response>, currentUser: typeof user | null = null) {
  const api = vi.fn(async (url: string) => url === '/api/auth/me' ? response(currentUser, currentUser ? 200 : 401) : read(url))
  vi.stubGlobal('fetch', api)
  return api
}

it('未ログインでも公開情報・レビューと各リンクを表示し、10件単位でページを切り替える', async () => {
  const api = mockApi(url => response(url.endsWith('=2') ? { ...profile, reviews: { ...profile.reviews, page: 2, items: [{ ...review, id: 43, title: '次のレビュー' }] } } : profile))
  render(<App />)
  expect(await screen.findByRole('heading', { name: '公開の名前' })).toBeInTheDocument()
  expect(screen.getByRole('heading', { level: 1 })).toHaveClass('page-title')
  expect(screen.getByText(/こんにちは/)).toHaveTextContent('よろしくお願いします')
  expect(screen.getByText('全11件')).toBeInTheDocument()
  expect(screen.getByLabelText('評価 4点 / 5点')).toHaveTextContent('4.0')
  expect(within(screen.getByRole('article')).getByText('参考になった')).toHaveTextContent('12')
  expect(screen.getByRole('link', { name: 'あと5分' })).toHaveAttribute('href', '/reviews/42')
  expect(screen.getByRole('link', { name: '二度寝' })).toHaveAttribute('href', '/topics/1')
  expect(screen.getByRole('link', { name: '二度寝のお題画像' })).toHaveAttribute('href', '/topics/1')
  expect(screen.getByText(review.body.replace(/\n/g, ' ').trim())).toHaveClass('is-collapsed')
  expect(screen.queryByRole('link', { name: 'プロフィールを編集' })).not.toBeInTheDocument()
  expect(screen.queryByRole('button', { name: /参考になった/ })).not.toBeInTheDocument()
  await userEvent.click(screen.getByRole('link', { name: '次へ →' }))
  expect(await screen.findByRole('heading', { name: '次のレビュー' })).toBeInTheDocument()
  expect(screen.queryByRole('heading', { name: 'あと5分' })).not.toBeInTheDocument()
  expect(api).toHaveBeenCalledWith('/api/users/self?page=2', expect.anything())
})

it.each([true, false])('ログイン中は本人の場合だけ編集リンクを表示する（本人: %s）', async self => {
  mockApi(() => response(profile), { ...user, id: self ? 'self' : 'other' })
  render(<App />)
  await screen.findByRole('heading', { name: '公開の名前' })
  if (self) expect(screen.getByRole('link', { name: 'プロフィールを編集' })).toHaveAttribute('href', '/mypage/profile/edit')
  else expect(screen.queryByRole('link', { name: 'プロフィールを編集' })).not.toBeInTheDocument()
})

it('マイページから自分の公開プロフィールへ移動できる', async () => {
  window.history.replaceState({}, '', '/mypage')
  mockApi(url => response(url === '/api/mypage' ? { displayName: '自分', biography: null, reviewCount: 11 } : profile), user)
  render(<App />)
  await userEvent.click(await screen.findByRole('link', { name: '投稿したレビューを見る' }))
  expect(await screen.findByRole('heading', { name: '公開の名前' })).toBeInTheDocument()
  expect(window.location.pathname).toBe('/users/self')
})

it('通信失敗を再試行でき、自己紹介なし・投稿0件では余分な欄やページングを表示しない', async () => {
  let attempt = 0
  mockApi(() => ++attempt === 1 ? response(null, 500) : response({ ...profile, biography: null, reviews: { ...profile.reviews, items: [], totalCount: 0 } }))
  render(<App />)
  await screen.findByRole('alert')
  await userEvent.click(screen.getByRole('button', { name: '再読み込み' }))
  expect(await screen.findByText('まだレビューを投稿していません。')).toBeInTheDocument()
  expect(screen.getByText('全0件')).toBeInTheDocument()
  expect(screen.queryByText('入力されていません')).not.toBeInTheDocument()
  expect(screen.queryByRole('navigation', { name: '投稿レビュー一覧のページ' })).not.toBeInTheDocument()
})

it('退会済みは元の情報を表示せず、存在しないユーザーと区別する', async () => {
  mockApi(() => response({ isDeleted: true }), user)
  const { unmount } = render(<App />)
  expect(await screen.findByText('このユーザーは退会済みです。')).toBeInTheDocument()
  expect(screen.queryByRole('link', { name: 'プロフィールを編集' })).not.toBeInTheDocument()
  expect(screen.queryByRole('heading', { name: /さんのレビュー/ })).not.toBeInTheDocument()
  unmount()
  mockApi(() => response(null, 404))
  render(<App />)
  expect(await screen.findByText('ユーザーが見つかりません。')).toBeInTheDocument()
})

it('範囲外のページから先頭に戻れ、不正なページ番号は先頭として取得する', async () => {
  window.history.replaceState({}, '', '/users/self?page=99')
  const api = mockApi(url => response({ ...profile, reviews: { ...profile.reviews, items: url.endsWith('=99') ? [] : [review] } }))
  const { unmount } = render(<App />)
  await userEvent.click(await screen.findByRole('link', { name: '最初のページへ戻る' }))
  await screen.findByRole('link', { name: 'あと5分' })
  expect(window.location.search).toBe('')
  unmount()
  window.history.replaceState({}, '', '/users/self?page=2147483647')
  render(<App />)
  await waitFor(() => expect(api).toHaveBeenCalledWith('/api/users/self?page=1', expect.anything()))
})

it.each([false, true])('お題レビュー一覧とレビュー詳細の投稿者からプロフィールへ移動できる（詳細: %s）', async detail => {
  window.history.replaceState({}, '', detail ? '/reviews/42' : '/topics/1')
  mockApi(url => {
    if (url.startsWith('/api/users/')) return response(profile)
    if (url.startsWith('/api/reviews/')) return response({ ...review, authorId: 'self', authorName: '公開の名前', tags: [], updatedAt: null, hasVoted: false, canVote: false })
    if (url.includes('/reviews?')) return response({ items: [{ ...review, authorId: 'self', authorName: '公開の名前', hasVoted: false, canVote: false }], totalCount: 1, page: 1, pageSize: 6 })
    return response({ id: 1, name: '二度寝', imageUrl: '/api/topics/1/image', tags: [], averageRating: 4, reviewCount: 1 })
  })
  render(<App />)
  await userEvent.click(await screen.findByRole('link', { name: '公開の名前' }))
  expect(await screen.findByRole('heading', { name: '公開の名前' })).toBeInTheDocument()
  expect(window.location.pathname).toBe('/users/self')
})

it.each([
  ['/topics/1', '退会済みユーザー'], ['/reviews/42', '退会済みユーザー'],
  ['/topics/1', 'ゲスト'], ['/reviews/42', 'ゲスト'],
])('%sの投稿者「%s」にはプロフィールへのリンクを付けない', async (path, authorName) => {
  window.history.replaceState({}, '', path)
  const entry = { ...review, authorId: null, authorName, tags: [], updatedAt: null, hasVoted: false, canVote: false }
  mockApi(url => response(url.startsWith('/api/reviews/') ? entry : url.includes('/reviews?') ? { items: [entry], totalCount: 1, page: 1, pageSize: 6 }
    : { id: 1, name: '二度寝', imageUrl: '/api/topics/1/image', tags: [], averageRating: 4, reviewCount: 1 }))
  render(<App />)
  await screen.findByText(authorName)
  expect(within(screen.getByRole('article')).queryByRole('link', { name: authorName })).not.toBeInTheDocument()
})
