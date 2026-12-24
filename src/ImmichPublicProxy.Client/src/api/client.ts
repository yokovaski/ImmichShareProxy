import { ApiError, type ShareResponse } from './types'

async function asJsonOrThrow<T>(res: Response): Promise<T> {
  const contentType = res.headers.get('content-type') ?? ''
  const isJson = contentType.includes('application/json')
  const body = isJson ? await res.json().catch(() => null) : null

  if (!res.ok) {
    const code = body?.error ?? `http_${res.status}`
    throw new ApiError(res.status, code, body?.message)
  }
  if (!body) {
    throw new ApiError(res.status, 'invalid_response', 'Expected JSON response')
  }
  return body as T
}

export async function fetchShare(
  key: string,
  keyType: 'key' | 'slug' = 'key',
  signal?: AbortSignal,
): Promise<ShareResponse> {
  const path = keyType === 'slug' ? `/api/s/${encodeURIComponent(key)}` : `/api/share/${encodeURIComponent(key)}`
  const res = await fetch(path, {
    credentials: 'same-origin',
    headers: { Accept: 'application/json' },
    signal,
  })
  return asJsonOrThrow<ShareResponse>(res)
}

export async function unlockShare(
  key: string,
  password: string,
  keyType: 'key' | 'slug' = 'key',
  signal?: AbortSignal,
): Promise<void> {
  const res = await fetch('/share/unlock', {
    method: 'POST',
    credentials: 'same-origin',
    headers: {
      'Content-Type': 'application/json',
      Accept: 'application/json',
    },
    body: JSON.stringify({ key, password, keyType }),
    signal,
  })
  if (!res.ok) {
    const body = await res.json().catch(() => null)
    throw new ApiError(res.status, body?.error ?? `http_${res.status}`)
  }
}

export function downloadAllUrl(key: string, keyType: 'key' | 'slug' = 'key', originals = false): string {
  const url = keyType === 'slug'
    ? `/s/${encodeURIComponent(key)}/download`
    : `/share/${encodeURIComponent(key)}/download`
  return originals ? `${url}?format=original` : url
}
