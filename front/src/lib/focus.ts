// A callback ref that focuses its element once, when it mounts: the first field of a page whose only
// job is that form (sign-in, search). Dialogs mark their first field with data-autofocus instead.
export function focusOnMount(el: HTMLElement | null): void {
  el?.focus();
}
