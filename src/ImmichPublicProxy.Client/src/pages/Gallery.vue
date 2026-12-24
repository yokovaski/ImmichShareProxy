<script setup lang="ts">
import { computed, watch } from 'vue'
import { useShare } from '../composables/useShare'
import { downloadAllUrl } from '../api/client'
import PhotoSwipeGallery from '../components/PhotoSwipeGallery.vue'
import Password from './Password.vue'

const props = defineProps<{
  autoDownload?: boolean
}>()

const { status, share, error, reload } = useShare()

const galleryId = computed(() => `pswp-${share.value?.key ?? 'pending'}`)

watch(
  () => [props.autoDownload, status.value, share.value?.allowDownloadAll, share.value?.key, share.value?.keyType],
  ([auto, st, allowed, key, keyType]) => {
    if (auto && st === 'ready' && allowed && key) {
      window.location.href = downloadAllUrl(key as string, keyType as 'key' | 'slug')
    }
  },
  { immediate: true },
)
</script>

<template>
  <main class="min-h-screen px-3 py-4 md:px-6 md:py-6">
    <template v-if="status === 'loading' || status === 'idle'">
      <div class="flex h-screen items-center justify-center text-sm opacity-60">Loading…</div>
    </template>

    <template v-else-if="status === 'password' || status === 'invalid-password'">
      <Password
        :share-key="share?.key ?? ''"
        :key-type="share?.keyType ?? 'key'"
        :invalid="status === 'invalid-password'"
        @unlocked="reload"
      />
    </template>

    <template v-else-if="status === 'not-found'">
      <div class="flex h-screen items-center justify-center text-base opacity-70">Share not found.</div>
    </template>

    <template v-else-if="status === 'error'">
      <div class="flex h-screen items-center justify-center text-base text-red-300">
        {{ error ?? 'Something went wrong.' }}
      </div>
    </template>

    <template v-else-if="status === 'ready' && share">
      <header v-if="share.title || share.description" class="mb-4 max-w-3xl">
        <h1 v-if="share.title" class="mb-1 text-2xl font-semibold tracking-tight">{{ share.title }}</h1>
        <p v-if="share.description" class="whitespace-pre-line text-sm opacity-80">{{ share.description }}</p>
      </header>

      <div v-if="share.allowDownloadAll" class="mb-4 flex flex-wrap gap-2">
        <a
          :href="downloadAllUrl(share.key, share.keyType)"
          class="inline-flex items-center gap-2 rounded bg-white/10 px-3 py-1.5 text-sm hover:bg-white/20"
        >
          Download all
        </a>
        <a
          v-if="share.offerOriginals"
          :href="downloadAllUrl(share.key, share.keyType, true)"
          title="The files as uploaded: iPhone photos stay HEIC instead of becoming JPEG"
          class="inline-flex items-center gap-2 rounded border border-white/15 px-3 py-1.5 text-sm hover:bg-white/10"
        >
          Download originals
        </a>
      </div>

      <PhotoSwipeGallery
        v-if="share.items.length"
        :items="share.items"
        :gallery-id="galleryId"
      />
      <p v-else class="opacity-60">No assets in this share.</p>
    </template>
  </main>
</template>
