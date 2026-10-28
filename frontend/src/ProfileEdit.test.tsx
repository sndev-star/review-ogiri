import { fireEvent, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import App from './App'

const user = { id: 'self', displayName: '編集前', email: 'self@example.test', isAdmin: false }
const initial = { displayName: '編集前', biography: '紹介\n2行目' }
const response = (body: unknown, status = 200) => ({ ok: status < 400, status, json: async () => body }) as Response
beforeEach(() => window.history.replaceState({}, '', '/mypage/profile/edit'))
afterEach(() => { vi.unstubAllGlobals(); vi.restoreAllMocks() })

function setup(options: { anonymous?: boolean; put?: () => Promise<Response>; get?: () => Response } = {}) {
  let loggedIn = !options.anonymous
  let profile = initial
  const api = vi.fn(async (url: string, init?: RequestInit) => {
    if (url === '/api/auth/me') return response(user, loggedIn ? 200 : 401)
    if (url === '/api/auth/login') { loggedIn = true; return response(user) }
    if (url === '/api/auth/csrf') return response({ token: 'profile-csrf' })
    if (url === '/api/mypage/profile' && init?.method === 'PUT') {
      if (options.put) return options.put()
      profile = JSON.parse(init.body as string) as typeof initial
      return response(profile)
    }
    if (url === '/api/mypage/profile') return options.get?.() ?? response(profile)
    if (url === '/api/mypage') return response({ ...profile, reviewCount: 0 })
    throw new Error(`Unexpected request: ${url}`)
  })
  vi.stubGlobal('fetch', api)
  render(<App />)
  return api
}

it('マイページから現在値を開き、保存して戻るとプロフィールとヘッダーを更新する', async () => {
  window.history.replaceState({}, '', '/mypage')
  const api = setup()
  await userEvent.click(await screen.findByRole('link', { name: 'プロフィール編集' }))
  const name = await screen.findByLabelText(/ユーザー名/)
  expect(name).toHaveValue(initial.displayName)
  expect(screen.getByLabelText(/自己紹介/)).toHaveValue(initial.biography)
  expect(screen.getByText('6 / 300文字')).toBeInTheDocument()
  expect(screen.getByRole('button', { name: '変更を保存' })).toBeDisabled()
  fireEvent.change(name, { target: { value: '更新後' } })
  fireEvent.change(screen.getByLabelText(/自己紹介/), { target: { value: '新しい紹介\n次の行' } })
  await userEvent.click(screen.getByRole('button', { name: '変更を保存' }))
  expect(await screen.findByText('プロフィールを更新しました。')).toBeInTheDocument()
  expect(screen.getByRole('button', { name: '更新後' })).toBeInTheDocument()
  expect(await screen.findByText(/新しい紹介/)).toBeInTheDocument()
  const put = api.mock.calls.find(([, init]) => init?.method === 'PUT')
  expect(put?.[1]?.headers).toMatchObject({ 'X-CSRF-TOKEN': 'profile-csrf' })
  expect(JSON.parse(put?.[1]?.body as string)).toEqual({ displayName: '更新後', biography: '新しい紹介\n次の行' })
})

it('必須・上限を項目の近くに表示し、不正入力は保存しない', async () => {
  const api = setup()
  const name = await screen.findByLabelText(/ユーザー名/)
  fireEvent.change(name, { target: { value: '  ' } })
  await userEvent.click(screen.getByRole('button', { name: '変更を保存' }))
  expect(screen.getByText('ユーザー名を入力してください。')).toBeInTheDocument()
  fireEvent.change(name, { target: { value: '名'.repeat(31) } })
  fireEvent.change(screen.getByLabelText(/自己紹介/), { target: { value: '文'.repeat(301) } })
  await userEvent.click(screen.getByRole('button', { name: '変更を保存' }))
  expect(screen.getByText('ユーザー名は30文字以内で入力してください。')).toBeInTheDocument()
  expect(screen.getByText('自己紹介は300文字以内で入力してください。')).toBeInTheDocument()
  expect(api.mock.calls.some(([, init]) => init?.method === 'PUT')).toBe(false)
})

it('保存失敗時は入力を残し、自己紹介を空にして再試行できる', async () => {
  const put = vi.fn().mockResolvedValueOnce(response({}, 500)).mockResolvedValueOnce(response({ displayName: '編集前', biography: null }))
  setup({ put })
  fireEvent.change(await screen.findByLabelText(/自己紹介/), { target: { value: '' } })
  await userEvent.click(screen.getByRole('button', { name: '変更を保存' }))
  expect(await screen.findByRole('alert')).toHaveTextContent('保存できませんでした')
  expect(screen.getByLabelText(/自己紹介/)).toHaveValue('')
  await userEvent.click(screen.getByRole('button', { name: '変更を保存' }))
  expect(await screen.findByText('プロフィールを更新しました。')).toBeInTheDocument()
  expect(put).toHaveBeenCalledTimes(2)
})

it('未ログインで直接開くとログイン後に編集へ戻る', async () => {
  setup({ anonymous: true })
  await screen.findByRole('button', { name: 'ログインする' })
  await userEvent.type(screen.getByLabelText('メールアドレス'), user.email)
  await userEvent.type(screen.getByLabelText('パスワード'), 'test-password')
  await userEvent.click(screen.getByRole('button', { name: 'ログインする' }))
  expect(await screen.findByLabelText(/ユーザー名/)).toHaveValue(initial.displayName)
  expect(window.location.pathname).toBe('/mypage/profile/edit')
})

it('キャンセルは未変更なら確認なしで戻り、変更中は拒否すれば入力を残す', async () => {
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
  setup()
  fireEvent.change(await screen.findByLabelText(/ユーザー名/), { target: { value: '入力中' } })
  await userEvent.click(screen.getByRole('link', { name: 'キャンセル' }))
  expect(screen.getByLabelText(/ユーザー名/)).toHaveValue('入力中')
  expect(confirm).toHaveBeenCalledTimes(1)
  fireEvent.change(screen.getByLabelText(/ユーザー名/), { target: { value: initial.displayName } })
  await userEvent.click(screen.getByRole('link', { name: 'キャンセル' }))
  expect(await screen.findByRole('heading', { name: 'マイページ' })).toBeInTheDocument()
  expect(confirm).toHaveBeenCalledTimes(1)
})

it('保存中は二重送信・キャンセル・ログアウトを止める', async () => {
  let resolve!: (value: Response) => void
  const pending = new Promise<Response>(done => { resolve = done })
  const api = setup({ put: () => pending })
  fireEvent.change(await screen.findByLabelText(/ユーザー名/), { target: { value: '保存中' } })
  await userEvent.click(screen.getByRole('button', { name: '変更を保存' }))
  expect(screen.getByRole('button', { name: '保存中…' })).toBeDisabled()
  fireEvent.submit(screen.getByRole('button', { name: '保存中…' }).closest('form')!)
  await userEvent.click(screen.getByRole('link', { name: 'キャンセル' }))
  await userEvent.click(screen.getByRole('button', { name: user.displayName }))
  await userEvent.click(screen.getByRole('button', { name: 'ログアウト' }))
  expect(api.mock.calls.filter(([, init]) => init?.method === 'PUT')).toHaveLength(1)
  expect(api.mock.calls.some(([url]) => url === '/api/auth/logout')).toBe(false)
  expect(window.location.pathname).toBe('/mypage/profile/edit')
  resolve(response({ displayName: '保存中', biography: initial.biography }))
  await screen.findByText('プロフィールを更新しました。')
})

it('取得失敗を再試行し、保存時の認証切れでも入力を保持する', async () => {
  const get = vi.fn().mockReturnValueOnce(response({}, 500)).mockReturnValue(response(initial))
  setup({ get, put: async () => response({}, 401) })
  await screen.findByRole('alert')
  await userEvent.click(screen.getByRole('button', { name: '再読み込み' }))
  fireEvent.change(await screen.findByLabelText(/ユーザー名/), { target: { value: '未保存' } })
  await userEvent.click(screen.getByRole('button', { name: '変更を保存' }))
  expect(await screen.findByRole('alert')).toHaveTextContent('ログインが切れました')
  expect(screen.getByLabelText(/ユーザー名/)).toHaveValue('未保存')
  await waitFor(() => expect(screen.getByRole('button', { name: '変更を保存' })).toBeDisabled())
})
