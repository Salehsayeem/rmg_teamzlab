import { redirect } from "next/navigation";

/**
 * "/" has no locale segment (the proxy passes it through: its LANGS gate only
 * matches /en|/bn paths) — the pilot default locale is en.
 */
export default function RootPage() {
  redirect("/en");
}
