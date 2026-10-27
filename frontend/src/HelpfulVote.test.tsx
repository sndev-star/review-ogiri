import { fireEvent, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, expect, it, vi } from 'vitest'
import App from './App'
import { HelpfulVoteButton } from './HelpfulVoteButton'

const member = { id: 'member', displayName: '閲覧者', email: 'member@example.test', isAdmin: false }
const topic = { id: 1, name: '二度寝', imageUrl: '/image', tags: [], createdAt: '2026-10-06T00:00:00Z', averageRating: 3, reviewCount: 7 }
const review = { id: 42, topicId: 1, topicName: '二度寝', imageUrl: '/image', tags: [], authorName: '投稿者', rating: 3, title: 'あと5分', body: '本文', createdAt: '2026-10-06T00:00:00Z', updatedAt: null, helpfulCount: 2, hasVoted: false, canVote: true }
const response = (body: unknown, status = 200) => ({ ok: status >= 200 && status < 300, status, json: async () => body }) as Response
afterEach(() => vi.unstubAllGlobals())

function setup(path: string, options: { anonymous?: boolean; own?: boolean; write?: (init: RequestInit) => Promise<Response> } = {}) {
  window.history.replaceState({}, '', path)
  let loggedIn = !options.anonymous
  let hasVoted = false
  let helpfulCount = 2
  const api = vi.fn(async (url: string, init?: RequestInit) => {
    if (url === '/api/auth/me') return response(member, loggedIn ? 200 : 401)
    if (url === '/api/auth/csrf') return response({ token: 'vote-csrf' })
    if (url === '/api/auth/login') { loggedIn = true; return response(member) }
    if (url === '/api/auth/logout') { loggedIn = false; return response(null) }
    if (url === '/api/topics/1') return response(topic)
    if (url === '/api/topics/1/reviews/mine') return response({ id: 42 }, options.own ? 200 : 404)
    if (url.endsWith('/helpful')) {
      if (options.write) return options.write(init!)
      hasVoted = init?.method === 'PUT'
      helpfulCount = hasVoted ? 3 : 2
      return response({ hasVoted, helpfulCount })
    }
    const current = { ...review, hasVoted: loggedIn && hasVoted, helpfulCount, canVote: loggedIn && !options.own }
    if (url === '/api/reviews/42') return response(current)
    if (url.startsWith('/api/topics/1/reviews?page=')) {
      const page = Number(url.split('=').at(-1))
      return response({ items: [{ ...current, id: page === 2 ? 43 : 42 }], page, pageSize: 6, totalCount: 7 })
    }
    throw new Error(`Unexpected request: ${url}`)
  })
  vi.stubGlobal('fetch', api)
  return api
}

it.each(['/reviews/42', '/topics/1'])('%sで投票・取消し、CSRFと成功後の票数・押下状態を反映する', async path => {
  const api = setup(path)
  render(<App />)
  const button = await screen.findByRole('button', { name: '参考になった（2票）' })
  expect(button).toHaveAttribute('aria-pressed', 'false')
  await userEvent.click(button)
  expect(await screen.findByRole('button', { name: '参考になった（3票）' })).toHaveAttribute('aria-pressed', 'true')
  expect(api).toHaveBeenCalledWith('/api/reviews/42/helpful', expect.objectContaining({ method: 'PUT', credentials: 'same-origin', headers: { 'X-CSRF-TOKEN': 'vote-csrf' } }))
  expect(screen.getByText('投票しました。')).toBeInTheDocument()
  await userEvent.click(screen.getByRole('button', { name: '参考になった（3票）' }))
  await waitFor(() => expect(screen.getByRole('button', { name: '参考になった（2票）' })).toHaveAttribute('aria-pressed', 'false'))
  expect(api).toHaveBeenCalledWith('/api/reviews/42/helpful', expect.objectContaining({ method: 'DELETE' }))
})

it.each(['/reviews/42', '/topics/1'])('%sで本人のレビューは票数だけを表示する', async path => {
  setup(path, { own: true })
  render(<App />)
  await screen.findByRole('heading', { name: 'あと5分' })
  expect(await screen.findByLabelText('参考になった（2票）')).toBeInTheDocument()
  expect(screen.queryByRole('button', { name: /参考になった/ })).not.toBeInTheDocument()
  expect(screen.queryByRole('link', { name: /参考になった.*ログイン/ })).not.toBeInTheDocument()
})

it.each(['/reviews/42', '/topics/1?page=2'])('%sの未ログイン投票はログイン後に元の画面へ戻り、自動投票しない', async path => {
  const api = setup(path, { anonymous: true })
  render(<App />)
  await userEvent.click(await screen.findByRole('link', { name: /参考になった.*ログイン/ }))
  await userEvent.type(await screen.findByLabelText('メールアドレス'), member.email)
  await userEvent.type(screen.getByLabelText('パスワード'), 'test-password')
  await userEvent.click(screen.getByRole('button', { name: 'ログインする' }))
  await screen.findByRole('button', { name: '参考になった（2票）' })
  expect(window.location.pathname + window.location.search).toBe(path)
  expect(api.mock.calls.filter(([url]) => url.endsWith('/helpful'))).toHaveLength(0)
})

it('送信中は二重押下を防止し、成功前には票数を変えない', async () => {
  let finish!: (value: Response) => void
  const api = setup('/reviews/42', { write: () => new Promise(resolve => { finish = resolve }) })
  render(<App />)
  const button = await screen.findByRole('button', { name: '参考になった（2票）' })
  fireEvent.click(button)
  await waitFor(() => expect(button).toBeDisabled())
  fireEvent.click(button)
  await waitFor(() => expect(api.mock.calls.filter(([url]) => url.endsWith('/helpful'))).toHaveLength(1))
  expect(button).toHaveAttribute('aria-busy', 'true')
  finish(response({ helpfulCount: 3, hasVoted: true }))
  expect(await screen.findByRole('button', { name: '参考になった（3票）' })).not.toBeDisabled()
})

it('通信結果が不明でも票数を変えず、再試行は同じPUTを送る', async () => {
  let attempts = 0
  const api = setup('/reviews/42', { write: async () => {
    if (++attempts === 1) throw new Error('offline')
    return response({ helpfulCount: 3, hasVoted: true })
  } })
  render(<App />)
  await userEvent.click(await screen.findByRole('button', { name: '参考になった（2票）' }))
  expect(await screen.findByRole('alert')).toHaveTextContent('もう一度ボタン')
  await userEvent.click(screen.getByRole('button', { name: '参考になった（2票）' }))
  await screen.findByRole('button', { name: '参考になった（3票）' })
  expect(api.mock.calls.filter(([url]) => url.endsWith('/helpful')).map(([, init]) => init?.method)).toEqual(['PUT', 'PUT'])
})

it('取消失敗では投票済み状態を保持し、再試行もDELETEを送る', async () => {
  let count = 0
  const api = setup('/reviews/42', { write: async init => {
    if (init.method === 'PUT') return response({ helpfulCount: 3, hasVoted: true })
    return ++count === 1 ? response(null, 500) : response({ helpfulCount: 2, hasVoted: false })
  } })
  render(<App />)
  await userEvent.click(await screen.findByRole('button', { name: '参考になった（2票）' }))
  await userEvent.click(await screen.findByRole('button', { name: '参考になった（3票）' }))
  await screen.findByRole('alert')
  expect(screen.getByRole('button', { name: '参考になった（3票）' })).toHaveAttribute('aria-pressed', 'true')
  await userEvent.click(screen.getByRole('button', { name: '参考になった（3票）' }))
  await screen.findByRole('button', { name: '参考になった（2票）' })
  expect(api.mock.calls.filter(([url]) => url.endsWith('/helpful')).map(([, init]) => init?.method)).toEqual(['PUT', 'DELETE', 'DELETE'])
})

it('401は再ログインを案内し、同じユーザーでもログイン画面を開ける', async () => {
  setup('/reviews/42', { write: async () => response(null, 401) })
  render(<App />)
  await userEvent.click(await screen.findByRole('button', { name: '参考になった（2票）' }))
  await screen.findByRole('alert')
  await userEvent.click(screen.getByRole('link', { name: 'ログインする' }))
  expect(await screen.findByLabelText('メールアドレス')).toBeInTheDocument()
})

it.each([403, 404])('%sでは票数を保持して操作を止め、再読み込みを案内する', async status => {
  setup('/reviews/42', { write: async () => response(null, status) })
  render(<App />)
  await userEvent.click(await screen.findByRole('button', { name: '参考になった（2票）' }))
  expect(await screen.findByRole('alert')).toHaveTextContent(status === 403 ? '投票できません' : '非公開')
  expect(screen.getByRole('button', { name: '参考になった（2票）' })).toBeDisabled()
  expect(screen.getByRole('button', { name: '再読み込み' })).toBeInTheDocument()
})

it.each(['/reviews/42', '/topics/1'])('%sでログアウト後に以前の投票済み状態を残さない', async path => {
  setup(path)
  render(<App />)
  await userEvent.click(await screen.findByRole('button', { name: '参考になった（2票）' }))
  await screen.findByRole('button', { name: '参考になった（3票）' })
  await userEvent.click(screen.getByRole('button', { name: member.displayName }))
  await userEvent.click(screen.getByRole('button', { name: 'ログアウト' }))
  expect(await screen.findByRole('link', { name: /参考になった.*ログイン/ })).toHaveTextContent('3')
  expect(screen.queryByRole('button', { name: /参考になった/ })).not.toBeInTheDocument()
})

it('認証確認中と確認失敗では投票操作を表示しない', () => {
  const view = render(<MemoryRouter><HelpfulVoteButton review={review} currentUser={member} authLoading authError={false} /></MemoryRouter>)
  expect(screen.queryByRole('button')).not.toBeInTheDocument()
  view.rerender(<MemoryRouter><HelpfulVoteButton review={review} currentUser={member} authLoading={false} authError /></MemoryRouter>)
  expect(screen.getByText(/ログイン状態を確認できません/)).toBeInTheDocument()
  expect(screen.queryByRole('link')).not.toBeInTheDocument()
})

it('一覧で投票後に詳細へ移動すると最新の票数と状態を再取得する', async () => {
  setup('/topics/1')
  render(<App />)
  await userEvent.click(await screen.findByRole('button', { name: '参考になった（2票）' }))
  await screen.findByRole('button', { name: '参考になった（3票）' })
  await userEvent.click(screen.getByRole('link', { name: 'あと5分' }))
  expect(await screen.findByRole('button', { name: '参考になった（3票）' })).toHaveAttribute('aria-pressed', 'true')
})
