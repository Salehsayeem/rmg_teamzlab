"use client";

import { useEffect, useRef, useState, type KeyboardEvent } from "react";
import { filterOptions, nextActive, type ComboboxOption, type MoveKey } from "@/lib/combobox";

/**
 * Accessible type-to-filter combobox (the app's one shared dropdown — new forms
 * use this, never a raw <select>). ARIA 1.2 combobox/listbox pattern; arrow
 * keys wrap, Enter selects (and never submits the form while the list is open),
 * Escape closes without bubbling. With `name`, a hidden input carries the
 * selected id into FormData for server-action forms.
 */
export function Combobox({
  options,
  value,
  onValueChange,
  id,
  name,
  placeholder,
  describedBy,
  invalid,
  disabled,
  className = "",
}: {
  options: ComboboxOption[];
  value: string;
  onValueChange: (id: string) => void;
  id: string;
  name?: string;
  placeholder?: string;
  describedBy?: string;
  invalid?: boolean;
  disabled?: boolean;
  className?: string;
}) {
  const listboxId = `${id}-listbox`;
  const [open, setOpen] = useState(false);
  const [query, setQuery] = useState("");
  const [active, setActive] = useState(-1);
  const filtered = filterOptions(options, query);
  const selected = options.find((o) => o.id === value);
  const inputRef = useRef<HTMLInputElement>(null);
  const activeRef = useRef<HTMLLIElement>(null);

  // Keyboard nav must keep the active option visible in the scrollable listbox.
  useEffect(() => {
    activeRef.current?.scrollIntoView({ block: "nearest" });
  }, [active, open]);

  const openList = () => {
    setOpen(true);
    setQuery("");
    setActive(-1);
  };
  const closeList = () => {
    setOpen(false);
    setActive(-1);
  };
  const select = (optId: string) => {
    onValueChange(optId);
    closeList();
    inputRef.current?.focus();
  };

  const onKeyDown = (e: KeyboardEvent<HTMLInputElement>) => {
    if (e.key === "ArrowDown" || e.key === "ArrowUp") {
      e.preventDefault();
      if (!open) {
        openList();
        setActive(nextActive(-1, options.length, e.key as MoveKey));
      } else {
        setActive((a) => nextActive(a, filtered.length, e.key as MoveKey));
      }
    } else if (e.key === "Home" || e.key === "End") {
      if (!open) return;
      e.preventDefault();
      setActive(nextActive(active, filtered.length, e.key));
    } else if (e.key === "Enter") {
      if (!open) return;
      e.preventDefault();
      const pick = filtered[active] ?? filtered[0];
      if (pick) select(pick.id);
    } else if (e.key === "Escape" && open) {
      e.preventDefault();
      e.stopPropagation();
      closeList();
    }
  };

  return (
    <span className="relative block">
      {name !== undefined && <input type="hidden" name={name} value={value} />}
      <input
        ref={inputRef}
        id={id}
        type="text"
        role="combobox"
        value={open ? query : (selected?.label ?? "")}
        placeholder={placeholder}
        autoComplete="off"
        aria-autocomplete="list"
        aria-expanded={open}
        aria-controls={listboxId}
        aria-activedescendant={open && active >= 0 ? `${listboxId}-opt-${active}` : undefined}
        aria-invalid={invalid || undefined}
        aria-describedby={describedBy}
        disabled={disabled}
        onFocus={openList}
        onChange={(e) => {
          setQuery(e.target.value);
          setActive(-1);
          setOpen(true);
        }}
        onKeyDown={onKeyDown}
        onBlur={closeList}
        className={className}
      />
      {open && filtered.length > 0 && (
        <ul
          id={listboxId}
          role="listbox"
          className="absolute z-20 mt-1 max-h-60 w-full overflow-auto rounded-lg border border-border bg-card shadow-lg"
        >
          {filtered.map((o, i) => (
            <li
              key={o.id}
              ref={i === active ? activeRef : undefined}
              id={`${listboxId}-opt-${i}`}
              role="option"
              aria-selected={o.id === value}
              onMouseDown={(e) => {
                e.preventDefault();
                select(o.id);
              }}
              className={`cursor-pointer px-3 py-2 text-sm text-foreground ${i === active ? "bg-accent" : ""}`}
            >
              {o.label}
            </li>
          ))}
        </ul>
      )}
    </span>
  );
}
