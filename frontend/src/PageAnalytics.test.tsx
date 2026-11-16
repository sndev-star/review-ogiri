import { StrictMode } from 'react'
import { act, render } from '@testing-library/react'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { createMemoryRouter, RouterProvider } from 'react-router-dom'
import { PageAnalytics } from './PageAnalytics'

const origin = 'https://sankouninatta.com'
const disableKey = 'ga-disable-G-SZSXKRTDJF'

beforeEach(() => {
  vi.stubEnv('PROD', true)
  vi.stubGlobal('location', new URL(origin))
  vi.spyOn(document, 'referrer', 'get').mockReturnValue('https://example.com/private?email=secret@example.com')
  document.title = '個人情報を含む投稿タイトル'
})

afterEach(() => {
  delete window.gtag
  delete window.dataLayer
  delete window[disableKey]
  document.querySelectorAll('script[src*="googletagmanager.com"]').forEach(script => script.remove())
  vi.restoreAllMocks()
  vi.unstubAllGlobals()
  vi.unstubAllEnvs()
})

function mount(path = '/topics') {
  const router = createMemoryRouter([{ path: '*', element: <PageAnalytics /> }], { initialEntries: [path] })
  render(<StrictMode><RouterProvider router={router} /></StrictMode>)
  return router
}

function commands() { return (window.dataLayer ?? []).map(command => Array.from(command)) }
function pageViews() { return commands().filter(command => command[0] === 'event' && command[1] === 'page_view') }
function scripts() { return document.querySelectorAll('script[src*="googletagmanager.com"]') }

it('StrictModeでも初回は1回だけ計測し、クエリ・投稿タイトル・参照元のパスを送信しない', () => {
  mount('/topics?email=secret@example.com#token')
  expect(scripts()).toHaveLength(1)
  expect(scripts()[0]).toHaveAttribute('src', 'https://www.googletagmanager.com/gtag/js?id=G-SZSXKRTDJF')
  expect(pageViews()).toEqual([['event', 'page_view', {
    page_location: `${origin}/topics`, page_title: 'お題一覧 | 参考になった？',
    page_referrer: 'https://example.com/', send_to: 'G-SZSXKRTDJF',
  }]])
  expect(commands()).toContainEqual(['config', 'G-SZSXKRTDJF', {
    send_page_view: false, allow_google_signals: false, allow_ad_personalization_signals: false,
  }])
  expect(JSON.stringify(commands())).not.toMatch(/secret|token|個人情報|private/)
})

it('画面遷移・ページ送り・戻る・進むを各1回計測し、前の安全なURLを参照元にする', async () => {
  const router = mount()
  await act(() => router.navigate('/topics/12?token=secret'))
  await act(() => router.navigate('/reviews/34'))
  await act(() => router.navigate('/reviews/34?page=2'))
  await act(() => router.navigate(-1))
  await act(() => router.navigate(1))
  expect(pageViews()).toHaveLength(6)
  expect(pageViews()[1][2]).toMatchObject({ page_location: `${origin}/topics/12`, page_referrer: `${origin}/topics` })
  expect(pageViews()[2][2]).toMatchObject({ page_title: 'レビュー詳細 | 参考になった？', page_referrer: `${origin}/topics/12` })
  expect(scripts()).toHaveLength(1)
  expect(JSON.stringify(commands())).not.toContain('secret')
})

it.each(['/admin/topics', '/login', '/register', '/confirm-email?email=a&token=b',
  '/reset-password?email=a&token=b', '/mypage', '/users/user-id', '/topics/1/reviews/new',
  '/reviews/1/edit', '/topics/secret@example.com', '/unknown'])('対象外の%sではタグを読み込まない', path => {
  mount(path)
  expect(scripts()).toHaveLength(0)
  expect(pageViews()).toHaveLength(0)
  expect(window[disableKey]).toBe(true)
})

it('公開画面から対象外へ移動すると送信を停止し、戻ると機密URLを参照元にせず再開する', async () => {
  const router = mount()
  await act(() => router.navigate('/reset-password?email=secret&token=secret'))
  expect(window[disableKey]).toBe(true)
  expect(pageViews()).toHaveLength(1)
  await act(() => router.navigate('/topics/1'))
  expect(window[disableKey]).toBe(false)
  expect(pageViews()[1][2]).toMatchObject({ page_referrer: '' })
  expect(JSON.stringify(commands())).not.toContain('secret')
  expect(scripts()).toHaveLength(1)
})

it('機密情報を含む同一サイトの参照元を初回計測にも含めない', async () => {
  vi.spyOn(document, 'referrer', 'get').mockReturnValue(`${origin}/confirm-email?token=secret`)
  const router = mount('/confirm-email?token=secret')
  await act(() => router.navigate('/topics'))
  expect(pageViews()[0][2]).toMatchObject({ page_referrer: '' })
})

it('開発モードでは送信しない', () => {
  vi.stubEnv('PROD', false)
  mount()
  expect(scripts()).toHaveLength(0)
  expect(commands()).toHaveLength(0)
})

it.each(['http://localhost:5174', 'http://sankouninatta.com', 'https://preview.example.com'])('本番ビルドでも%sでは送信しない', url => {
  vi.stubGlobal('location', new URL(url))
  mount()
  expect(scripts()).toHaveLength(0)
  expect(commands()).toHaveLength(0)
})
