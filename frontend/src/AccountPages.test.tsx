import { fireEvent, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import App from './App'

const user = { id: 'self', displayName: '本人', email: 'self@example.test', isAdmin: false }
const response = (body: unknown, status = 200) => ({ ok: status < 400, status, json: async () => body }) as Response
beforeEach(() => window.history.replaceState({}, '', '/mypage/account'))
afterEach(() => { vi.unstubAllGlobals(); vi.restoreAllMocks() })

function setup(options: { anonymous?: boolean; update?: () => Promise<Response> } = {}) {
  const api = vi.fn(async (url: string, init?: RequestInit) => {
    if (url === '/api/auth/me') return response(user, options.anonymous ? 401 : 200)
    if (url === '/api/auth/login') return response(user)
    if (url === '/api/auth/csrf') return response({ token: 'account-csrf' })
    if (url === '/api/mypage') return response({ ...user, biography: null, reviewCount: 0 })
    if (url === '/api/topics?page=1') return response({ items: [], page: 1, pageSize: 24, totalCount: 0 })
    if (url === '/api/auth/logout') return options.update?.() ?? response(null, 204)
    if (url.startsWith('/api/mypage/account') && init?.method) return options.update?.() ?? response(null, 204)
    throw new Error(`Unexpected request: ${url}`)
  })
  vi.stubGlobal('fetch', api)
  render(<App />)
  return api
}

async function fillPassword(current = 'old-password', next = 'new-password', confirmation = next) {
  fireEvent.change(await screen.findByLabelText('現在のパスワード', { exact: true }), { target: { value: current } })
  fireEvent.change(screen.getByLabelText('新しいパスワード', { exact: true }), { target: { value: next } })
  fireEvent.change(screen.getByLabelText('新しいパスワード（確認）', { exact: true }), { target: { value: confirmation } })
}

it('マイページから設定を開き、メールを読み取り専用で表示し、別画面の変更成功後もログインを保つ', async () => {
  window.history.replaceState({}, '', '/mypage')
  const api = setup()
  await userEvent.click(await screen.findByRole('link', { name: 'アカウント設定' }))
  expect(await screen.findByText(user.email)).toBeInTheDocument()
  expect(screen.queryByRole('textbox')).not.toBeInTheDocument()
  await userEvent.click(screen.getByRole('link', { name: /パスワードを変更する/ }))
  await fillPassword()
  await userEvent.click(screen.getByRole('button', { name: 'パスワードを変更する' }))
  expect(await screen.findByText('パスワードを変更しました。')).toBeInTheDocument()
  expect(window.location.pathname).toBe('/mypage/account')
  expect(screen.getByRole('button', { name: user.displayName })).toBeInTheDocument()
  const put = api.mock.calls.find(([, init]) => init?.method === 'PUT')
  expect(put?.[1]?.headers).toMatchObject({ 'X-CSRF-TOKEN': 'account-csrf' })
  expect(JSON.parse(put?.[1]?.body as string)).toEqual({ currentPassword: 'old-password', newPassword: 'new-password', passwordConfirmation: 'new-password' })
})

it.each(['/mypage/account', '/mypage/account/password'])('未ログインで%sを直接開くとログインへ誘導し、成功後に元の画面へ戻る', async path => {
  window.history.replaceState({}, '', path)
  setup({ anonymous: true })
  expect(await screen.findByRole('button', { name: 'ログインする' })).toBeInTheDocument()
  expect(window.location.pathname).toBe('/login')
  await userEvent.type(screen.getByLabelText('メールアドレス'), user.email)
  await userEvent.type(screen.getByLabelText('パスワード'), 'test-password')
  await userEvent.click(screen.getByRole('button', { name: 'ログインする' }))
  expect(await screen.findByRole('heading', { name: path.endsWith('/password') ? 'パスワード変更' : 'アカウント設定' })).toBeInTheDocument()
  expect(window.location.pathname).toBe(path)
})

it('必須・文字数・同一パスワード・確認不一致を該当欄に表示し、送信しない', async () => {
  window.history.replaceState({}, '', '/mypage/account/password')
  const api = setup()
  const submit = await screen.findByRole('button', { name: 'パスワードを変更する' })
  await userEvent.click(submit)
  expect(screen.getAllByRole('alert')).toHaveLength(3)
  for (const value of ['short', 'a'.repeat(65)]) {
    await fillPassword('old-password', value)
    await userEvent.click(submit)
    expect(screen.getByText('新しいパスワードは8文字以上64文字以下で入力してください。')).toBeInTheDocument()
  }
  await fillPassword('old-password', 'old-password', 'different')
  await userEvent.click(submit)
  expect(screen.getByText('現在と異なるパスワードを入力してください。')).toBeInTheDocument()
  expect(screen.getByText('新しいパスワードが一致しません。')).toBeInTheDocument()
  expect(api.mock.calls.some(([, init]) => init?.method === 'PUT')).toBe(false)
})

it('表示切り替えは各欄で独立し、キャンセルでは保存しない', async () => {
  window.history.replaceState({}, '', '/mypage/account/password')
  const api = setup()
  await fillPassword()
  await userEvent.click(screen.getByRole('button', { name: '現在のパスワードを表示' }))
  expect(screen.getByLabelText('現在のパスワード', { exact: true })).toHaveAttribute('type', 'text')
  expect(screen.getByLabelText('新しいパスワード', { exact: true })).toHaveAttribute('type', 'password')
  await userEvent.click(screen.getByRole('button', { name: '現在のパスワードを隠す' }))
  expect(screen.getByLabelText('現在のパスワード', { exact: true })).toHaveAttribute('type', 'password')
  await userEvent.click(screen.getByRole('link', { name: 'キャンセル' }))
  expect(await screen.findByRole('heading', { name: 'アカウント設定' })).toBeInTheDocument()
  expect(api.mock.calls.some(([, init]) => init?.method === 'PUT')).toBe(false)
})

it('サーバーの現在パスワード不一致を表示し、再試行できる', async () => {
  window.history.replaceState({}, '', '/mypage/account/password')
  let attempts = 0
  setup({ update: async () => ++attempts === 1 ? response({ errors: { CurrentPassword: ['現在のパスワードが正しくありません。'] } }, 400) : response(null, 204) })
  await fillPassword()
  await userEvent.click(screen.getByRole('button', { name: 'パスワードを変更する' }))
  expect(await screen.findByText('現在のパスワードが正しくありません。')).toBeInTheDocument()
  expect(screen.getByLabelText('新しいパスワード', { exact: true })).toHaveValue('new-password')
  await userEvent.click(screen.getByRole('button', { name: 'パスワードを変更する' }))
  expect(await screen.findByText('パスワードを変更しました。')).toBeInTheDocument()
})

it('送信中は二重送信・キャンセルを防止する', async () => {
  window.history.replaceState({}, '', '/mypage/account/password')
  let complete!: (value: Response) => void
  const api = setup({ update: () => new Promise(resolve => { complete = resolve }) })
  await fillPassword()
  await userEvent.click(screen.getByRole('button', { name: 'パスワードを変更する' }))
  expect(screen.getByRole('button', { name: '変更中…' })).toBeDisabled()
  await userEvent.click(screen.getByRole('link', { name: 'キャンセル' }))
  expect(window.location.pathname).toBe('/mypage/account/password')
  expect(api.mock.calls.filter(([, init]) => init?.method === 'PUT')).toHaveLength(1)
  complete(response(null, 204))
  expect(await screen.findByText('パスワードを変更しました。')).toBeInTheDocument()
})

it('認証切れでは入力を保持し、再ログインを案内する', async () => {
  window.history.replaceState({}, '', '/mypage/account/password')
  setup({ update: async () => response(null, 401) })
  await fillPassword()
  await userEvent.click(screen.getByRole('button', { name: 'パスワードを変更する' }))
  expect(await screen.findByRole('link', { name: 'ログインへ' })).toBeInTheDocument()
  expect(screen.getByLabelText('新しいパスワード', { exact: true })).toHaveValue('new-password')
})

it('退会確認をキャンセルでき、削除失敗後は再試行して未ログインになる', async () => {
  let attempts = 0
  const api = setup({ update: async () => ++attempts === 1 ? response(null, 500) : response(null, 204) })
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
  const button = await screen.findByRole('button', { name: 'アカウントを削除' })
  await userEvent.click(button)
  expect(api.mock.calls.some(([, init]) => init?.method === 'DELETE')).toBe(false)
  confirm.mockReturnValue(true)
  await userEvent.click(button)
  expect(await screen.findByText(/アカウントを削除できませんでした/)).toBeInTheDocument()
  await userEvent.click(button)
  await waitFor(() => expect(window.location.pathname).toBe('/topics'))
  expect(screen.queryByRole('button', { name: user.displayName })).not.toBeInTheDocument()
  expect(confirm).toHaveBeenCalledWith(expect.stringContaining('投稿済みのレビューは削除されず'))
})

it('設定画面からログアウトできる', async () => {
  setup()
  await userEvent.click(await screen.findByRole('button', { name: 'ログアウト' }))
  await waitFor(() => expect(window.location.pathname).toBe('/topics'))
  expect(screen.queryByRole('button', { name: user.displayName })).not.toBeInTheDocument()
})
