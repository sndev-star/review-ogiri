import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import App from './App'

const id = 1

function jsonResponse(body: unknown, status = 200): Response {
  return { ok: status >= 200 && status < 300, status, json: async () => body } as Response
}

beforeEach(() => window.history.replaceState({}, '', '/topics'))
afterEach(() => vi.unstubAllGlobals())

describe('お題の画面', () => {
  it('一覧のカードに平均点・半分の星・件数を表示し、未投稿は評価なしと0件を表示する', async () => {
    const topics = [
      { id: 1, name: '月曜日', averageRating: 3.5, reviewCount: 2 },
      { id: 2, name: '二度寝', averageRating: 5, reviewCount: 1 },
      { id: 3, name: '重力', averageRating: null, reviewCount: 0 },
    ].map(topic => ({ ...topic, tags: [], imageUrl: `/api/topics/${topic.id}/image`, createdAt: '2026-10-13T00:00:00Z' }))
    vi.stubGlobal('fetch', vi.fn(async (url: string) => url === '/api/auth/me'
      ? jsonResponse(null, 401) : jsonResponse({ items: topics, page: 1, pageSize: 24, totalCount: 3 })))
    render(<App />)
    const rated = await screen.findByRole('link', { name: '月曜日のお題を見る' })
    expect(within(rated).getByLabelText('平均評価 3.5 / 5、2件のレビュー')).toBeInTheDocument()
    expect(rated.querySelector('.stars-filled')).toHaveStyle({ width: '70%' })
    expect(within(screen.getByRole('link', { name: '二度寝のお題を見る' })).getByLabelText('平均評価 5.0 / 5、1件のレビュー')).toBeInTheDocument()
    const empty = screen.getByRole('link', { name: '重力のお題を見る' })
    expect(within(empty).getByLabelText('評価はまだありません、0件のレビュー')).toBeInTheDocument()
    expect(within(empty).getByText('–')).toBeInTheDocument()
    expect(empty.querySelector('.stars-filled')).toHaveStyle({ width: '0%' })
    expect(screen.queryByText('レビュー集計は準備中です。')).not.toBeInTheDocument()
  })
  it('一覧のカードから詳細に移動し、タグと投稿への導線を表示する', async () => {
    const topic = {
      id, name: '月曜日', imageUrl: '/api/topics/' + id + '/image',
      tags: ['曜日', '労働'],
      createdAt: '2026-09-24T00:00:00Z', averageRating: null, reviewCount: 0,
    }
    const fetchMock = vi.fn((url: string) => Promise.resolve(
      url === '/api/auth/me'
        ? jsonResponse(null, 401)
        : url.includes('/reviews?page=')
        ? jsonResponse({ items: [], page: 1, pageSize: 6, totalCount: 0 })
        : url.startsWith('/api/topics?page=')
        ? jsonResponse({ items: [topic], page: 1, pageSize: 24, totalCount: 1 })
        : jsonResponse({ ...topic, tags: ['曜日', '労働'] }),
    ))
    vi.stubGlobal('fetch', fetchMock)

    render(<App />)
    const card = await screen.findByRole('link', { name: '月曜日のお題を見る' })
    expect(card).toHaveTextContent('#曜日')
    expect(card).toHaveTextContent('#労働')
    await userEvent.click(card)

    expect(await screen.findByRole('heading', { name: /このお題のレビュー/ })).toBeInTheDocument()
    expect(screen.getByText('#曜日')).toBeInTheDocument()
    expect(await screen.findByText('まだレビューがありません。')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'レビューを投稿する' })).toHaveAttribute('href', '/topics/1/reviews/new')
    expect(window.location.pathname).toBe('/topics/' + id)
    expect(fetchMock).toHaveBeenCalledWith('/api/topics/1', expect.objectContaining({ signal: expect.any(AbortSignal) }))
  })

  it('ページ番号をURLに保持し、次のページのお題を表示する', async () => {
    vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(url === '/api/auth/me'
      ? jsonResponse(null, 401)
      : jsonResponse({
      items: [{
        id, name: url.endsWith('page=2') ? '二度寝' : '月曜日',
        tags: [],
        imageUrl: '/api/topics/' + id + '/image', createdAt: '2026-09-24T00:00:00Z',
        averageRating: null, reviewCount: 0,
      }],
      page: url.endsWith('page=2') ? 2 : 1, pageSize: 24, totalCount: 25,
    }))))

    render(<App />)
    await screen.findByRole('link', { name: '月曜日のお題を見る' })
    expect(screen.queryByLabelText('タグ')).not.toBeInTheDocument()
    await userEvent.click(screen.getByRole('link', { name: '次へ →' }))

    expect(await screen.findByRole('link', { name: '二度寝のお題を見る' })).toBeInTheDocument()
    expect(window.location.search).toBe('?page=2')
  })

  it('並び替えると1ページ目に戻り、次のページにも選んだ並び順を引き継ぐ', async () => {
    window.history.replaceState({}, '', '/topics?page=2&sort=reviews-asc')
    const fetchMock = vi.fn(async (url: string) => {
      if (url === '/api/auth/me') return jsonResponse(null, 401)
      const params = new URL(url, window.location.origin).searchParams
      return jsonResponse({ items: [], page: Number(params.get('page')), pageSize: 24, totalCount: 25 })
    })
    vi.stubGlobal('fetch', fetchMock)

    render(<App />)
    await screen.findByText('PAGE 02')
    const sort = screen.getByRole('combobox', { name: 'お題の並び順' })
    expect(sort).toHaveValue('reviews-asc')
    expect(fetchMock).toHaveBeenCalledWith('/api/topics?page=2&sort=reviews-asc', expect.anything())

    await userEvent.selectOptions(sort, 'reviews-desc')
    await screen.findByText('PAGE 01')
    expect(window.location.search).toBe('?sort=reviews-desc')
    expect(fetchMock).toHaveBeenCalledWith('/api/topics?page=1&sort=reviews-desc', expect.anything())

    await userEvent.click(screen.getByRole('link', { name: '次へ →' }))
    await screen.findByText('PAGE 02')
    expect(sort).toHaveValue('reviews-desc')
    expect(window.location.search).toBe('?page=2&sort=reviews-desc')
    expect(fetchMock).toHaveBeenCalledWith('/api/topics?page=2&sort=reviews-desc', expect.anything())
  })

  it('存在しないお題では一覧へ戻る案内を表示する', async () => {
    window.history.replaceState({}, '', '/topics/' + id)
    vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(jsonResponse(null,
      url === '/api/auth/me' ? 401 : 404))))

    render(<App />)

    expect(await screen.findByRole('heading', { name: 'お題が見つかりません' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'お題一覧へ戻る →' })).toHaveAttribute('href', '/topics')
  })
})

it.each(['/', '/reviews'])('%s で全お題のレビューを読み、並び替えると先頭ページに戻る', async path => {
  window.history.replaceState({}, '', path + '?page=2')
  const review = { id: 32, topicId: 5, topicName: '日曜日', title: '終了間際に不具合あり', body: '短い本文',
    createdAt: '2026-11-15T00:00:00Z', rating: 4, helpfulCount: 2, authorId: 'member', authorName: 'レビュアー',
    hasVoted: false, canVote: false }
  const fetchMock = vi.fn(async (url: string) => url.startsWith('/api/reviews?')
    ? jsonResponse({ items: [review], totalCount: 21, page: url.includes('page=2') ? 2 : 1, pageSize: 20 })
    : jsonResponse(null, 401))
  vi.stubGlobal('fetch', fetchMock)
  render(<App />)
  expect(await screen.findByRole('link', { name: review.title })).toHaveAttribute('href', '/reviews/32')
  expect(screen.getByRole('link', { name: review.topicName })).toHaveAttribute('href', '/topics/5')
  expect(screen.getByRole('link', { name: review.authorName })).toHaveAttribute('href', '/users/member')
  expect(screen.getByRole('link', { name: '参考になった？ トップへ' })).toHaveAttribute('href', '/')
  expect(screen.getByRole('link', { name: 'お題一覧' })).not.toHaveAttribute('aria-current')
  expect(screen.queryByRole('button', { name: '続きを読む' })).not.toBeInTheDocument()
  await userEvent.selectOptions(screen.getByLabelText('レビューの並び順'), 'least')
  expect(await screen.findByRole('link', { name: '次へ →' })).toHaveAttribute('href', path + '?page=2&sort=least')
  expect(window.location.search).toBe('?sort=least')
  expect(fetchMock).toHaveBeenCalledWith('/api/reviews?page=1&sort=least', expect.anything())
})
