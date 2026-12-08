export type ComboboxOption = { id: string; label: string };

/** Case-insensitive substring filter on the label; whitespace-only query keeps everything, order preserved. */
export function filterOptions(options: ComboboxOption[], query: string): ComboboxOption[] {
  const q = query.trim().toLowerCase();
  if (!q) return options;
  return options.filter((o) => o.label.toLowerCase().includes(q));
}

export type MoveKey = "ArrowDown" | "ArrowUp" | "Home" | "End";

/** Highlight arithmetic for the listbox: -1 = none highlighted; ArrowDown/Up wrap; count 0 stays none. */
export function nextActive(active: number, count: number, key: MoveKey): number {
  if (count === 0) return -1;
  switch (key) {
    case "ArrowDown":
      return active < 0 ? 0 : (active + 1) % count;
    case "ArrowUp":
      return active < 0 ? count - 1 : (active - 1 + count) % count;
    case "Home":
      return 0;
    case "End":
      return count - 1;
  }
}
