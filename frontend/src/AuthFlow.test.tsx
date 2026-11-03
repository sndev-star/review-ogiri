import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import App from './App'

const currentUser = { id: 'user-1', displayName: '管理者', email: 'admin@example.test', isAdmin: true }

function response(body: unknown, status = 200): Response {
  return { ok: status >= 200 && status < 300, status, json: async () => body } as Response
}

beforeEach(() => window.history.replaceState({}, '', '/login'))
afterEach(() => vi.unstubAllGlobals())

it.each(['https://example.test/mypage/account', '/mypage/account/password/unknown'])('許可していない戻り先%sへは遷移しない', async returnTo => {
  window.history.replaceState({ usr: { returnTo } }, '', '/login')
  vi.stubGlobal('fetch', vi.fn(async (url: string) => {
    if (url === '/api/auth/me') return response(null, 401)
    if (url === '/api/auth/csrf') return response({ token: 'test-token' })
    if (url === '/api/auth/login') return response(currentUser)
    if (url.startsWith('/api/topics')) return response({ items: [], page: 1, pageSize: 24, totalCount: 0 })
    throw new Error(`Unexpected request: ${url}`)
  }))
  render(<App />)
  await waitFor(() => expect(screen.getByRole('button', { name: 'ログインする' })).toBeEnabled())
  await userEvent.type(screen.getByLabelText('メールアドレス'), currentUser.email)
  await userEvent.type(screen.getByLabelText('パスワード'), 'test-password')
  await userEvent.click(screen.getByRole('button', { name: 'ログインする' }))
  await waitFor(() => expect(window.location.pathname).toBe('/topics'))
})

it('目のアイコンをクリック・キーボードで切り替えても入力値を維持し、ログインを送信しない', async () => {
  const fetchMock = vi.fn(async () => response(null, 401))
  vi.stubGlobal('fetch', fetchMock)
  render(<App />)
  const show = await screen.findByRole('button', { name: 'パスワードを表示' })
  await waitFor(() => expect(show).toBeEnabled())
  const password = screen.getByLabelText('パスワード')
  expect(password).toHaveAttribute('type', 'password')
  expect(show).toHaveAttribute('aria-pressed', 'false')
  await userEvent.type(password, 'sample-password')
  await userEvent.click(show)
  expect(password).toHaveAttribute('type', 'text')
  expect(password).toHaveValue('sample-password')
  expect(screen.getByRole('button', { name: 'パスワードを隠す' })).toHaveAttribute('aria-pressed', 'true')
  await userEvent.keyboard('{Enter}')
  expect(password).toHaveAttribute('type', 'password')
  expect(password).toHaveValue('sample-password')
  expect(fetchMock.mock.calls).toHaveLength(1)
})

it('ログイン後に名前を表示し、ログアウトで未ログイン表示へ戻る', async () => {
  const fetchMock = vi.fn((url: string, options?: RequestInit) => {
    if (url === '/api/auth/me') return Promise.resolve(response(null, 401))
    if (url === '/api/auth/csrf') return Promise.resolve(response({ token: 'test-token' }))
    if (url === '/api/auth/login') return Promise.resolve(response(currentUser))
    if (url === '/api/auth/logout') return Promise.resolve(response(null, 204))
    if (url.startsWith('/api/topics')) return Promise.resolve(response({ items: [], page: 1, pageSize: 24, totalCount: 0 }))
    throw new Error(`Unexpected request: ${url} ${options?.method ?? 'GET'}`)
  })
  vi.stubGlobal('fetch', fetchMock)

  render(<App />)
  await waitFor(() => expect(screen.getByRole('button', { name: 'ログインする' })).toBeEnabled())
  await userEvent.type(screen.getByLabelText('メールアドレス'), currentUser.email)
  await userEvent.type(screen.getByLabelText('パスワード'), 'test-password')
  await userEvent.click(screen.getByRole('button', { name: 'ログインする' }))

  await waitFor(() => {
    expect(window.location.pathname).toBe('/topics')
    expect(screen.getByRole('button', { name: currentUser.displayName })).toBeInTheDocument()
  })
  const loginCall = fetchMock.mock.calls.find(([url]) => url === '/api/auth/login')
  expect(loginCall?.[1]?.headers).toMatchObject({ 'X-CSRF-TOKEN': 'test-token' })

  await userEvent.click(screen.getByRole('button', { name: currentUser.displayName }))
  await userEvent.click(screen.getByRole('button', { name: 'ログアウト' }))
  expect(await screen.findByRole('link', { name: 'ログイン' })).toBeInTheDocument()
  expect(fetchMock.mock.calls.filter(([url]) => url === '/api/auth/csrf')).toHaveLength(2)
})

it('認証失敗時は理由を表示し、入力を残して再試行できる', async () => {
  vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(
    url === '/api/auth/me' ? response(null, 401)
      : url === '/api/auth/csrf' ? response({ token: 'test-token' })
        : response(null, 401),
  )))

  render(<App />)
  await waitFor(() => expect(screen.getByRole('button', { name: 'ログインする' })).toBeEnabled())
  await userEvent.type(screen.getByLabelText('メールアドレス'), 'admin@example.test')
  await userEvent.type(screen.getByLabelText('パスワード'), 'wrong-password')
  await userEvent.click(screen.getByRole('button', { name: 'ログインする' }))

  expect(await screen.findByRole('alert')).toHaveTextContent('メールアドレスまたはパスワードが正しくありません。')
  expect(screen.getByLabelText('パスワード')).toHaveValue('wrong-password')
  expect(screen.getByRole('button', { name: 'ログインする' })).toBeEnabled()
})
