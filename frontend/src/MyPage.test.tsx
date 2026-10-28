import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import App from './App'

const user = { id: 'self', displayName: '自分', email: 'self@example.test', isAdmin: false }
const profile = { displayName: '自分', biography: 'こんにちは\nよろしくお願いします', reviewCount: 12 }
function response(body: unknown, status = 200) {
  return { ok: status < 400, status, json: async () => body } as Response
}
beforeEach(() => window.history.replaceState({}, '', '/mypage'))
afterEach(() => vi.unstubAllGlobals())

it('本人のプロフィールと投稿件数・公開プロフィールへのリンクを表示する', async () => {
  vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(response(url === '/api/auth/me' ? user : profile))))
  render(<App />)
  expect(await screen.findByText('12件')).toBeInTheDocument()
  expect(screen.getByText('ユーザー名：')).toBeInTheDocument()
  expect(screen.getByText('自己紹介：')).toBeInTheDocument()
  expect(screen.getByText(/こんにちは/)).toHaveTextContent('よろしくお願いします')
  expect(screen.getByRole('link', { name: 'プロフィール編集' })).toHaveAttribute('href', '/mypage/profile/edit')
  expect(screen.getByRole('link', { name: '投稿したレビューを見る' })).toHaveAttribute('href', '/users/self')
  for (const name of ['アカウント設定']) {
    const link = screen.getByRole('link', { name })
    expect(link).toHaveAttribute('aria-disabled', 'true')
    expect(link).not.toHaveAttribute('href')
    await userEvent.click(link)
    expect(window.location.pathname).toBe('/mypage')
  }
})

it('未ログインはログイン画面へ移り、ログイン後はマイページへ戻る', async () => {
  vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(
    url === '/api/auth/me' ? response(null, 401) : url === '/api/auth/csrf' ? response({ token: 'token' })
      : url === '/api/auth/login' ? response(user) : response(profile))))
  render(<App />)
  await screen.findByRole('button', { name: 'ログインする' })
  expect(screen.queryByRole('link', { name: 'マイページ' })).not.toBeInTheDocument()
  await userEvent.type(screen.getByLabelText('メールアドレス'), user.email)
  await userEvent.type(screen.getByLabelText('パスワード'), 'test-password')
  await userEvent.click(screen.getByRole('button', { name: 'ログインする' }))
  expect(await screen.findByText('12件')).toBeInTheDocument()
  expect(window.location.pathname).toBe('/mypage')
})

it('取得失敗を再試行でき、自己紹介なし・投稿0件も表示する', async () => {
  let attempts = 0
  vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(url === '/api/auth/me' ? response(user)
    : ++attempts === 1 ? response(null, 500) : response({ ...profile, biography: null, reviewCount: 0 }))))
  render(<App />)
  await screen.findByRole('alert')
  await userEvent.click(screen.getByRole('button', { name: '再読み込み' }))
  expect(await screen.findByText('0件')).toBeInTheDocument()
  expect(screen.getByText('入力されていません')).toBeInTheDocument()
})

it('APIで認証切れになった場合はログイン画面を表示してループしない', async () => {
  vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(url === '/api/auth/me' ? response(user) : response(null, 401))))
  render(<App />)
  await screen.findByRole('button', { name: 'ログインする' })
  await waitFor(() => expect(window.location.pathname).toBe('/login'))
})
