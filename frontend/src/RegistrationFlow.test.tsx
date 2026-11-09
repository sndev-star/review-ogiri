import { StrictMode } from 'react'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import App from './App'

function response(body: unknown, status = 200): Response {
  return { ok: status >= 200 && status < 300, status, json: async () => body } as Response
}
function setup(handler?: (url: string, options?: RequestInit) => Promise<Response>) {
  const fetchMock = vi.fn((url: string, options?: RequestInit) => {
    if (url === '/api/auth/me') return Promise.resolve(response(null, 401))
    if (url === '/api/auth/csrf') return Promise.resolve(response({ token: 'test-csrf' }))
    if (handler) return handler(url, options)
    throw new Error('Unexpected request: ' + url)
  })
  vi.stubGlobal('fetch', fetchMock)
  return fetchMock
}
async function fill() {
  await waitFor(() => expect(screen.getByRole('button', { name: '新規登録' })).toBeEnabled())
  await userEvent.type(screen.getByLabelText('ユーザー名'), ' なまえ ')
  await userEvent.type(screen.getByLabelText('メールアドレス'), 'member@example.test')
  await userEvent.type(screen.getByLabelText('パスワード', { exact: true }), 'aaaaaaaa')
  await userEvent.type(screen.getByLabelText('パスワード（確認）'), 'aaaaaaaa')
  await userEvent.click(screen.getByRole('checkbox'))
}
beforeEach(() => window.history.replaceState({}, '', '/register'))
afterEach(() => vi.unstubAllGlobals())

it('ログイン画面のメールアドレスを引き継ぎ、再設定メールの共通案内を表示する', async () => {
  window.history.replaceState({}, '', '/login')
  const fetchMock = setup(() => Promise.resolve(response({ message: '再設定できるアカウントの場合、メールをお送りします。' })))
  render(<App />)
  await waitFor(() => expect(screen.getByLabelText('メールアドレス')).toBeEnabled())
  await userEvent.type(screen.getByLabelText('メールアドレス'), 'member@example.test')
  await userEvent.click(screen.getByRole('link', { name: 'パスワードをお忘れですか？' }))
  expect(screen.getByLabelText('メールアドレス')).toHaveValue('member@example.test')
  await userEvent.click(screen.getByRole('button', { name: '再設定メールを申請する' }))
  expect(await screen.findByText('再設定できるアカウントの場合、メールをお送りします。')).toBeInTheDocument()
  expect(fetchMock).toHaveBeenCalledWith('/api/auth/forgot-password', expect.objectContaining({
    body: JSON.stringify({ email: 'member@example.test' }),
    headers: expect.objectContaining({ 'X-CSRF-TOKEN': 'test-csrf' }),
  }))
  expect(screen.getByRole('link', { name: '確認メールを再発行する' })).toHaveAttribute('href', '/verify-email')
})

it('再設定トークンをURLから除き、確認入力が一致した時だけ送信する', async () => {
  window.history.replaceState({}, '', '/reset-password#userId=member&token=example')
  const fetchMock = setup(() => Promise.resolve(response({ message: 'パスワードを再設定しました。' })))
  render(<StrictMode><App /></StrictMode>)
  expect(window.location.hash).toBe('')
  const confirmation = screen.getByLabelText('新しいパスワード（確認）')
  const password = screen.getByLabelText('新しいパスワード（8〜64文字）')
  await userEvent.type(password, 'new-password')
  await userEvent.type(confirmation, 'different')
  expect(password).toHaveAttribute('type', 'password')
  expect(confirmation).toHaveAttribute('type', 'password')
  await userEvent.click(screen.getByRole('button', { name: '新しいパスワードを表示' }))
  expect(password).toHaveAttribute('type', 'text')
  expect(confirmation).toHaveAttribute('type', 'password')
  await userEvent.click(screen.getByRole('button', { name: '新しいパスワード（確認）を表示' }))
  await userEvent.click(screen.getByRole('button', { name: '新しいパスワードを隠す' }))
  expect(password).toHaveAttribute('type', 'password')
  expect(confirmation).toHaveAttribute('type', 'text')
  expect(password).toHaveValue('new-password')
  expect(confirmation).toHaveValue('different')
  expect(fetchMock.mock.calls.some(([url]) => url === '/api/auth/reset-password')).toBe(false)
  const submit = screen.getByRole('button', { name: 'パスワードを再設定する' })
  await userEvent.click(submit)
  expect(screen.getByRole('alert')).toHaveTextContent('パスワードが一致しません。')
  expect(fetchMock.mock.calls.some(([url]) => url === '/api/auth/reset-password')).toBe(false)
  await userEvent.clear(confirmation)
  await userEvent.type(confirmation, 'new-password')
  await userEvent.click(submit)
  expect(await screen.findByText('パスワードを再設定しました。')).toBeInTheDocument()
  expect(fetchMock).toHaveBeenCalledWith('/api/auth/reset-password', expect.objectContaining({
    body: JSON.stringify({ userId: 'member', token: 'example', password: 'new-password', passwordConfirmation: 'new-password' }),
  }))
  expect(screen.getByRole('link', { name: 'ログインへ' })).toHaveAttribute('href', '/login')
})

it('未ログインでもフッターからプライバシーポリシーを読み、利用規約へ移動できる', async () => {
  setup()
  render(<App />)
  const footer = screen.getByRole('navigation', { name: 'サイトの規約' })
  await userEvent.click(within(footer).getByRole('link', { name: 'プライバシーポリシー' }))
  expect(await screen.findByRole('heading', { level: 1, name: 'プライバシーポリシー' })).toBeInTheDocument()
  const policy = screen.getByRole('main', { name: 'プライバシーポリシー' })
  await userEvent.click(within(policy).getByRole('link', { name: '利用規約' }))
  expect(await screen.findByRole('heading', { level: 1, name: '利用規約' })).toBeInTheDocument()
})

it('入力不足と同意なしを項目付近に表示し、パスワードを独立して表示切り替えできる', async () => {
  const fetchMock = setup()
  render(<App />)
  await waitFor(() => expect(screen.getByRole('button', { name: '新規登録' })).toBeEnabled())
  await userEvent.click(screen.getByRole('button', { name: '新規登録' }))
  expect(screen.getAllByRole('alert')).toHaveLength(5)
  expect(fetchMock.mock.calls.some(([url]) => url === '/api/auth/register')).toBe(false)
  await userEvent.click(screen.getByRole('button', { name: 'パスワードを表示' }))
  expect(screen.getByLabelText('パスワード', { exact: true })).toHaveAttribute('type', 'text')
  expect(screen.getByLabelText('パスワード（確認）')).toHaveAttribute('type', 'password')
  expect(screen.getAllByRole('link', { name: '利用規約' })[0]).toHaveAttribute('href', '/terms')
  const privacyLink = within(screen.getByRole('main')).getByRole('link', { name: 'プライバシーポリシー' })
  expect(privacyLink).toHaveAttribute('href', '/privacy')
  expect(privacyLink).toHaveAttribute('target', '_blank')
})

it('登録中は二重送信を防ぎ、CSRF付き登録後にメール送信なしの確認URLを案内する', async () => {
  let release: (value: Response) => void = () => {}
  const fetchMock = setup(() => new Promise<Response>(resolve => { release = resolve }))
  render(<App />)
  await fill()
  await userEvent.click(screen.getByRole('button', { name: '新規登録' }))
  await waitFor(() => expect(screen.getByRole('button', { name: '登録中…' })).toBeDisabled())
  expect(screen.getByLabelText('ユーザー名')).toBeDisabled()
  const call = fetchMock.mock.calls.find(([url]) => url === '/api/auth/register')
  expect(call?.[1]?.headers).toMatchObject({ 'X-CSRF-TOKEN': 'test-csrf' })
  expect(JSON.parse(call?.[1]?.body as string)).toMatchObject({ displayName: 'なまえ', acceptedPolicies: true })
  release(response({ localConfirmationUrl: '/confirm-email#userId=test&token=token', message: 'メールは送信していません。' }, 201))
  expect(await screen.findByRole('heading', { name: 'メールアドレス確認' })).toBeInTheDocument()
  expect(screen.getByText('メールは送信していません。')).toBeInTheDocument()
  expect(screen.getByRole('link', { name: 'ローカル開発用の確認リンクを開く →' })).toHaveAttribute('href', '/confirm-email#userId=test&token=token')
  expect(screen.getByLabelText('確認するメールアドレス')).toHaveValue('member@example.test')
  expect(JSON.stringify(window.history.state)).not.toContain('aaaaaaaa')
})

it('APIのメール重複エラーを入力欄に表示して入力を維持する', async () => {
  setup(() => Promise.resolve(response({ errors: { email: ['このメールアドレスはすでに登録されています。'] } }, 409)))
  render(<App />)
  await fill()
  await userEvent.click(screen.getByRole('button', { name: '新規登録' }))
  expect(await screen.findByRole('alert')).toHaveTextContent('すでに登録されています')
  expect(screen.getByLabelText('メールアドレス')).toHaveAttribute('aria-invalid', 'true')
  expect(screen.getByLabelText('ユーザー名')).toHaveValue(' なまえ ')
})

it('確認リンクを一度だけPOSTし成功後に履歴のトークンを除去してログインへ誘導する', async () => {
  window.history.replaceState({}, '', '/confirm-email#userId=test&token=confirmation-token')
  const fetchMock = setup(() => Promise.resolve(response({ message: 'メールアドレスの確認が完了しました。' })))
  render(<StrictMode><App /></StrictMode>)
  expect(await screen.findByText('メールアドレスの確認が完了しました。')).toBeInTheDocument()
  const calls = fetchMock.mock.calls.filter(([url]) => url === '/api/auth/confirm-email')
  expect(calls).toHaveLength(1)
  expect(JSON.parse(calls[0][1]?.body as string)).toEqual({ userId: 'test', token: 'confirmation-token' })
  expect(window.location.hash).toBe('')
  expect(screen.getByRole('link', { name: 'ログインへ' })).toHaveAttribute('href', '/login')
})

it('期限切れを表示して再発行へ誘導し、再発行制限の理由を表示する', async () => {
  window.history.replaceState({}, '', '/confirm-email#userId=test&token=expired')
  setup(url => Promise.resolve(url === '/api/auth/confirm-email'
    ? response({ message: '確認リンクが無効、期限切れ、または使用済みです。' }, 400)
    : response({ message: '60秒以上おいてから、もう一度お試しください。' }, 429)))
  render(<App />)
  expect(await screen.findByRole('alert')).toHaveTextContent('期限切れ')
  await userEvent.click(screen.getByRole('link', { name: '確認リンクを再発行する' }))
  await userEvent.type(screen.getByLabelText('確認するメールアドレス'), 'member@example.test')
  await userEvent.click(screen.getByRole('button', { name: '確認リンクを再発行する' }))
  expect(await screen.findByRole('alert')).toHaveTextContent('60秒以上')
})

it('未確認ログインには確認が必要な案内とメールを引き継ぐ再発行導線を表示する', async () => {
  window.history.replaceState({}, '', '/login')
  setup(() => Promise.resolve(response({ code: 'EMAIL_UNCONFIRMED' }, 401)))
  render(<App />)
  await waitFor(() => expect(screen.getByRole('button', { name: 'ログインする' })).toBeEnabled())
  await userEvent.type(screen.getByLabelText('メールアドレス'), 'member@example.test')
  await userEvent.type(screen.getByLabelText('パスワード'), 'aaaaaaaa')
  await userEvent.click(screen.getByRole('button', { name: 'ログインする' }))
  expect(await screen.findByRole('alert')).toHaveTextContent('メールアドレスの確認が必要です')
  await userEvent.click(screen.getByRole('link', { name: '確認リンクを再発行する' }))
  expect(screen.getByLabelText('確認するメールアドレス')).toHaveValue('member@example.test')
})
