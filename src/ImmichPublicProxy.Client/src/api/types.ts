export interface ShareItem {
  id: string
  type: 'image' | 'video'
  mime?: string | null
  originalFileName?: string | null
  description?: string | null
  width: number
  height: number
  thumbnailUrl: string
  previewUrl: string
  originalUrl: string
  /** The file as uploaded; null when originalUrl gives that already. */
  unconvertedUrl?: string | null
  videoUrl?: string | null
}

export interface ShareResponse {
  key: string
  keyType: 'key' | 'slug'
  title?: string | null
  description?: string | null
  requiresPassword: boolean
  allowDownload: boolean
  allowDownloadAll: boolean
  offerOriginals: boolean
  items: ShareItem[]
}

export class ApiError extends Error {
  readonly status: number
  readonly code: string

  constructor(status: number, code: string, message?: string) {
    super(message ?? `${code} (${status})`)
    this.status = status
    this.code = code
  }
}
