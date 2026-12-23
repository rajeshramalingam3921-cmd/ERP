import NextLink from "next/link";
import type { ComponentProps } from "react";

/**
 * The link to use everywhere in the app: next/link without prefetching.
 *
 * With prefetching, the Next.js 15.5 router fetches a clicked page in two steps. If a second link is clicked before the first page has
 * arrived, the late answer for the first page overwrites the second: the address shows the second page, the screen the first.
 * Without prefetching a click is one request and the router drops the late answer. Nothing is lost: these pages are rendered per company,
 * so a prefetch only brought the route's outline, at one request for every menu item on every page.
 */
export default function Link(props: ComponentProps<typeof NextLink>) {
  return <NextLink prefetch={false} {...props} />;
}
