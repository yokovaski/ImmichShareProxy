declare module 'photoswipe-video-plugin' {
  import type PhotoSwipeLightbox from 'photoswipe/lightbox'

  export interface VideoPluginOptions {
    autoplay?: boolean
    preventDragOffset?: number
    videoAttributes?: Record<string, string | boolean | number>
  }

  export default class PhotoSwipeVideoPlugin {
    constructor(lightbox: PhotoSwipeLightbox, options?: VideoPluginOptions)
  }
}
