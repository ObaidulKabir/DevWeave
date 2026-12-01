import { KeyboardEvent, useId, useMemo, useRef, useState } from 'react';

export interface PickerItem {
  id: string;
  /** What is shown and searched, for example "KEY · Title". */
  label: string;
  /** Outline depth, shown as indentation in the list. */
  depth?: number;
}

/**
 * A searchable single-choice picker for long lists of items: type a few letters of a key or title to narrow the
 * list, then choose with the mouse or the arrow keys and Enter. It replaces a plain select where a project's
 * outline can grow past what is comfortable to scroll. When emptyLabel is given the empty choice is allowed and
 * shown with that label (for example "Application root").
 */
export function ItemPicker({
  label,
  items,
  value,
  onChange,
  required = false,
  disabled = false,
  emptyLabel,
  placeholder = 'Search…',
  className = '',
}: {
  label: string;
  items: PickerItem[];
  value: string;
  onChange: (id: string) => void;
  required?: boolean;
  disabled?: boolean;
  emptyLabel?: string;
  placeholder?: string;
  className?: string;
}) {
  const inputId = useId();
  const listId = useId();
  const [query, setQuery] = useState('');
  const [open, setOpen] = useState(false);
  const [active, setActive] = useState(0);
  const closeTimer = useRef<number | undefined>(undefined);

  const selected = items.find((item) => item.id === value);
  const options = useMemo(() => {
    const needle = query.trim().toLowerCase();
    const matches = items.filter((item) => needle === '' || item.label.toLowerCase().includes(needle));
    return emptyLabel !== undefined && needle === ''
      ? [{ id: '', label: emptyLabel } as PickerItem, ...matches]
      : matches;
  }, [items, query, emptyLabel]);

  const shown = open ? query : selected?.label ?? (value === '' && emptyLabel !== undefined ? emptyLabel : '');

  function choose(item: PickerItem) {
    onChange(item.id);
    setQuery('');
    setOpen(false);
  }

  function onKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === 'ArrowDown') {
      event.preventDefault();
      setOpen(true);
      setActive((current) => Math.min(current + 1, Math.max(options.length - 1, 0)));
    } else if (event.key === 'ArrowUp') {
      event.preventDefault();
      setActive((current) => Math.max(current - 1, 0));
    } else if (event.key === 'Enter' && open) {
      event.preventDefault();
      const item = options[active];
      if (item) choose(item);
    } else if (event.key === 'Escape') {
      setOpen(false);
      setQuery('');
    }
  }

  return (
    <div className={`relative text-xs font-semibold ${className}`}>
      <label htmlFor={inputId}>{label}</label>
      <input
        id={inputId}
        role="combobox"
        aria-expanded={open}
        aria-controls={listId}
        aria-autocomplete="list"
        aria-activedescendant={open && options[active] ? `${listId}-${active}` : undefined}
        aria-required={required}
        autoComplete="off"
        disabled={disabled}
        className="field mt-1 w-full"
        placeholder={placeholder}
        value={shown}
        onFocus={() => {
          window.clearTimeout(closeTimer.current);
          setOpen(true);
          setActive(0);
        }}
        onBlur={() => {
          // Let a click on an option register before the list closes.
          closeTimer.current = window.setTimeout(() => {
            setOpen(false);
            setQuery('');
          }, 120);
        }}
        onChange={(event) => {
          setQuery(event.target.value);
          setOpen(true);
          setActive(0);
        }}
        onKeyDown={onKeyDown}
      />
      {/* Native form validation cannot see a combobox, so a hidden field carries the required rule. */}
      {required ? (
        <input
          tabIndex={-1}
          aria-hidden="true"
          className="pointer-events-none absolute bottom-0 left-0 h-px w-full opacity-0"
          required
          value={value}
          onChange={() => undefined}
        />
      ) : null}
      {open ? (
        <ul
          id={listId}
          role="listbox"
          aria-label={label}
          className="absolute z-20 mt-1 max-h-60 w-full overflow-auto rounded-lg border border-[var(--line)] bg-white py-1 shadow-lg"
        >
          {options.length === 0 ? (
            <li className="px-3 py-2 font-normal text-[var(--muted)]" role="presentation">
              No matches for “{query.trim()}”.
            </li>
          ) : (
            options.map((item, index) => (
              <li
                key={item.id || '__empty'}
                id={`${listId}-${index}`}
                role="option"
                aria-selected={item.id === value}
                className={`cursor-pointer px-3 py-1.5 font-normal ${
                  index === active ? 'bg-teal-50 text-[var(--signal)]' : 'text-[var(--ink)] hover:bg-[var(--mist)]'
                }`}
                style={{ paddingLeft: `${12 + Math.min(item.depth ?? 0, 8) * 14}px` }}
                onMouseDown={(event) => {
                  event.preventDefault();
                  choose(item);
                }}
                onMouseEnter={() => setActive(index)}
              >
                {item.label}
              </li>
            ))
          )}
        </ul>
      ) : null}
    </div>
  );
}
