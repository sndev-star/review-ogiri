import { useEffect } from 'react'
import { useLocation } from 'react-router-dom'

type Metadata = {
  title: string
  description: string
  url: string
  image: { url: string; alt: string; type: string; width: number; height: number }
  noIndex: boolean
  includeOgp: boolean
}

function clearMetadata() {
  document.head.querySelectorAll('meta[data-page-metadata]').forEach(node => node.remove())
}

function applyMetadata(value: Metadata) {
  clearMetadata()
  document.title = value.title
  function meta(attribute: 'name' | 'property', key: string, content: string) {
    const element = document.createElement('meta')
    element.setAttribute(attribute, key)
    // HTML文字列として扱わず、投稿者の入力も属性値として設定する。
    element.content = content
    element.dataset.pageMetadata = ''
    document.head.append(element)
  }
  meta('name', 'description', value.description)
  if (value.noIndex) meta('name', 'robots', 'noindex')
  if (!value.includeOgp) return
  const properties = {
    'og:site_name': '参考になった？', 'og:locale': 'ja_JP', 'og:type': 'website',
    'og:title': value.title, 'og:description': value.description, 'og:url': value.url,
    'og:image': value.image.url, 'og:image:alt': value.image.alt, 'og:image:type': value.image.type,
    'og:image:width': String(value.image.width), 'og:image:height': String(value.image.height),
  }
  Object.entries(properties).forEach(([key, content]) => meta('property', key, content))
  meta('name', 'twitter:card', 'summary_large_image')
  meta('name', 'twitter:title', value.title)
  meta('name', 'twitter:description', value.description)
  meta('name', 'twitter:image', value.image.url)
  meta('name', 'twitter:image:alt', value.image.alt)
}

function applyFallback() {
  applyMetadata({
    title: '参考になった？', description: '', url: '',
    image: { url: '', alt: '', type: '', width: 0, height: 0 },
    noIndex: true, includeOgp: false,
  })
}

/** 初回HTMLと同じAPIを使い、SPA内の移動・戻る操作でもheadを更新する。 */
export function PageMetadata() {
  const { pathname, search, key } = useLocation()
  useEffect(() => {
    const controller = new AbortController()
    // 初回HTMLは取得完了まで保持し、別画面へ移動するときは前の投稿内容を残さない。
    const initialPath = document.documentElement.dataset.metadataPath
    if (initialPath !== undefined && initialPath !== pathname) {
      applyFallback()
    }
    document.documentElement.dataset.metadataPath = pathname
    Promise.resolve().then(() => fetch(`/api/page-metadata?path=${encodeURIComponent(pathname)}`, { signal: controller.signal }))
      .then(async response => {
        if (!response.ok && response.status !== 404) throw new Error('Metadata unavailable')
        return await response.json() as Metadata
      })
      .then(value => { if (!controller.signal.aborted) applyMetadata(value) })
      .catch(() => {
        if (controller.signal.aborted) return
        applyFallback()
      })
    return () => controller.abort()
  }, [pathname, search, key])
  return null
}
