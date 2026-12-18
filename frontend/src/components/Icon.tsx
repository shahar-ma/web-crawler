import type { ReactNode } from 'react'

/**
 * Names of the inline SVG icons available to {@link Icon}:
 * `grid` (overview), `globe` (crawl jobs and pages), `pulse` (activity and
 * brand mark), `clock` (completed/time), `arrow` (submit), `external`
 * (opens in a new tab), `chevron` (navigate/expand), and `plus` (start).
 */
export type IconName = 'grid' | 'globe' | 'pulse' | 'clock' | 'arrow' | 'external' | 'chevron' | 'plus'

const iconContent: Record<IconName, ReactNode> = {
  grid: <><rect x="3" y="3" width="7" height="7" rx="1" /><rect x="14" y="3" width="7" height="7" rx="1" /><rect x="3" y="14" width="7" height="7" rx="1" /><rect x="14" y="14" width="7" height="7" rx="1" /></>,
  globe: <><circle cx="12" cy="12" r="9" /><path d="M3 12h18M12 3a14 14 0 0 1 0 18M12 3a14 14 0 0 0 0 18" /></>,
  pulse: <path d="M3 12h4l3-8 4 16 3-8h4" />,
  clock: <><circle cx="12" cy="12" r="9" /><path d="M12 7v5l3 2" /></>,
  arrow: <path d="M7 17 17 7M7 7h10v10" />,
  external: <><path d="M14 3h7v7M10 14 21 3" /><path d="M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6" /></>,
  chevron: <path d="m9 18 6-6-6-6" />,
  plus: <path d="M12 5v14M5 12h14" />,
}

/** Props for {@link Icon}. */
export type IconProps = {
  /** Which icon to render. */
  name: IconName
  /** Width and height in pixels. Defaults to 18. */
  size?: number
}

/**
 * Decorative inline SVG icon drawn with the current text color. Hidden from
 * assistive technology; label the surrounding control instead.
 *
 * @param props - See {@link IconProps}.
 * @returns The icon as an `svg` element.
 */
export function Icon({ name, size = 18 }: Readonly<IconProps>) {
  return <svg aria-hidden="true" width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round">{iconContent[name]}</svg>
}
