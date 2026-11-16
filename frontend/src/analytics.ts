const measurementId = 'G-SZSXKRTDJF'
const publicOrigin = 'https://sankouninatta.com'

type Parameters = Record<string, string | boolean>
type Command = ['js', Date] | ['set', Parameters] | ['config', string, Parameters] | ['event', string, Parameters]

declare global {
  interface Window {
    dataLayer?: IArguments[]
    gtag?: (...command: Command) => void
    'ga-disable-G-SZSXKRTDJF'?: boolean
  }
}

function pageTitle(pathname: string): string | undefined {
  if (pathname === '/topics') return 'お題一覧'
  if (/^\/topics\/[1-9]\d*$/.test(pathname)) return 'お題詳細'
  if (/^\/reviews\/[1-9]\d*$/.test(pathname)) return 'レビュー詳細'
  if (pathname === '/terms') return '利用規約'
  if (pathname === '/privacy') return 'プライバシーポリシー'
}

function externalReferrer(): string {
  try {
    const url = new URL(document.referrer)
    // 外部サイトのパス・検索語・トークンも送信せず、流入元のオリジンだけを残す。
    return /^https?:$/.test(url.protocol) && url.origin !== publicOrigin ? `${url.origin}/` : ''
  } catch {
    return ''
  }
}

/** 本番の公開閲覧だけを計測する。送信値はDOMや任意のクエリから取得しない。 */
export function createPageTracker() {
  let initialized = false
  let previousPage: string | undefined
  let lastNavigation: string | undefined

  return (pathname: string, navigationKey: string) => {
    if (!import.meta.env.PROD || window.location.origin !== publicOrigin) return
    const title = pageTitle(pathname)
    // 一度読み込んだタグも、認証・管理・投稿などの対象外画面では送信を停止する。
    window['ga-disable-G-SZSXKRTDJF'] = title === undefined
    if (title === undefined) {
      previousPage = undefined
      lastNavigation = undefined
      return
    }
    // StrictModeのEffect再実行と同じ遷移の再描画による二重送信を防ぐ。
    if (lastNavigation === navigationKey) return
    const page = {
      page_location: `${publicOrigin}${pathname}`,
      page_title: `${title} | 参考になった？`,
      page_referrer: previousPage ?? (initialized ? '' : externalReferrer()),
    }
    if (!initialized) {
      window.dataLayer = window.dataLayer ?? []
      // Googleタグの標準形式であるArgumentsオブジェクトをキューへ入れる。
      window.gtag = function () {
        // eslint-disable-next-line prefer-rest-params -- Googleタグの標準キュー形式を維持する。
        window.dataLayer!.push(arguments)
      }
      window.gtag('js', new Date())
      window.gtag('set', page)
      window.gtag('config', measurementId, {
        send_page_view: false,
        allow_google_signals: false,
        allow_ad_personalization_signals: false,
      })
      const script = document.createElement('script')
      script.async = true
      script.referrerPolicy = 'origin'
      script.src = `https://www.googletagmanager.com/gtag/js?id=${measurementId}`
      document.head.append(script)
      initialized = true
    }
    // 自動のセッション・エンゲージメントイベントにも安全な値を適用する。
    window.gtag!('set', page)
    window.gtag!('event', 'page_view', { ...page, send_to: measurementId })
    previousPage = page.page_location
    lastNavigation = navigationKey
  }
}
