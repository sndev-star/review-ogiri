import { BrowserRouter, Link, Navigate, Route, Routes } from 'react-router-dom'
import { TopicListPage } from './TopicListPage'
import { TopicDetailPage } from './TopicDetailPage'
import { SiteHeader } from './TopicUI'

/** お題一覧とお題詳細をURLで切り替える。 */
export default function App() {
  return (
    <BrowserRouter>
      <SiteHeader />
      <Routes>
        <Route path="/" element={<Navigate to="/topics" replace />} />
        <Route path="/topics" element={<TopicListPage />} />
        <Route path="/topics/:id" element={<TopicDetailPage />} />
        <Route path="*" element={<Navigate to="/topics" replace />} />
      </Routes>
      <footer className="site-footer">
        <div><Link to="/topics">参考になった？</Link><span>レビューされないものを、レビューするサイト。</span></div>
      </footer>
    </BrowserRouter>
  )
}
