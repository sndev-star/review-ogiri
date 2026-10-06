import { render, screen } from '@testing-library/react'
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
    expect(screen.getByRole('link', { name: /月曜日.*レビューする/ })).toHaveAttribute('href', '/login')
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

  it('存在しないお題では一覧へ戻る案内を表示する', async () => {
    window.history.replaceState({}, '', '/topics/' + id)
    vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(jsonResponse(null,
      url === '/api/auth/me' ? 401 : 404))))

    render(<App />)

    expect(await screen.findByRole('heading', { name: 'お題が見つかりません' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'お題一覧へ戻る →' })).toHaveAttribute('href', '/topics')
  })
})
