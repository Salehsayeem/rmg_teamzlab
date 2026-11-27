/**
 * Minimal root layout for the "/" redirect page only (no UI of its own). The
 * [lang] subtree has its own root layout — the documented multiple-root-layouts
 * pattern; each top-level segment renders its own <html>/<body>.
 */
export default function RootRedirectLayout({ children }: { children: React.ReactNode }) {
  return (
    <html lang="en" dir="ltr" suppressHydrationWarning>
      <body className="antialiased">{children}</body>
    </html>
  );
}
