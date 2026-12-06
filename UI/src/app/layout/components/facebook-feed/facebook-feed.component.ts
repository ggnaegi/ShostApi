import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  signal,
} from '@angular/core';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';

/** Facebook page shown in the feed. */
const PAGE_URL = 'https://www.facebook.com/harmonieshosta';

/** Width limits of the Facebook Page Plugin, in pixels: it never renders outside them. */
const PLUGIN_MIN_WIDTH = 180;
const PLUGIN_MAX_WIDTH = 500;

/** Height of the plugin, in pixels; the iframe has the same height (see the CSS). */
const PLUGIN_HEIGHT = 700;

/**
 * Facebook Page Plugin of the Harmonie Shostakovich page.
 *
 * Embedded as a plain iframe, the plugin renders at the width given in its URL: `adapt_container_width` only works
 * with the Facebook JavaScript SDK. The URL is therefore built from the width of the component, and rebuilt when it
 * changes, so that the plugin is never cut on a narrow screen.
 */
@Component({
  selector: 'app-facebook-feed',
  standalone: true,
  templateUrl: './facebook-feed.component.html',
  styleUrl: './facebook-feed.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FacebookFeedComponent {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly sanitizer = inject(DomSanitizer);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly pageUrl = PAGE_URL;

  /** Width given to the plugin; null until the component is measured in the browser. */
  private readonly pluginWidth = signal<number | null>(null);

  protected readonly frameSrc = computed<SafeResourceUrl | null>(() => {
    const width = this.pluginWidth();
    if (width === null) {
      return null;
    }

    const params = new URLSearchParams({
      href: PAGE_URL,
      tabs: 'timeline',
      width: `${width}`,
      height: `${PLUGIN_HEIGHT}`,
      small_header: 'false',
      adapt_container_width: 'true',
      hide_cover: 'false',
      show_facepile: 'true',
    });

    return this.sanitizer.bypassSecurityTrustResourceUrl(
      `https://www.facebook.com/plugins/page.php?${params}`,
    );
  });

  constructor() {
    afterNextRender(() => {
      const frameContainer = this.host.nativeElement.querySelector<HTMLElement>('.facebook-feed-body');
      if (!frameContainer) {
        return;
      }

      const measure = (): void => {
        const available = Math.floor(frameContainer.clientWidth);
        const width = Math.min(PLUGIN_MAX_WIDTH, Math.max(PLUGIN_MIN_WIDTH, available));
        // Only a real change reloads the iframe.
        if (width !== this.pluginWidth()) {
          this.pluginWidth.set(width);
        }
      };

      measure();

      // Debounced, so that resizing the window doesn't reload Facebook on every pixel.
      let timer: ReturnType<typeof setTimeout> | undefined;
      const observer = new ResizeObserver(() => {
        clearTimeout(timer);
        timer = setTimeout(measure, 250);
      });
      observer.observe(frameContainer);

      this.destroyRef.onDestroy(() => {
        clearTimeout(timer);
        observer.disconnect();
      });
    });
  }
}
