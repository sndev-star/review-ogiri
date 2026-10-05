import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import App from './App'

const admin = { id: 'admin-1', displayName: '管理者', email: 'admin@example.test', isAdmin: true }
const image = new File(['image'], 'topic.png', { type: 'image/png' })

function response(body: unknown, status = 200): Response {
  return { ok: status >= 200 && status < 300, status, json: async () => body } as Response
}

beforeEach(() => {
  window.history.replaceState({}, '', '/admin/topics/new')
  Object.defineProperty(URL, 'createObjectURL', { configurable: true, value: vi.fn(() => 'blob:preview') })
  Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, value: vi.fn() })
})
afterEach(() => {
  vi.unstubAllGlobals()
  delete (URL as Partial<typeof URL>).createObjectURL
  delete (URL as Partial<typeof URL>).revokeObjectURL
})

it('管理者が画像とタグを登録し、管理一覧で新しいお題を確認できる', async () => {
  const fetchMock = vi.fn((url: string, options?: RequestInit) => {
    if (url === '/api/auth/me') return Promise.resolve(response(admin))
    if (url === '/api/auth/csrf') return Promise.resolve(response({ token: 'token' }))
    if (url === '/api/admin/topics') return Promise.resolve(response({ id: 1 }, 201))
    if (url === '/api/topics?page=1') return Promise.resolve(response({ items: [{
      id: 1, name: '行けたら行く', imageUrl: '/api/topics/1/image',
      tags: ['言葉'],
      createdAt: '2026-09-26T00:00:00Z', averageRating: null, reviewCount: 0,
    }], page: 1, pageSize: 24, totalCount: 1 }))
    throw new Error(`Unexpected request: ${url} ${options?.method ?? 'GET'}`)
  })
  vi.stubGlobal('fetch', fetchMock)

  render(<App />)
  await userEvent.type(await screen.findByLabelText(/お題名/), '  行けたら行く  ')
  await userEvent.upload(screen.getByLabelText(/お題画像/), image)
  expect(screen.getByAltText('選択したお題画像のプレビュー')).toHaveAttribute('src', 'blob:preview')
  await userEvent.type(screen.getByLabelText(/タグ/), '言葉')
  await userEvent.click(screen.getByRole('button', { name: '追加' }))
  expect(screen.getByText('#言葉')).toBeInTheDocument()
  await userEvent.click(screen.getByRole('button', { name: '登録する' }))

  expect(await screen.findByRole('status')).toHaveTextContent('お題を登録しました')
  expect(await screen.findByRole('heading', { name: '行けたら行く' })).toBeInTheDocument()
  expect(window.location.pathname).toBe('/admin/topics')
  expect(screen.getByRole('link', { name: '公開ページを見る' })).toHaveAttribute('href', '/topics/1')
  const call = fetchMock.mock.calls.find(([url]) => url === '/api/admin/topics')
  expect(call?.[1]?.headers).toMatchObject({ 'X-CSRF-TOKEN': 'token' })
  expect(call?.[1]?.body).toBeInstanceOf(FormData)
  const form = call?.[1]?.body as FormData
  expect(form.get('Name')).toBe('行けたら行く')
  expect(form.get('Image')).toBeInstanceOf(File)
  expect(form.getAll('Tags')).toEqual(['言葉'])
})

it('お題名欄でEnterを押しても登録せず、登録ボタンでは送信できる', async () => {
  const fetchMock = vi.fn((url: string) => Promise.resolve(url === '/api/auth/me' ? response(admin)
    : url === '/api/auth/csrf' ? response({ token: 'token' })
      : url === '/api/admin/topics' ? response({ id: 1 }, 201)
        : response({ items: [], page: 1, pageSize: 24, totalCount: 0 })))
  vi.stubGlobal('fetch', fetchMock)

  render(<App />)
  const nameInput = await screen.findByLabelText(/お題名/)
  await userEvent.type(nameInput, '重力')
  await userEvent.upload(screen.getByLabelText(/お題画像/), image)
  await userEvent.type(nameInput, '{Enter}')

  expect(window.location.pathname).toBe('/admin/topics/new')
  expect(fetchMock.mock.calls.map(([url]) => url)).toEqual(['/api/auth/me'])

  await userEvent.click(screen.getByRole('button', { name: '登録する' }))
  await waitFor(() => expect(fetchMock.mock.calls.some(([url]) => url === '/api/admin/topics')).toBe(true))
})

it('同名のお題は入力欄の近くにエラーを表示し、入力を保持する', async () => {
  vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(url === '/api/auth/me' ? response(admin)
    : url === '/api/auth/csrf' ? response({ token: 'token' })
      : response({ errors: { Name: ['同じ名前のお題が既にあります。'] } }, 409))))

  render(<App />)
  await userEvent.type(await screen.findByLabelText(/お題名/), '月曜日')
  await userEvent.upload(screen.getByLabelText(/お題画像/), image)
  await userEvent.click(screen.getByRole('button', { name: '登録する' }))

  expect(await screen.findByRole('alert')).toHaveTextContent('同じ名前のお題が既にあります。')
  expect(screen.getByLabelText(/お題名/)).toHaveValue('月曜日')
  expect(screen.getByRole('button', { name: '登録する' })).toBeEnabled()
})

it('管理者以外は直接URLを開いても登録フォームを使えない', async () => {
  vi.stubGlobal('fetch', vi.fn(() => Promise.resolve(response({ ...admin, isAdmin: false }))))
  render(<App />)
  await waitFor(() => expect(screen.getByRole('heading', { name: '管理者専用の画面です' })).toBeInTheDocument())
  expect(screen.queryByRole('button', { name: '登録する' })).not.toBeInTheDocument()
  expect(screen.queryByRole('link', { name: '管理画面' })).not.toBeInTheDocument()
})

it('入力不足は送信前に表示する', async () => {
  const fetchMock = vi.fn(() => Promise.resolve(response(admin)))
  vi.stubGlobal('fetch', fetchMock)
  render(<App />)
  await userEvent.click(await screen.findByRole('button', { name: '登録する' }))
  expect(screen.getByText('お題名を入力してください。')).toBeInTheDocument()
  expect(screen.getByText('お題画像を選択してください。')).toBeInTheDocument()
  expect(fetchMock).toHaveBeenCalledTimes(1)
})
