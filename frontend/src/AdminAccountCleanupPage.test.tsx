import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, expect, it, vi } from 'vitest'
import { AdminAccountCleanupPage } from './AdminAccountCleanupPage'

afterEach(() => { vi.unstubAllGlobals(); vi.restoreAllMocks() })

it('確認後に整理を実行し、実際の削除件数と更新後の対象件数を表示する', async () => {
  const endpoint = '/api/admin/unconfirmed-accounts'
  const cutoff = '2026-11-04T00:00:00Z'
  let count = 2
  const api = vi.fn<(url: string, init?: RequestInit) => Promise<Response>>(async url => {
    if (url === endpoint) return Response.json({ eligibleCount: count, cutoff })
    if (url === '/api/auth/csrf') return Response.json({ token: 'csrf' })
    if (url === endpoint + '/cleanup') {
      count = 0
      return Response.json({ deletedCount: 1 })
    }
    throw new Error('Unexpected request: ' + url)
  })
  vi.stubGlobal('fetch', api)
  vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValueOnce(true)
  render(<MemoryRouter><AdminAccountCleanupPage /></MemoryRouter>)
  expect(await screen.findByText('2 件')).toBeInTheDocument()
  const button = screen.getByRole('button', { name: '対象のアカウントを削除する' })
  await userEvent.click(button)
  expect(api.mock.calls.some(([url]) => url === endpoint + '/cleanup')).toBe(false)

  await userEvent.click(button)
  expect(await screen.findByText('1 件のアカウントを削除しました。')).toBeInTheDocument()
  expect(api).toHaveBeenCalledWith(endpoint + '/cleanup', expect.objectContaining({
    method: 'POST',
    headers: expect.objectContaining({ 'X-CSRF-TOKEN': 'csrf' }),
    body: JSON.stringify({ cutoff }),
  }))
  expect(await screen.findByText('0 件')).toBeInTheDocument()
  expect(button).toBeDisabled()
})
