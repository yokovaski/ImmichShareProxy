<script setup lang="ts">
import { onBeforeUnmount, onMounted, watch } from 'vue'
import PhotoSwipeLightbox from 'photoswipe/lightbox'
import PhotoSwipeVideoPlugin from 'photoswipe-video-plugin'
import 'photoswipe/style.css'
import type { ShareItem } from '../api/types'

const downloadIcon =
  '<path d="M20.5 14.3 17.1 18V10h-2.2v8l-3.4-3.7-1.6 1.4 6.1 6.6 6.1-6.6ZM23.9 23H10.1v2h13.8Z"/>'

const props = defineProps<{
  items: ShareItem[]
  galleryId: string
  initialSlide?: number
}>()

const emit = defineEmits<{
  (e: 'lightbox-open'): void
}>()

let lightbox: PhotoSwipeLightbox | null = null

function buildLightbox() {
  // PhotoSwipe rebuilds slide data from anchor `data-pswp-*` attrs on click, so a constructor
  // `dataSource` array is ignored for gallery clicks. All slide data must live on the DOM.
  const instance = new PhotoSwipeLightbox({
    gallery: `#${props.galleryId}`,
    children: 'a.psw-item',
    pswpModule: () => import('photoswipe'),
    bgOpacity: 0.95,
    showHideAnimationType: 'fade',
  })

  new PhotoSwipeVideoPlugin(instance, {})

  // Carry our custom per-item fields (download URL + filename + video src) from data-attrs into slide data.
  instance.addFilter('domItemData', (itemData, _element, linkEl) => {
    if (linkEl) {
      const dl = linkEl.dataset.pswpDownloadUrl
      const un = linkEl.dataset.pswpUnconvertedUrl
      const fn = linkEl.dataset.pswpFilename
      const vs = linkEl.dataset.pswpVideoSrc
      if (dl) (itemData as Record<string, unknown>).downloadUrl = dl
      if (un) (itemData as Record<string, unknown>).unconvertedUrl = un
      if (fn) (itemData as Record<string, unknown>).originalFileName = fn
      if (vs) (itemData as Record<string, unknown>).videoSrc = vs
    }
    return itemData
  })

  instance.on('uiRegister', () => {
    instance.pswp?.ui?.registerElement({
      name: 'download-button',
      title: 'Download',
      order: 8,
      isButton: true,
      tagName: 'a',
      html: {
        isCustomSVG: true,
        inner:
          '<path d="M20.5 14.3 17.1 18V10h-2.2v8l-3.4-3.7-1.6 1.4 6.1 6.6 6.1-6.6ZM23.9 23H10.1v2h13.8Z" id="pswp__icn-download"/>',
        outlineID: 'pswp__icn-download',
      },
      onInit: (el, pswp) => {
        el.setAttribute('download', '')
        el.setAttribute('target', '_blank')
        el.setAttribute('rel', 'noopener')
        pswp.on('change', () => {
          const data = pswp.currSlide?.data as any
          if (data?.downloadUrl) {
            el.setAttribute('href', data.downloadUrl)
          }
          if (data?.originalFileName) {
            el.setAttribute('download', data.originalFileName)
          }
          else {
            el.setAttribute('download', '')
          }
        })
      },
    })

    instance.pswp?.ui?.registerElement({
      name: 'download-unconverted',
      className: 'pswp-download-unconverted',
      title: 'Download the original file',
      order: 9,
      isButton: true,
      tagName: 'a',
      // PhotoSwipe's own icons are square, so this repeats its markup: the shape, and a copy behind it as outline.
      // The fixed text length keeps it inside the drawing with any font.
      html:
        '<svg aria-hidden="true" class="pswp__icn" viewBox="0 0 92 32" width="92" height="32">'
        + '<use class="pswp__icn-shadow" href="#pswp__icn-download-unconverted"/>'
        + `<g id="pswp__icn-download-unconverted">${downloadIcon}<text x="29" y="23" textLength="58" lengthAdjust="spacingAndGlyphs">Original</text></g></svg>`,
      onInit: (el, pswp) => {
        el.setAttribute('download', '')
        el.setAttribute('target', '_blank')
        el.setAttribute('rel', 'noopener')
        pswp.on('change', () => {
          const url = (pswp.currSlide?.data as any)?.unconvertedUrl
          el.style.display = url ? '' : 'none'
          if (url) el.setAttribute('href', url)
        })
      },
    })
  })

  instance.on('beforeOpen', () => emit('lightbox-open'))

  instance.init()
  return instance
}

function rebuild() {
  lightbox?.destroy()
  lightbox = buildLightbox()
}

onMounted(rebuild)
onBeforeUnmount(() => lightbox?.destroy())

watch(() => props.items, rebuild, { deep: false })
</script>

<template>
  <div :id="galleryId" class="grid gap-1 grid-cols-3 sm:grid-cols-4 md:grid-cols-5 lg:grid-cols-6 xl:grid-cols-8">
    <a
      v-for="(item, index) in items"
      :key="item.id"
      :href="item.type === 'video' ? (item.videoUrl ?? item.originalUrl) : item.previewUrl"
      :data-pswp-src="item.type === 'video' ? undefined : item.previewUrl"
      :data-pswp-type="item.type === 'video' ? 'video' : undefined"
      :data-pswp-video-src="item.type === 'video' ? (item.videoUrl ?? item.originalUrl) : undefined"
      :data-pswp-width="item.width"
      :data-pswp-height="item.height"
      :data-pswp-index="index"
      :data-pswp-download-url="item.originalUrl"
      :data-pswp-unconverted-url="item.unconvertedUrl ?? undefined"
      :data-pswp-filename="item.originalFileName ?? undefined"
      class="psw-item relative block aspect-square overflow-hidden bg-neutral-900 rounded-sm"
    >
      <img
        :src="item.thumbnailUrl"
        :alt="item.description ?? item.originalFileName ?? ''"
        loading="lazy"
        decoding="async"
        class="h-full w-full object-cover transition-opacity duration-200"
        @error="(e) => ((e.currentTarget as HTMLImageElement).style.opacity = '0.2')"
      >
      <span
        v-if="item.type === 'video'"
        class="pointer-events-none absolute inset-0 flex items-center justify-center"
        aria-label="video"
      >
        <svg
          width="48"
          height="48"
          viewBox="0 0 24 24"
          aria-hidden="true"
          class="drop-shadow-lg"
        >
          <circle cx="12" cy="12" r="11" fill="black" fill-opacity="0.55" />
          <path d="M9.5 7.5v9l7-4.5z" fill="white" />
        </svg>
      </span>
    </a>
  </div>
</template>
