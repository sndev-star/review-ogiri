import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { expect, it, vi } from 'vitest'
import { SiteHeader } from './TopicUI'

const currentUser = { id: 'user', displayName: 'テストユーザー01', email: 'user@example.test', isAdmin: false }
function setup(onLogout = vi.fn(async () => {})) {
  render(<MemoryRouter><SiteHeader currentUser={currentUser} authLoading={false} onLogout={onLogout} />
    <Routes><Route path="/" element={null} /><Route path="/mypage" element={<h1>マイページ画面</h1>} /></Routes>
  </MemoryRouter>)
  return screen.getByRole('button', { name: currentUser.displayName })
}

it('ユーザー名で開閉し、マイページへ進むとメニューを閉じる', async () => {
  const trigger = setup()
  expect(trigger).toHaveAttribute('aria-expanded', 'false')
  expect(screen.queryByRole('link', { name: 'マイページ' })).not.toBeInTheDocument()
  expect(screen.queryByRole('button', { name: 'ログアウト' })).not.toBeInTheDocument()
  await userEvent.click(trigger)
  expect(trigger).toHaveAttribute('aria-expanded', 'true')
  await userEvent.click(trigger)
  expect(trigger).toHaveAttribute('aria-expanded', 'false')
  await userEvent.click(trigger)
  await userEvent.click(screen.getByRole('link', { name: 'マイページ' }))
  expect(screen.getByRole('heading', { name: 'マイページ画面' })).toBeInTheDocument()
  expect(screen.getByRole('button', { name: currentUser.displayName })).toHaveAttribute('aria-expanded', 'false')
})

it('外側のクリック・Esc・Tabで外へ移動したときに閉じる', async () => {
  const trigger = setup()
  await userEvent.click(trigger)
  await userEvent.click(document.body)
  expect(trigger).toHaveAttribute('aria-expanded', 'false')
  await userEvent.click(trigger)
  await userEvent.tab()
  expect(screen.getByRole('link', { name: 'マイページ' })).toHaveFocus()
  await userEvent.keyboard('{Escape}')
  expect(trigger).toHaveFocus()
  expect(trigger).toHaveAttribute('aria-expanded', 'false')
  await userEvent.keyboard('{Enter}')
  await userEvent.tab()
  await userEvent.tab()
  expect(screen.getByRole('button', { name: 'ログアウト' })).toHaveFocus()
  await userEvent.tab()
  expect(trigger).toHaveAttribute('aria-expanded', 'false')
})

it('ログアウト失敗を表示し、再試行できる', async () => {
  const logout = vi.fn().mockRejectedValueOnce(new Error('failed')).mockResolvedValueOnce(undefined)
  await userEvent.click(setup(logout))
  await userEvent.click(screen.getByRole('button', { name: 'ログアウト' }))
  expect(await screen.findByRole('alert')).toHaveTextContent('ログアウトできませんでした')
  await userEvent.click(screen.getByRole('button', { name: 'ログアウト' }))
  expect(logout).toHaveBeenCalledTimes(2)
})
