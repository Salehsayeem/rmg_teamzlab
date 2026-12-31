// Co-open coordination for the document-level dialog key handlers (ReleasePanel,
// MobileNav, TutorialModal): every open overlay claims a slot and only the most
// recently opened one acts, so a later-opened drawer can never yank focus out of
// an already-open dialog (and Escape unwinds the stack instead of closing both).
const open: symbol[] = [];

export function claimOverlay(): symbol {
  const id = Symbol("overlay");
  open.push(id);
  return id;
}

export function releaseOverlay(id: symbol): void {
  const i = open.indexOf(id);
  if (i >= 0) open.splice(i, 1);
}

export function isTopmost(id: symbol): boolean {
  return open[open.length - 1] === id;
}
