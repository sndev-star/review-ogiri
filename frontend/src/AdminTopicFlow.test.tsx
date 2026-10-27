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
    if (url === '/api/admin/topics?page=1') return Promise.resolve(response({ items: [{
      id: 1, name: '行けたら行く', imageUrl: '/api/topics/1/image',
      tags: ['言葉'], isPublished: true,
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

const editable = { id: 1, name: '重力', imageUrl: '/api/topics/1/image', tags: ['自然'], version: 'version-1', isPublished: true }

function mockEdit(status = 204, errors: Record<string, readonly string[]> = {}, topic = editable) {
  const mock = vi.fn((url: string, options?: RequestInit) => {
    if (url === '/api/auth/me') return Promise.resolve(response(admin))
    if (url === '/api/auth/csrf') return Promise.resolve(response({ token: 'token' }))
    if (url === '/api/admin/topics/1' && options?.method === 'PUT') return Promise.resolve(response({ errors }, status))
    if (url === '/api/admin/topics/1') return Promise.resolve(response(topic))
    if (url === '/api/admin/topics?page=1') return Promise.resolve(response({ items: [{ ...topic, createdAt: '2026-10-01', reviewCount: 0 }], page: 1, pageSize: 24, totalCount: 1 }))
    throw new Error('Unexpected request ' + url)
  })
  vi.stubGlobal('fetch', mock)
  return mock
}

it('管理一覧から編集し、画像を選ばずお題名とタグを保存できる', async () => {
  window.history.replaceState({}, '', '/admin/topics')
  const mock = mockEdit()
  render(<App />)
  await userEvent.click(await screen.findByRole('link', { name: '重力を編集' }))
  const name = await screen.findByLabelText(/お題名/)
  expect(name).toHaveValue('重力')
  expect(screen.getByAltText('現在のお題画像')).toHaveAttribute('src', editable.imageUrl)
  expect(screen.getByRole('button', { name: '変更を保存する' })).toBeDisabled()
  await userEvent.clear(name)
  await userEvent.type(name, '無重力')
  await userEvent.click(screen.getByRole('button', { name: '自然を削除' }))
  await userEvent.type(screen.getByLabelText(/タグ/), '宇宙')
  await userEvent.click(screen.getByRole('button', { name: '変更を保存する' }))
  expect(await screen.findByRole('status')).toHaveTextContent('お題を更新しました')
  const options = mock.mock.calls.find(([, options]) => options?.method === 'PUT')?.[1]
  const form = options?.body as FormData
  expect(form.get('Name')).toBe('無重力')
  expect(form.get('Image')).toBeNull()
  expect(form.getAll('Tags')).toEqual(['宇宙'])
  expect(form.get('ExpectedVersion')).toBe(editable.version)
  expect(options?.headers).toMatchObject({ 'X-CSRF-TOKEN': 'token' })
})

it('編集で画像を選び直すとプレビューして差し替え画像を送信する', async () => {
  window.history.replaceState({}, '', '/admin/topics/1/edit')
  const mock = mockEdit()
  render(<App />)
  await userEvent.upload(await screen.findByLabelText(/お題画像/), image)
  expect(screen.getByAltText('選択したお題画像のプレビュー')).toHaveAttribute('src', 'blob:preview')
  await userEvent.click(screen.getByRole('button', { name: '画像の変更を取り消す' }))
  expect(screen.getByAltText('現在のお題画像')).toBeInTheDocument()
  expect(screen.getByRole('button', { name: '変更を保存する' })).toBeDisabled()
  await userEvent.upload(screen.getByLabelText(/お題画像/), image)
  await userEvent.click(screen.getByRole('button', { name: '変更を保存する' }))
  await screen.findByRole('status')
  const form = mock.mock.calls.find(([, options]) => options?.method === 'PUT')?.[1]?.body as FormData
  expect(form.get('Image')).toBeInstanceOf(File)
})

it.each([
  [409, { Name: ['同じ名前のお題が既にあります。'] }, '同じ名前のお題が既にあります。', false],
  [409, { ExpectedVersion: ['別の画面で更新されています。'] }, '別の画面で更新されています。', true],
  [401, {}, 'ログインが切れました。', true],
  [404, {}, 'お題が見つかりません。', true],
] as const)('編集保存のエラー%sでも入力を保持する（%s）', async (status, errors, message, disabled) => {
  window.history.replaceState({}, '', '/admin/topics/1/edit')
  mockEdit(status, errors)
  render(<App />)
  await userEvent.type(await screen.findByLabelText(/お題名/), '変更')
  await userEvent.click(screen.getByRole('button', { name: '変更を保存する' }))
  expect(await screen.findByRole('alert')).toHaveTextContent(message)
  expect(screen.getByLabelText(/お題名/)).toHaveValue('重力変更')
  expect(screen.getByRole('button', { name: '変更を保存する' })).toHaveProperty('disabled', disabled)
})

it('編集内容がある場合、キャンセルとログアウトを拒否すれば入力を保持する', async () => {
  window.history.replaceState({}, '', '/admin/topics/1/edit')
  const mock = mockEdit()
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
  try {
    render(<App />)
    await userEvent.type(await screen.findByLabelText(/お題名/), '変更')
    await userEvent.click(screen.getByRole('link', { name: 'キャンセル' }))
    expect(window.location.pathname).toBe('/admin/topics/1/edit')
    await userEvent.click(screen.getByRole('button', { name: admin.displayName }))
    await userEvent.click(screen.getByRole('button', { name: 'ログアウト' }))
    expect(mock.mock.calls.some(([url]) => url === '/api/auth/logout')).toBe(false)
    expect(screen.getByLabelText(/お題名/)).toHaveValue('重力変更')
    expect(confirm).toHaveBeenCalledTimes(2)
  } finally { confirm.mockRestore() }
})

it('一般ユーザーは編集URLでも編集用APIを呼ばない', async () => {
  window.history.replaceState({}, '', '/admin/topics/1/edit')
  const mock = vi.fn(() => Promise.resolve(response({ ...admin, isAdmin: false })))
  vi.stubGlobal('fetch', mock)
  render(<App />)
  await screen.findByRole('heading', { name: '管理者専用の画面です' })
  expect(mock).toHaveBeenCalledTimes(1)
  expect(screen.queryByLabelText(/お題名/)).not.toBeInTheDocument()
})

it('編集対象が削除済みならフォームを表示しない', async () => {
  window.history.replaceState({}, '', '/admin/topics/1/edit')
  vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(url === '/api/auth/me' ? response(admin) : response({}, 404))))
  render(<App />)
  await screen.findByText('お題が見つかりません。')
  expect(screen.queryByRole('button', { name: '変更を保存する' })).not.toBeInTheDocument()
})

it('編集用データの取得に失敗したらフォームを表示せず再読み込みを案内する', async () => {
  window.history.replaceState({}, '', '/admin/topics/1/edit')
  vi.stubGlobal('fetch', vi.fn((url: string) => url === '/api/auth/me'
    ? Promise.resolve(response(admin)) : Promise.reject(new Error('offline'))))
  render(<App />)
  expect(await screen.findByRole('alert')).toHaveTextContent('お題を読み込めませんでした。')
  expect(screen.getByRole('button', { name: '再読み込み' })).toBeInTheDocument()
  expect(screen.queryByLabelText(/お題名/)).not.toBeInTheDocument()
})

it('編集保存中は二重送信と離脱を止める', async () => {
  window.history.replaceState({}, '', '/admin/topics/1/edit')
  let complete!: (value: Response) => void
  const put = new Promise<Response>(resolve => { complete = resolve })
  const mock = vi.fn((url: string, options?: RequestInit) => url === '/api/auth/me'
    ? Promise.resolve(response(admin)) : url === '/api/auth/csrf'
      ? Promise.resolve(response({ token: 'token' })) : options?.method === 'PUT'
        ? put : url === '/api/admin/topics/1' ? Promise.resolve(response(editable))
          : Promise.resolve(response({ items: [], totalCount: 0, page: 1, pageSize: 24 })))
  vi.stubGlobal('fetch', mock)
  render(<App />)
  await userEvent.type(await screen.findByLabelText(/お題名/), '変更')
  await userEvent.dblClick(screen.getByRole('button', { name: '変更を保存する' }))
  expect(screen.getByRole('button', { name: '保存中…' })).toBeDisabled()
  await userEvent.click(screen.getByRole('link', { name: 'お題一覧' }))
  expect(window.location.pathname).toBe('/admin/topics/1/edit')
  expect(mock.mock.calls.filter(([, options]) => options?.method === 'PUT')).toHaveLength(1)
  complete(response(null, 204))
  await screen.findByRole('status')
})

it.each([false, true])('新規登録の公開スイッチは初期値オフで、保存した公開状態%sを管理一覧に表示する', async isPublished => {
  const mock = vi.fn((url: string, options?: RequestInit) => Promise.resolve(url === '/api/auth/me' ? response(admin)
    : url === '/api/auth/csrf' ? response({ token: 'token' })
      : url === '/api/admin/topics' && options?.method === 'POST' ? response({ id: 1 }, 201)
        : response({ items: [{ ...editable, isPublished, createdAt: '2026-10-01', reviewCount: 0 }], totalCount: 1, page: 1, pageSize: 24 })))
  vi.stubGlobal('fetch', mock)
  render(<App />)
  const toggle = await screen.findByRole('switch', { name: '公開する' })
  expect(toggle).not.toBeChecked()
  if (isPublished) await userEvent.click(toggle)
  await userEvent.type(screen.getByLabelText(/お題名/), '重力')
  await userEvent.upload(screen.getByLabelText(/お題画像/), image)
  await userEvent.click(screen.getByRole('button', { name: '登録する' }))
  await screen.findByRole('heading', { name: '重力' })
  expect(screen.getByText(isPublished ? '公開中' : '非公開')).toBeInTheDocument()
  if (isPublished) expect(screen.getByRole('link', { name: '公開ページを見る' })).toHaveAttribute('href', '/topics/1')
  else expect(screen.queryByRole('link', { name: '公開ページを見る' })).not.toBeInTheDocument()
  // 管理一覧は公開用APIと分離し、非公開の内容も取得できる。
  expect(mock.mock.calls.some(([url]) => url === '/api/admin/topics?page=1')).toBe(true)
  const form = mock.mock.calls.find(([url]) => url === '/api/admin/topics')?.[1]?.body as FormData
  expect(form.get('IsPublished')).toBe(String(isPublished))
})

it.each([false, true])('編集は保存済みの公開状態%sを表示し、スイッチだけの変更も保存する', async isPublished => {
  window.history.replaceState({}, '', '/admin/topics/1/edit')
  const mock = mockEdit(204, {}, { ...editable, isPublished })
  render(<App />)
  const toggle = await screen.findByRole('switch', { name: '公開する' })
  expect(toggle).toHaveProperty('checked', isPublished)
  expect(screen.getByRole('button', { name: '変更を保存する' })).toBeDisabled()
  await userEvent.click(toggle)
  await userEvent.click(screen.getByRole('button', { name: '変更を保存する' }))
  await screen.findByRole('status')
  const form = mock.mock.calls.find(([, options]) => options?.method === 'PUT')?.[1]?.body as FormData
  expect(form.get('IsPublished')).toBe(String(!isPublished))
  expect(form.get('Name')).toBe(editable.name)
  expect(form.get('Image')).toBeNull()
  expect(form.getAll('Tags')).toEqual(editable.tags)
})

it('公開スイッチだけの変更でも離脱確認を行い、競合時は状態を保持する', async () => {
  window.history.replaceState({}, '', '/admin/topics/1/edit')
  mockEdit(409, { ExpectedVersion: ['別の画面で更新されています。'] })
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
  try {
    render(<App />)
    await userEvent.click(await screen.findByRole('switch', { name: '公開する' }))
    await userEvent.click(screen.getByRole('link', { name: 'キャンセル' }))
    expect(confirm).toHaveBeenCalledTimes(1)
    expect(window.location.pathname).toBe('/admin/topics/1/edit')
    await userEvent.click(screen.getByRole('button', { name: '変更を保存する' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('別の画面で更新されています。')
    expect(screen.getByRole('switch', { name: '公開する' })).not.toBeChecked()
    expect(screen.getByRole('button', { name: '変更を保存する' })).toBeDisabled()
  } finally { confirm.mockRestore() }
})
