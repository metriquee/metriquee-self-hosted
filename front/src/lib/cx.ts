// Joins class names, skipping the empty ones: cx("row", active && css.active).
export function cx(...names: (string | false | null | undefined)[]): string {
  return names.filter(Boolean).join(" ");
}
